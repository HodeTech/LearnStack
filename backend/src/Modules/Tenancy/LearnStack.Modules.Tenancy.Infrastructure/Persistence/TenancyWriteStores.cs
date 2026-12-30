using LearnStack.Infrastructure.Persistence;
using LearnStack.Modules.Tenancy.Application.Abstractions;
using LearnStack.Modules.Tenancy.Domain;
using LearnStack.SharedKernel.Tenancy;
using LearnStack.SharedKernel.Identifiers;
using LearnStack.SharedKernel.Persistence;
using LearnStack.SharedKernel.Permissions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using static LearnStack.Infrastructure.Persistence.WriteStoreTracking;
using static LearnStack.Modules.Tenancy.Infrastructure.Persistence.TenancyWriteStoreTracking;

namespace LearnStack.Modules.Tenancy.Infrastructure.Persistence;

/// <summary>
/// The <c>Tenant</c> aggregate's writes, against the module context.
/// </summary>
/// <remarks>
/// <para>
/// <b>Each method saves, and that is load-bearing rather than convenient.</b> The EF model
/// carries no relationship between <c>Tenant</c> and <c>Organization</c>, so batching both
/// into one <c>SaveChanges</c> leaves the order EF sends them unspecified — and
/// provisioning depends on it: the organization's composite foreign key names
/// <c>(tenant_id, id)</c>, so the tenant row has to land first. Saving per call is what
/// makes the handler's statement order the database's statement order.
/// </para>
/// <para>
/// <b><c>UpdateAsync</c> takes a tracked aggregate and nothing else.</b> Under
/// [ADR-0040](../../../../../../docs/decisions/0040-ambient-unit-of-work.md) a scope has
/// one connection, one transaction and one module context, so an aggregate is loaded and
/// saved on the same context by construction — and for a tracked aggregate change
/// tracking already holds the diff, so the save is the whole of the work.
/// </para>
/// <para>
/// <b>Which is why it does not call <c>DbSet.Update</c>.</b> That method traverses the
/// graph and marks what it reaches: on a DETACHED aggregate every child with a set key
/// becomes <c>Modified</c> and every child with an unset key becomes <c>Added</c>, so a
/// tenant carrying <c>Locales</c> and <c>FeatureFlags</c> re-<c>UPDATE</c>s every one of
/// them with whatever the in-memory copy holds — silently overwriting anything written
/// since it was loaded. Marking only the detached root instead is no better: <c>Version</c>
/// is the concurrency token, EF takes a detached entity's original values from its current
/// ones, and a caller that mutated the root first therefore issues
/// <c>WHERE row_version = &lt;the value it just incremented to&gt;</c>, matches nothing, and
/// gets <c>DbUpdateConcurrencyException</c> — measured. There is no correct silent
/// handling of a detached aggregate here, so it is refused.
/// </para>
/// </remarks>
/// <remarks>
/// Both stores are <c>public</c> only so the composition root can name them in a
/// registration; nothing outside that line should. The port is the type callers depend
/// on.
/// </remarks>
public sealed class TenantWriteStore(TenancyDbContext db, IUnitOfWork? unit = null, IOperationInvocationContext? invocations = null) : ITenantWriteStore
{
    public async Task<Tenant?> FindForUpdateAsync(LearnStack.SharedKernel.Identifiers.TenantId id,
        CancellationToken cancellationToken = default)
    {
        Tenant? result = null;
        await TenancyAdministrationStorageBoundary.WriteAsync(db, unit, invocations, async () =>
        {
            PrepareLockedRead(db);
            if (id != db.CurrentTenantId) throw new InvalidOperationException("Tenant root lock scope is invalid.");
            await using var command = new NpgsqlCommand("SELECT id FROM public.tenants WHERE id=@id FOR NO KEY UPDATE",
                (NpgsqlConnection)db.Database.GetDbConnection(), (NpgsqlTransaction)db.Database.CurrentTransaction!.GetDbTransaction())
            { CommandTimeout = 10 };
            command.Parameters.AddWithValue("id", id.Value);
            if (await command.ExecuteScalarAsync(cancellationToken) is null) return;
            result = await FindAsync(id, cancellationToken);
        });
        return result;
    }

    public Task<Tenant?> FindAsync(LearnStack.SharedKernel.Identifiers.TenantId id,
        CancellationToken cancellationToken = default) => db.Tenants.AsSingleQuery()
        .Include(tenant => tenant.Locales).Include(tenant => tenant.FeatureFlags)
        .SingleOrDefaultAsync(tenant => tenant.Id == id && tenant.DeletedAt == null, cancellationToken);

