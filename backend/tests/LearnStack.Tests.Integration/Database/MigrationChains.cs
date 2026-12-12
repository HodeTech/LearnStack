using LearnStack.Infrastructure.Persistence;
using LearnStack.Modules.Audit.Infrastructure.Persistence;
using LearnStack.Modules.Customization.Infrastructure.Persistence;
using LearnStack.Modules.Education.Infrastructure.Persistence;
using LearnStack.Modules.Identity.Infrastructure.Persistence;
using LearnStack.Modules.Tenancy.Infrastructure.Persistence;
using LearnStack.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using LearnStack.Tests.Fixtures;
using Npgsql;

namespace LearnStack.Tests.Integration.Database;

/// <summary>
/// Every migration chain this repository deploys, applied in one place.
/// </summary>
/// <remarks>
/// <para>
/// <b>One place, because three fixtures had their own copy and the third was
/// wrong.</b> A fixture that applies a subset does not fail — it produces a
/// smaller schema, and every catalogue sweep, every count and every seed silently
/// narrows to it. That happened twice: <c>SchemaFixture</c> applied two of three
/// chains and eight assertions stopped covering the tables Packet 8 added, and
/// <c>TenantIsolationFixture</c> did the same and its seed then failed on a table
/// that did not exist. A chain that ships is a chain this applies.
/// </para>
/// <para>
/// The history table names come from the design-time factories, which are what
/// <c>dotnet ef</c> — and therefore <c>make migrate</c> — actually use. A fixture
/// repeating the literal would assert the name it wrote itself, and the deployment
/// path could drift underneath a green suite.
/// </para>
/// </remarks>
internal static class MigrationChains
{
    /// <summary>Applies every chain, as <c>learnstack_migration</c>.</summary>
    public static async Task ApplyAllAsync(string migrationConnectionString)
    {
        await ApplyAsync(migrationConnectionString, platformTargetMigration: null);
        await using var owner = new NpgsqlConnection(migrationConnectionString);
        await owner.OpenAsync();
        var key = Convert.FromBase64String(InvitationEmailFixtureConfiguration.Values["DataExport:AuditWitnessKey"]!);
        await using var command = new NpgsqlCommand("""
            INSERT INTO audit_export_private.signing_keys(key_version,key_bytes) VALUES (1,@key)
            ON CONFLICT (key_version) DO NOTHING
            """, owner);
        command.Parameters.AddWithValue("key", key);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Applies every chain, pinning only Platform for an isolated historical migration proof.</summary>
    public static Task ApplyThroughPlatformMigrationAsync(string migrationConnectionString, string platformTargetMigration)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformTargetMigration);
        return ApplyAsync(migrationConnectionString, platformTargetMigration);
    }

    /// <summary>Retains the central chain order while proving an upgrade from the two invitation predecessors.</summary>
    public static Task ApplyThroughInvitationPredecessorsAsync(string migrationConnectionString,
        string platformTargetMigration, string identityTargetMigration)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformTargetMigration);
        ArgumentException.ThrowIfNullOrWhiteSpace(identityTargetMigration);
        return ApplyAsync(migrationConnectionString, platformTargetMigration, identityTargetMigration);
    }

    public static Task ApplyBeforeCreationWitnessesAsync(string migrationConnectionString) =>
        ApplyAsync(migrationConnectionString, null, "20261212080036_admit_export_hold_refusal",
            "20261109230237_membership_field_consent_evidence");

    private static async Task ApplyAsync(string migrationConnectionString, string? platformTargetMigration,
        string? identityTargetMigration = null, string? tenancyTargetMigration = null)
    {
        await ApplyTenancyAsync(migrationConnectionString, tenancyTargetMigration);

        await using (var platform = new PlatformDbContext(
            Options<PlatformDbContext>(migrationConnectionString, PlatformDbContextFactory.HistoryTable)))
        {
            if (platformTargetMigration is null) await platform.Database.MigrateAsync();
            else await platform.GetService<IMigrator>().MigrateAsync(platformTargetMigration);
        }

        // Tenancy is first, and that order is not cosmetic: audit_config
        // carries the schema's only foreign key crossing two chains, to `tenants`. A
        // fixture that hand-orders what `make migrate` globs is how a suite goes green
        // over a deployment path that cannot build the schema, so this method orders them
        // the way the recipe does — Tenancy ahead of everything else
        // (Standards 05 § Migrations).
        await using var audit = new AuditDbContext(
            Options<AuditDbContext>(migrationConnectionString, AuditDbContextFactory.HistoryTable),
            StaticTenantContextAccessor.Unresolved);

        await audit.Database.MigrateAsync();

        // The central creation witnesses require the existing Audit schema.
        await using var identity = new IdentityDbContext(
            Options<IdentityDbContext>(migrationConnectionString, IdentityDbContextFactory.HistoryTable),
            StaticTenantContextAccessor.Unresolved, EmptyIdentityScope.Instance);
        if (identityTargetMigration is null) await identity.Database.MigrateAsync();
        else await identity.GetService<IMigrator>().MigrateAsync(identityTargetMigration);

        await using (var customization = new CustomizationDbContext(
            Options<CustomizationDbContext>(
                migrationConnectionString, CustomizationDbContextFactory.HistoryTable),
            StaticTenantContextAccessor.Unresolved))
        {
            await customization.Database.MigrateAsync();
        }

        // Education's organization guards call the shared function owned by Tenancy.
        // Its parent references remain inside Education (ADR-0003 Amendment 6).
        await using var education = new EducationDbContext(
            Options<EducationDbContext>(migrationConnectionString, EducationDbContextFactory.HistoryTable),
            StaticTenantContextAccessor.Unresolved);
        await education.Database.MigrateAsync();
    }

    /// <summary>Installs the shared scope function before a dependent chain is tested alone.</summary>
    public static async Task ApplyTenancyAsync(string migrationConnectionString, string? targetMigration = null)
    {
        await using var tenancy = new TenancyDbContext(
            Options<TenancyDbContext>(migrationConnectionString, TenancyDbContextFactory.HistoryTable),
            StaticTenantContextAccessor.Unresolved);
        if (targetMigration is null) await tenancy.Database.MigrateAsync();
        else await tenancy.GetService<IMigrator>().MigrateAsync(targetMigration);
    }

    /// <summary>The history table every chain declares, for a fixture that counts them.</summary>
    public static readonly string[] HistoryTables =
    [
        TenancyDbContextFactory.HistoryTable,
        PlatformDbContextFactory.HistoryTable,
        CustomizationDbContextFactory.HistoryTable,
        AuditDbContextFactory.HistoryTable,
        EducationDbContextFactory.HistoryTable,
        IdentityDbContextFactory.HistoryTable,
    ];

    private static DbContextOptions<TContext> Options<TContext>(
        string connectionString, string historyTable)
        where TContext : DbContext =>
        new DbContextOptionsBuilder<TContext>()
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable(historyTable))
            .Options;
}