    public Task AddAsync(Tenant aggregate, CancellationToken cancellationToken = default)
    {
        return TenancyAdministrationStorageBoundary.WriteAsync(db, unit, invocations, () =>
        {
            db.Tenants.Add(aggregate);
            return SaveTranslatingConflictsAsync(db, cancellationToken);
        });
    }

    public async Task UpdateAsync(Tenant aggregate, CancellationToken cancellationToken = default)
    {
        // Restrict is deliberate in the model. Mark removed contained rows Deleted
        // before DetectChanges can interpret a severed required relationship as a null FK.
        var detectChanges = db.ChangeTracker.AutoDetectChangesEnabled;
        db.ChangeTracker.AutoDetectChangesEnabled = false;
        try
        {
            EnsureTracked(db, aggregate);
            var retainedLocales = aggregate.Locales.ToHashSet();
            foreach (var locale in db.ChangeTracker.Entries<TenantLocale>()
                .Where(entry => entry.Entity.TenantId == aggregate.Id && !retainedLocales.Contains(entry.Entity)).ToArray())
                locale.State = EntityState.Deleted;
            var retainedFlags = aggregate.FeatureFlags.ToHashSet();
            foreach (var flag in db.ChangeTracker.Entries<TenantFeatureFlag>()
                .Where(entry => entry.Entity.TenantId == aggregate.Id && !retainedFlags.Contains(entry.Entity)).ToArray())
                flag.State = EntityState.Deleted;
        }
        finally { db.ChangeTracker.AutoDetectChangesEnabled = detectChanges; }
        try
        {
            await TenancyAdministrationStorageBoundary.WriteAsync(db, unit, invocations,
                () => SaveDefaultLocaleInTwoPassesAsync(db, cancellationToken));
        }
        catch
        {
            // Two internal saves are one aggregate act, even when an outer caller absorbs the failure.
            unit?.MarkRollbackOnly();
            throw;
        }
    }
}

/// <summary>One tracked setting root, on the same announced ambient context.</summary>
public sealed class TenantSettingWriteStore(TenancyDbContext db, IUnitOfWork? unit = null, IOperationInvocationContext? invocations = null) : ITenantSettingWriteStore
{
    public async Task<TenantSetting?> FindForUpdateAsync(TenantSettingId id, CancellationToken cancellationToken = default)
    {
        TenantSetting? result = null;
        await TenancyAdministrationStorageBoundary.WriteAsync(db, unit, invocations, async () =>
        {
            PrepareLockedRead(db);
            await using var command = new NpgsqlCommand("""
                SELECT id FROM public.tenant_settings WHERE tenant_id=@tenant AND id=@id
                    AND organization_id IS NOT DISTINCT FROM @organization FOR NO KEY UPDATE
                """, (NpgsqlConnection)db.Database.GetDbConnection(),
                (NpgsqlTransaction)db.Database.CurrentTransaction!.GetDbTransaction())
            { CommandTimeout = 10 };
            command.Parameters.AddWithValue("tenant", db.CurrentTenantId.Value);
            command.Parameters.AddWithValue("id", id.Value);
            command.Parameters.AddWithValue("organization", NpgsqlTypes.NpgsqlDbType.Uuid,
                db.CurrentOrganizationId is { } organization ? organization.Value : DBNull.Value);
            if (await command.ExecuteScalarAsync(cancellationToken) is null) return;
            result = await FindAsync(id, cancellationToken);
        });
        return result;
    }

    private static readonly HashSet<string> OwnedConstraints = new(StringComparer.Ordinal)
    {
        "pk_tenant_settings", "ux_tenant_settings_tenant_id_organization_id_key",
    };
    public Task<TenantSetting?> FindAsync(TenantSettingId id, CancellationToken cancellationToken = default) =>
        db.TenantSettings.SingleOrDefaultAsync(setting => setting.Id == id, cancellationToken);

    public Task AddAsync(TenantSetting aggregate, CancellationToken cancellationToken = default)
    {
        return TenancyAdministrationStorageBoundary.WriteAsync(db, unit, invocations, () =>
        {
            db.TenantSettings.Add(aggregate);
            return SaveTranslatingConflictsAsync(db, cancellationToken, OwnedConstraints);
        });
    }

    public Task UpdateAsync(TenantSetting aggregate, CancellationToken cancellationToken = default)
    {
        EnsureTracked(db, aggregate);
        return TenancyAdministrationStorageBoundary.WriteAsync(db, unit, invocations,
            () => SaveTranslatingConflictsAsync(db, cancellationToken, OwnedConstraints));
    }
}

/// <summary>The <c>Organization</c> aggregate's writes.</summary>
/// <remarks>
/// Same shape and the same three reasons as <see cref="TenantWriteStore"/>, which
/// carries them: save per call, no <c>DbSet.Update</c>, tracked aggregates only.
/// </remarks>
public sealed class OrganizationWriteStore(TenancyDbContext db, IUnitOfWork? unit = null, IOperationInvocationContext? invocations = null) : IOrganizationWriteStore
{
    private static readonly HashSet<string> OwnedConstraints = new(StringComparer.Ordinal)
    {
        "pk_organizations", "ux_organizations_tenant_id_id", "ux_organizations_tenant_id_slug",
    };

    public async Task<Organization?> FindForUpdateAsync(OrganizationId id, CancellationToken cancellationToken = default)
    {
        Organization? result = null;
        await TenancyAdministrationStorageBoundary.WriteAsync(db, unit, invocations, async () =>
        {
            PrepareLockedRead(db);
            await using var command = new NpgsqlCommand("""
                SELECT id FROM public.organizations WHERE tenant_id=@tenant AND id=@id FOR NO KEY UPDATE
                """, (NpgsqlConnection)db.Database.GetDbConnection(),
                (NpgsqlTransaction)db.Database.CurrentTransaction!.GetDbTransaction())
            { CommandTimeout = 10 };
            command.Parameters.AddWithValue("tenant", db.CurrentTenantId.Value);
            command.Parameters.AddWithValue("id", id.Value);
            if (await command.ExecuteScalarAsync(cancellationToken) is null) return;
            // Lock acquisition and materialization are separate READ COMMITTED statements.
            result = await db.Organizations.SingleOrDefaultAsync(row => row.Id == id && row.TenantId == db.CurrentTenantId,
                cancellationToken);
        });
        return result;
    }

    public Task AddAsync(Organization aggregate, CancellationToken cancellationToken = default)
    {
        return TenancyAdministrationStorageBoundary.WriteAsync(db, unit, invocations, () =>
        {
            db.Organizations.Add(aggregate);
            return SaveTranslatingConflictsAsync(db, cancellationToken,
                TenancyAdministrationStorageScope.IsHumanWrite(invocations) ? OwnedConstraints : null);
        });
    }

    public Task UpdateAsync(
        Organization aggregate, CancellationToken cancellationToken = default)
    {
        EnsureTracked(db, aggregate);
        return TenancyAdministrationStorageBoundary.WriteAsync(db, unit, invocations,
            () => SaveTranslatingConflictsAsync(db, cancellationToken,
                TenancyAdministrationStorageScope.IsHumanWrite(invocations) ? OwnedConstraints : null));
    }
}

/// <summary>The host-resolution index's writes.</summary>
/// <remarks>
/// Add-only for now: nothing in the corpus updates a mapping in place — activation and
/// the publicly-live flip arrive with the Hub-side custom-domain lifecycle in
/// [Phase 02c](../../../../../../docs/roadmap/phase-02c-hub-foundation.md), which owns
/// that transaction and the cache invalidation that goes with it.
/// </remarks>
public sealed class PlatformHostMappingStore(TenancyDbContext db) : IPlatformHostMappingStore
{
    public async Task<PlatformHostMapping?> FindForUpdateAsync(string host, CancellationToken cancellationToken = default)
    {
        if (EffectiveHost.Normalize(host) != host) throw new ArgumentException("Projection host is not canonical.", nameof(host));
        PrepareLockedRead(db, clearTracked: false);
        foreach (var entry in db.ChangeTracker.Entries<PlatformHostMapping>().ToArray())
            entry.State = EntityState.Detached;
        await using var command = new NpgsqlCommand("""
            SELECT host FROM public.platform_host_to_tenant WHERE tenant_id=@tenant AND host=@host FOR UPDATE
            """, (NpgsqlConnection)db.Database.GetDbConnection(),
            (NpgsqlTransaction)db.Database.CurrentTransaction!.GetDbTransaction())
        { CommandTimeout = 10 };
        command.Parameters.AddWithValue("tenant", db.CurrentTenantId.Value);
        command.Parameters.AddWithValue("host", host);
        if (await command.ExecuteScalarAsync(cancellationToken) is null) return null;
        return await db.PlatformHostMappings.SingleOrDefaultAsync(mapping => mapping.Host == host
            && mapping.TenantId == db.CurrentTenantId, cancellationToken);
    }

    public Task AddAsync(
        PlatformHostMapping mapping, CancellationToken cancellationToken = default)
    {
        db.PlatformHostMappings.Add(mapping);
        return SaveTranslatingConflictsAsync(db, cancellationToken);
    }
}

/// <summary>
/// The one save this module needs that no other module does.
/// </summary>
/// <remarks>
/// The general two — conflict translation and the tracked-aggregate guard — moved
/// to <see cref="WriteStoreTracking"/> when a second module needed them. What is
/// left names <c>TenantLocale</c> and belongs to Tenancy.
/// </remarks>
internal static class TenancyWriteStoreTracking
{
    internal static void PrepareLockedRead(TenancyDbContext db, bool clearTracked = true)
    {
        if (db.Database.CurrentTransaction is null || db.ChangeTracker.Entries().Any(entry =>
            entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("A retained Tenancy read needs its clean announced owner.");
        // Fresh materialization after a wait must not reuse an earlier clean EF instance.
        // The context guard validates the actual announcement on each SQL command.
        if (clearTracked) db.ChangeTracker.Clear();
    }

    private static readonly HashSet<string> LocaleConstraints = new(StringComparer.Ordinal)
    {
        "pk_tenant_locales", "ux_tenant_locales_tenant_id_is_default",
    };
    /// <summary>
    /// Saves, clearing an outgoing default locale before setting the incoming one.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The aggregate cannot order this, and it was wrong to assume it could.</b>
    /// <c>Tenant.PromoteDefault</c> clears the incumbent and then sets the target, in that
    /// order, in memory — and EF does not preserve it. Same-table commands go out in the
    /// order EF's comparer produces, so the <c>UPDATE</c> that SETS the new default can
    /// precede the one that CLEARS the old, and
    /// <c>ux_tenant_locales_tenant_id_is_default</c> refuses the pair with 23505.
    /// </para>
    /// <para>
    /// Measured against the real schema: promoting <c>en-US</c> over a seeded <c>tr-TR</c>
    /// through the aggregate raised 23505 every time, because the composite key
    /// <c>(tenant_id, locale)</c> sorts the challenger first. Nothing caught it — the
    /// cases that cover this index drive raw SQL in an order they choose, so they pin what
    /// PostgreSQL does with two statements rather than what EF emits for one save.
    /// </para>
    /// <para>
    /// <b>Two passes, and the intermediate state is legal.</b> The promotions are held
    /// back with EF's own <c>IsModified</c> flag, the clears are saved, then the
    /// promotions are released and saved. A partial unique index permits ZERO defaults —
    /// it forbids two — so the state between the two saves is one the schema allows, and
    /// both saves are inside the caller's transaction, so no one else observes it.
    /// The tracker temporarily lowers incoming defaults (Added or Modified), restores
    /// them before the second save and retains the final aggregate state on success.
    /// A failed mutation poisons the ambient unit in the locale handler; its rollback
    /// undoes the first save even if a nested caller absorbs the refusal.
    /// </para>
    /// </remarks>
    internal static async Task SaveDefaultLocaleInTwoPassesAsync(
        TenancyDbContext db, CancellationToken cancellationToken)
    {
        var promotions = db.ChangeTracker.Entries<TenantLocale>()
            .Where(entry => (entry.State == EntityState.Added || entry.State == EntityState.Modified)
                && (entry.State == EntityState.Added || entry.Property(locale => locale.IsDefault).IsModified)
                && entry.Property(locale => locale.IsDefault).CurrentValue)
            .ToList();

        if (promotions.Count == 0)
        {
            await SaveTranslatingConflictsAsync(db, cancellationToken, LocaleConstraints);
            return;
        }

        // Lowered, saved, raised, saved. The value is put back to false so the FIRST save
        // carries a real delta for the incumbent and none for the challenger; raising it
        // afterwards gives the SECOND save a real delta of its own. Holding the property
        // back with IsModified alone does not work: SaveChanges accepts current values, so
        // by the second pass EF believes the database already holds `true` and writes
        // nothing — measured, and the row ended with no default at all.
        foreach (var promotion in promotions)
        {
            promotion.Property(locale => locale.IsDefault).CurrentValue = false;
        }

        await SaveTranslatingConflictsAsync(db, cancellationToken, LocaleConstraints);

        foreach (var promotion in promotions)
        {
            promotion.Property(locale => locale.IsDefault).CurrentValue = true;
        }

        await SaveTranslatingConflictsAsync(db, cancellationToken, LocaleConstraints);
    }

}
