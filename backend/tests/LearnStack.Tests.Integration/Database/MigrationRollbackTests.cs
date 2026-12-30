using FluentAssertions;
using LearnStack.Infrastructure.Persistence;
using LearnStack.Modules.Audit.Infrastructure.Persistence;
using LearnStack.Modules.Customization.Infrastructure.Persistence;
using LearnStack.Modules.Education.Infrastructure.Persistence;
using LearnStack.Modules.Tenancy.Infrastructure.Persistence;
using LearnStack.Modules.Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Xunit;
using LearnStack.SharedKernel.Tenancy;

namespace LearnStack.Tests.Integration.Database;

/// <summary>
/// Reversible chain prefixes return to an empty schema; current forward-only heads preserve their installed state.
/// </summary>
/// <remarks>
/// <para>
/// Database Standards § Migrations says reversal is expected for a non-destructive
/// migration. These chains create schema and tighten controls. Neither of the first two reversed
/// as shipped:
/// the tenancy <c>Down()</c> aborted on its first statement, because
/// <c>DROP FUNCTION fn_organization_id_immutable()</c> fails while the trigger on
/// <c>tenant_settings</c> depends on it, and would have aborted again on
/// <c>DROP TABLE organizations</c>, which three foreign keys reference.
/// <c>DropTable</c> emits a bare <c>DROP TABLE</c> with no <c>CASCADE</c>, so the
/// alphabetical order EF scaffolds is not a working order.
/// </para>
/// <para>
/// The point of the case is that it is measured rather than reasoned about. A
/// comment asserting the ordering is correct is exactly what shipped the broken
/// one.
/// </para>
/// </remarks>
[Trait(RequiresDocker.Key, RequiresDocker.Value)]
public sealed class MigrationRollbackTests : IClassFixture<MigrationRollbackFixture>
{
    private readonly MigrationRollbackFixture _fixture;

    public MigrationRollbackTests(MigrationRollbackFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task Reversible_chain_prefixes_reverse_to_empty_and_current_heads_refuse_reversal()
    {
        await using var connection = await PostgresFixture.OpenAsync(
            _fixture.Postgres.MigrationConnectionString);

        // Applied state first, so a rollback that reversed nothing because nothing
        // was there cannot pass.
        // The reversible heads are frozen before the later retained-evidence tables.
        const int reversibleDataTables = 9 + 23 + 4 + 2 + 4 + 8; // Tenancy, Platform, Customization, Audit, Education, Identity
        (await CountAsync(connection, TablesQuery)).Should().Be(reversibleDataTables + MigrationChains.HistoryTables.Length);
        (await CountAsync(connection, "SELECT count(*) FROM pg_class WHERE relnamespace='public'::regnamespace AND relkind='r' AND relname='tenant_custom_field_defs'"))
            .Should().Be(0, "the historical Customization prefix predates retained definitions");
        (await CountAsync(connection, "SELECT count(*) FROM pg_class WHERE relnamespace='public'::regnamespace AND relkind='r' AND relname='membership_field_consents'"))
            .Should().Be(0, "the historical Tenancy prefix predates retained consent evidence");
        (await CountAsync(connection, FunctionQuery)).Should().Be(1L,
            "fn_organization_id_immutable backs the tenant_settings trigger");
        (await CountAsync(connection, AuditFunctionQuery)).Should().Be(2L,
            "fn_audit_log_append_only and fn_audit_log_no_truncate back the two "
            + "append-only triggers");
        (await CountAsync(connection, EducationFunctionQuery)).Should().Be(3L,
            "each Education parent relation has its own invoker scope check");
        (await CountAsync(connection, InboxFunctionQuery)).Should().Be(1L,
            "fn_inbox_messages_immutable backs the shared inbox append-only trigger");
        (await CountAsync(connection, IdentityFunctionQuery)).Should().Be(15L,
            "the reversible Identity prefix includes global/contextual functions and all three self-entry functions");

        (await CountAsync(connection, JobFunctionQuery)).Should().BeGreaterThan(0,
            "the new job guards must be installed before their reversal is tested");
        (await CountAsync(connection, VendorSequenceQuery)).Should().Be(9L);

        await _fixture.RollBackAsync();

        // The history tables survive: `database update 0` empties them, it does not
        // drop them. Everything the six chains created is gone.
        (await CountAsync(connection, TablesQuery)).Should().Be(MigrationChains.HistoryTables.Length);
        (await CountAsync(connection, FunctionQuery)).Should().Be(0L);

        // The audit triggers went with their table; the FUNCTIONS did not, and a
        // Down() that dropped only the tables would leave both behind. Re-applying Up
        // would then keep whichever body happened to be there, because CREATE FUNCTION
        // with a matching signature is not an error the migration surfaces.
        (await CountAsync(connection, AuditFunctionQuery)).Should().Be(0L);
        (await CountAsync(connection, EducationFunctionQuery)).Should().Be(0L);
        (await CountAsync(connection, InboxFunctionQuery)).Should().Be(0L);
        (await CountAsync(connection, IdentityFunctionQuery)).Should().Be(0L);
        (await CountAsync(connection, PolicyQuery)).Should().Be(0L);

        (await CountAsync(connection, JobFunctionQuery)).Should().Be(0L);
        (await CountAsync(connection, VendorSequenceQuery)).Should().Be(0L);

        // Reinstall the complete current chains, including forward-only retained-evidence heads.
        await MigrationChains.ApplyAllAsync(_fixture.Postgres.MigrationConnectionString);
        (await CountAsync(connection, TablesQuery)).Should().Be(
            SchemaTableClasses.Data.Length + MigrationChains.HistoryTables.Length);
        (await CountAsync(connection, "SELECT count(*) FROM pg_class WHERE relnamespace='public'::regnamespace AND relkind='r' AND relname IN ('tenant_custom_field_defs','membership_field_consents')"))
            .Should().Be(2, "both current custom-field tables were restored");
        await SchemaTableClasses.AssertCompleteAsync(connection);
        (await CountAsync(connection, FunctionQuery)).Should().Be(1L);
        (await CountAsync(connection, AuditFunctionQuery)).Should().Be(2L);
        (await CountAsync(connection, EducationFunctionQuery)).Should().Be(3L);
        (await CountAsync(connection, InboxFunctionQuery)).Should().Be(1L);
        (await CountAsync(connection, IdentityFunctionQuery)).Should().Be(39L,
            "current Identity also installs three provider definers, one target transition guard, the federation connection guard, the operator subject resolver, the authority key guard, "
            + "the four data-request guards with their chunk and completed-export completeness checks, the retained own data-request scope definer, "
            + "the request guard's User status witness, the delayed provider mirror's subject status, the Role creation capture and verification functions "
            + "the confined Identity request verifier for Audit self exports and both delayed job eligibility projections");
        (await CountAsync(connection, "SELECT count(*) FROM pg_proc WHERE pronamespace='public'::regnamespace AND proname='fn_jobs_verify_subject_export_attempt'"))
            .Should().Be(1L);
        (await CountAsync(connection, "SELECT count(*) FROM pg_proc WHERE pronamespace='audit_export_private'::regnamespace"))
            .Should().Be(3L);
        await _fixture.AssertCurrentHeadsRefuseReversalAsync();
        await EducationSchemaSeed.SeedAsync(_fixture.Postgres.AppConnectionString);
        await using var app = await PostgresFixture.OpenAsync(_fixture.Postgres.AppConnectionString);
        await using var transaction = await app.BeginTransactionAsync();
        await EducationSchemaSeed.AnnounceAsync(app, transaction, SchemaFixture.TenantA, null);
        foreach (var table in EducationSchemaSeed.Tables)
        {
            (await SchemaQueries.CountAsync(app, $"SELECT count(*) FROM {table}", transaction))
                .Should().Be(1L, "reapplied constraints and policies must admit a real app write and scoped read");
        }
    }

    private const string JobFunctionQuery =
        "SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace "
        + "AND (proname LIKE 'fn_background_job%' OR proname LIKE 'fn_hangfire%')";

    private const string VendorSequenceQuery =
        "SELECT count(*) FROM pg_class WHERE relnamespace = 'public'::regnamespace AND relkind = 'S' "
        + "AND relname IN ('aggregatedcounter_id_seq','counter_id_seq','hash_id_seq','job_id_seq',"
        + "'jobparameter_id_seq','jobqueue_id_seq','list_id_seq','set_id_seq','state_id_seq')";

    private const string TablesQuery =
        "SELECT count(*) FROM pg_class WHERE relnamespace = 'public'::regnamespace AND relkind = 'r'";

    private const string FunctionQuery =
        "SELECT count(*) FROM pg_proc WHERE proname = 'fn_organization_id_immutable'";

    private const string AuditFunctionQuery =
        "SELECT count(*) FROM pg_proc WHERE proname IN "
        + "('fn_audit_log_append_only', 'fn_audit_log_no_truncate')";

    private const string PolicyQuery =
        "SELECT count(*) FROM pg_policies WHERE schemaname = 'public'";

    private const string InboxFunctionQuery =
        "SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace "
        + "AND proname = 'fn_inbox_messages_immutable'";

    private const string IdentityFunctionQuery =
        "SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname LIKE 'fn_identity_%'";

    private const string EducationFunctionQuery =
        "SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace "
        + "AND proname IN ('fn_lessons_parent_scope', 'fn_course_translations_parent_scope', "
        + "'fn_lesson_translations_parent_scope')";

    private static async Task<long> CountAsync(System.Data.Common.DbConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, (NpgsqlConnection)connection);
        return (long)(await command.ExecuteScalarAsync())!;
    }
}

/// <summary>
/// Its own container: this fixture destroys the schema, so it cannot share one
/// with the cases that read it.
/// </summary>
public sealed class MigrationRollbackFixture : IAsyncLifetime
{
    public PostgresFixture Postgres { get; } = new();

    public async Task InitializeAsync()
    {
        try
        {
            await Postgres.InitializeAsync();

            // Explicit historical prefixes are the reversal subjects. Applying latest
            // here would ask retained-evidence migrations to erase their authority.
            await using (var tenancy = CreateTenancy())
                await tenancy.GetService<IMigrator>().MigrateAsync(TenancyReversibleHead);
            await using (var platform = CreatePlatform())
                await platform.GetService<IMigrator>().MigrateAsync(PlatformReversibleHead);
            await using (var audit = CreateAudit()) await audit.Database.MigrateAsync();
            await using (var identity = CreateIdentity())
                await identity.GetService<IMigrator>().MigrateAsync(IdentityReversibleHead);
            await using (var customization = CreateCustomization())
                await customization.GetService<IMigrator>().MigrateAsync(CustomizationReversibleHead);
            await using (var education = CreateEducation()) await education.Database.MigrateAsync();
        }
        catch
        {
            await DisposeAsync();
            throw;
        }
    }

    public async Task DisposeAsync() => await Postgres.DisposeAsync();

    private const string TenancyReversibleHead = "20261017210806_grant_job_lifecycle_projection";
    private const string PlatformReversibleHead = "20261017231821_index_background_job_control_quarantines";
    private const string IdentityReversibleHead = "20261028155736_add_identity_self_entry";
    private const string CustomizationReversibleHead = "20260906100809_create_customization_schema";

    public async Task AssertCurrentHeadsRefuseReversalAsync()
    {
        // The same Audit Down that worked for the historical Identity prefix above must now preserve
        // the derived key and both indexes used by the installed self-export projection.
        await using (var audit = CreateAudit())
        {
            var before = await SchemaStateAsync();
            Func<Task> reverse = () => audit.GetService<IMigrator>().MigrateAsync("20261122074947_index_audit_log_data_request_selection");
            var refusal = (await reverse.Should().ThrowAsync<PostgresException>()).Which;
            refusal.SqlState.Should().Be(PostgresErrorCodes.RaiseException);
            refusal.MessageText.Should().Be("The installed subject export projection requires its Audit indexes and derived key.");
            (await SchemaStateAsync()).Should().Be(before);
        }

        await using var tenancy = CreateTenancy();
        await using var platform = CreatePlatform();
        await using var identity = CreateIdentity();
        await using var customization = CreateCustomization();
        // Historical refusal contracts remain explicit even when newer reversible
        // migrations now precede these guards in the chain.
        Action retainedDefaults = () => _ = new LearnStack.Modules.Tenancy.Infrastructure.Persistence.Migrations.guard_retained_tenancy_defaults().DownOperations;
        retainedDefaults.Should().Throw<NotSupportedException>().WithMessage("Retained default fencing requires a reviewed forward migration.");
        Action invitationParent = () => _ = new LearnStack.Modules.Identity.Infrastructure.Persistence.Migrations.lock_invitation_result_parent().DownOperations;
        invitationParent.Should().Throw<NotSupportedException>().WithMessage("Parent scope locking requires a reviewed forward migration.");
        Action envelopeParent = () => _ = new LearnStack.Infrastructure.Persistence.Migrations.lock_invitation_envelope_parent().DownOperations;
        envelopeParent.Should().Throw<NotSupportedException>().WithMessage("Parent scope locking requires a reviewed forward migration.");
        Action retainedFields = () => _ = new LearnStack.Modules.Identity.Infrastructure.Persistence.Migrations.membership_revision_pinned_custom_fields().DownOperations;
        retainedFields.Should().Throw<NotSupportedException>().WithMessage("Retained membership custom fields require a reviewed forward migration.");
        Action recoveryAnchor = () => _ = new LearnStack.Modules.Identity.Infrastructure.Persistence.Migrations.preserve_provider_recovery_anchor().DownOperations;
        recoveryAnchor.Should().Throw<NotSupportedException>().WithMessage("Provider recovery continuity requires a forward repair.");
        Action collision = () => _ = new LearnStack.Modules.Identity.Infrastructure.Persistence.Migrations.classify_retained_provider_collision().DownOperations;
        collision.Should().Throw<NotSupportedException>().WithMessage("Provider receipt collision classification requires a forward repair.");
        Action federation = () => _ = new LearnStack.Modules.Identity.Infrastructure.Persistence.Migrations.add_federation_connections().DownOperations;
        federation.Should().Throw<NotSupportedException>().WithMessage("Federation connection storage requires a reviewed forward migration.");
        Action releaseV4 = () => _ = new LearnStack.Modules.Identity.Infrastructure.Persistence.Migrations.role_registry_release_v4().DownOperations;
        releaseV4.Should().Throw<NotSupportedException>().WithMessage("Role release adoption requires a reviewed forward migration.");
        Action operatorResolver = () => _ = new LearnStack.Modules.Identity.Infrastructure.Persistence.Migrations.add_operator_subject_resolver().DownOperations;
        operatorResolver.Should().Throw<NotSupportedException>().WithMessage("Operator subject resolution requires a reviewed forward migration.");
        Action authorityRebind = () => _ = new LearnStack.Modules.Identity.Infrastructure.Persistence.Migrations.add_identity_authority_rebind().DownOperations;
        authorityRebind.Should().Throw<NotSupportedException>().WithMessage("The issuer-rebind storage requires a reviewed forward migration.");
        Action federationProjection = () => _ = new LearnStack.Modules.Identity.Infrastructure.Persistence.Migrations.grant_platform_federation_projection().DownOperations;
        federationProjection.Should().Throw<NotSupportedException>().WithMessage("The platform federation projection grant requires a reviewed forward migration.");
        Action dataRequests = () => _ = new LearnStack.Modules.Identity.Infrastructure.Persistence.Migrations.add_data_subject_requests().DownOperations;
        dataRequests.Should().Throw<NotSupportedException>().WithMessage("Data request storage requires a reviewed forward migration.");
        Action protectedReceipts = () => _ = new LearnStack.Infrastructure.Persistence.Migrations.add_custom_field_protected_receipts().DownOperations;
        protectedReceipts.Should().Throw<NotSupportedException>().WithMessage("Retained custom field receipts require a reviewed forward migration.");
        Action deliveryInspection = () => _ = new LearnStack.Infrastructure.Persistence.Migrations.grant_platform_delivery_inspection().DownOperations;
        deliveryInspection.Should().Throw<NotSupportedException>().WithMessage("The platform role's column grants require a reviewed forward migration.");
        Action dataRequestReceipts = () => _ = new LearnStack.Infrastructure.Persistence.Migrations.add_data_request_protected_receipts().DownOperations;
        dataRequestReceipts.Should().Throw<NotSupportedException>().WithMessage("Retained data request receipts require a reviewed forward migration.");
        Action ownDataRequestScopes = () => _ = new LearnStack.Modules.Identity.Infrastructure.Persistence.Migrations.add_own_data_request_scopes().DownOperations;
        ownDataRequestScopes.Should().Throw<NotSupportedException>().WithMessage("The retained own data-request scope requires a reviewed forward migration.");
        Action platformDataRequests = () => _ = new LearnStack.Modules.Identity.Infrastructure.Persistence.Migrations.grant_platform_data_request_operations().DownOperations;
        platformDataRequests.Should().Throw<NotSupportedException>().WithMessage("The platform data-request operations require a reviewed forward migration.");
        Action erasureClearing = () => _ = new LearnStack.Modules.Identity.Infrastructure.Persistence.Migrations.admit_erasure_profile_clearing().DownOperations;
        erasureClearing.Should().Throw<NotSupportedException>().WithMessage("The erasure profile clearing requires a reviewed forward migration.");
        Action accountClosure = () => _ = new LearnStack.Modules.Identity.Infrastructure.Persistence.Migrations.admit_account_closure().DownOperations;
        accountClosure.Should().Throw<NotSupportedException>().WithMessage("The account closure storage requires a reviewed forward migration.");
        Action providerSubjectStatus = () => _ = new LearnStack.Modules.Identity.Infrastructure.Persistence.Migrations.refuse_closing_provider_event_delivery().DownOperations;
        providerSubjectStatus.Should().Throw<NotSupportedException>().WithMessage("The provider event subject status requires a reviewed forward migration.");
        Action closureFinalize = () => _ = new LearnStack.Modules.Identity.Infrastructure.Persistence.Migrations.admit_closure_finalize().DownOperations;
        closureFinalize.Should().Throw<NotSupportedException>().WithMessage("The closure finalize storage requires a reviewed forward migration.");
        Action guardHardening = () => _ = new LearnStack.Modules.Identity.Infrastructure.Persistence.Migrations.harden_closure_request_guard().DownOperations;
        guardHardening.Should().Throw<NotSupportedException>().WithMessage("The closure request guard hardening requires a reviewed forward migration.");
        Action readmittedErasure = () => _ = new LearnStack.Modules.Identity.Infrastructure.Persistence.Migrations
            .block_readmitted_administrator_erasure().DownOperations;
        readmittedErasure.Should().Throw<NotSupportedException>()
            .WithMessage("Blocked administrator erasure receipts require a reviewed forward migration.");
        Action exportHold = () => _ = new LearnStack.Modules.Identity.Infrastructure.Persistence.Migrations.admit_export_hold_refusal().DownOperations;
        exportHold.Should().Throw<NotSupportedException>().WithMessage("Blocked export receipts require a reviewed forward migration.");
        Action identityEpoch = () => _ = new LearnStack.Modules.Identity.Infrastructure.Persistence.Migrations.bind_identity_role_creation_transaction().DownOperations;
        identityEpoch.Should().Throw<NotSupportedException>().WithMessage("Identity transaction witnesses require a reviewed forward migration.");
        Action tenancyEpoch = () => _ = new LearnStack.Modules.Tenancy.Infrastructure.Persistence.Migrations.bind_tenant_creation_transaction().DownOperations;
        tenancyEpoch.Should().Throw<NotSupportedException>().WithMessage("Tenancy transaction witnesses require a reviewed forward migration.");
        Action closureWitness = () => _ = new LearnStack.Modules.Identity.Infrastructure.Persistence.Migrations.require_account_closure_witness().DownOperations;
        closureWitness.Should().Throw<NotSupportedException>().WithMessage("User closure witnesses require a reviewed forward migration.");
        Action subjectExport = () => _ = new LearnStack.Modules.Identity.Infrastructure.Persistence.Migrations.bind_subject_export_projection().DownOperations;
        subjectExport.Should().Throw<NotSupportedException>().WithMessage("The subject export projection requires a reviewed forward migration.");

        foreach (var (context, immediate, historical, head, reason) in new (DbContext, string, string, string, string)[]
        {
            (tenancy, "20261109230237_membership_field_consent_evidence", TenancyReversibleHead,
                "20261212080110_bind_tenant_creation_transaction", "Tenancy transaction witnesses require a reviewed forward migration."),
            (platform, "20261122160000_add_data_request_protected_receipts", PlatformReversibleHead,
                "20261212110100_verify_subject_export_attempt", "The subject export attempt verifier requires a reviewed forward migration."),
            (identity, "20261212110200_bind_subject_export_projection", IdentityReversibleHead,
                "20261212160000_order_delayed_jobs_with_closure", "Closure job eligibility requires a reviewed forward migration."),
            (customization, CustomizationReversibleHead, CustomizationReversibleHead,
                "20261109230218_membership_custom_field_definitions", "Retained custom field definitions require a reviewed forward migration."),
        })
        {
            (await context.Database.GetAppliedMigrationsAsync()).Last().Should().Be(head);
            foreach (var target in new[] { immediate, historical }.Distinct(StringComparer.Ordinal))
            {
                var before = await SchemaStateAsync();
                Func<Task> reverse = () => context.GetService<IMigrator>().MigrateAsync(target);
                (await reverse.Should().ThrowAsync<NotSupportedException>()).Which.Message.Should().Be(reason);
                (await SchemaStateAsync()).Should().Be(before, "a refused reversal must preserve definitions, grants, policies, triggers and every migration history");
            }
        }
    }

    private async Task<string> SchemaStateAsync()
    {
        await using var connection = (NpgsqlConnection)await PostgresFixture.OpenAsync(Postgres.MigrationConnectionString);
        await using var command = new NpgsqlCommand("""
            SELECT jsonb_build_object(
                'relations',(SELECT jsonb_agg(jsonb_build_array(c.relnamespace,c.relname,c.relkind,c.relowner,c.relacl,c.relrowsecurity,c.relforcerowsecurity) ORDER BY c.relnamespace,c.relname)
                    FROM pg_class c WHERE c.relnamespace IN ('public'::regnamespace,'audit_export_private'::regnamespace)),
                'columns',(SELECT jsonb_agg(jsonb_build_array(c.relnamespace,c.relname,a.attnum,a.attname,a.atttypid,a.atttypmod,a.attnotnull,a.attidentity,a.attacl,
                        pg_get_expr(d.adbin,d.adrelid)) ORDER BY c.relnamespace,c.relname,a.attnum)
                    FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid LEFT JOIN pg_attrdef d ON d.adrelid=a.attrelid AND d.adnum=a.attnum
                    WHERE c.relnamespace IN ('public'::regnamespace,'audit_export_private'::regnamespace) AND a.attnum>0 AND NOT a.attisdropped),
                'constraints',(SELECT jsonb_agg(jsonb_build_array(c.conname,c.conrelid,pg_get_constraintdef(c.oid)) ORDER BY c.conrelid,c.conname)
                    FROM pg_constraint c WHERE c.connamespace IN ('public'::regnamespace,'audit_export_private'::regnamespace)),
                'indexes',(SELECT jsonb_agg(to_jsonb(i) ORDER BY i.schemaname,i.indexname) FROM pg_indexes i WHERE i.schemaname IN ('public','audit_export_private')),
                'functions',(SELECT jsonb_agg(jsonb_build_array(p.oid,p.proowner,p.proacl,pg_get_functiondef(p.oid)) ORDER BY p.oid)
                    FROM pg_proc p WHERE p.pronamespace IN ('public'::regnamespace,'audit_export_private'::regnamespace)),
                'triggers',(SELECT jsonb_agg(jsonb_build_array(t.tgrelid,t.tgname,t.tgenabled,pg_get_triggerdef(t.oid)) ORDER BY t.tgrelid,t.tgname)
                    FROM pg_trigger t JOIN pg_class c ON c.oid=t.tgrelid WHERE c.relnamespace IN ('public'::regnamespace,'audit_export_private'::regnamespace) AND NOT t.tgisinternal),
                'policies',(SELECT jsonb_agg(to_jsonb(p) ORDER BY p.schemaname,p.tablename,p.policyname) FROM pg_policies p WHERE p.schemaname IN ('public','audit_export_private')))::text
            """, connection);
        var state = new List<string> { (string)(await command.ExecuteScalarAsync())! };
        foreach (var history in MigrationChains.HistoryTables)
        {
            await using var rows = new NpgsqlCommand($"SELECT COALESCE(jsonb_agg(to_jsonb(h) ORDER BY h.\"MigrationId\"),'[]'::jsonb)::text FROM \"{history}\" h", connection);
            state.Add((string)(await rows.ExecuteScalarAsync())!);
        }
        return string.Join('\n', state);
    }

    /// <summary>
    /// Reverses the installed historical prefixes in dependency order. Dependents
    /// release references before the chain owning a shared table or function reverses.
    /// </summary>
    public async Task RollBackAsync()
    {
        // Disposable-schema reversal only: normal deployment never retires permanent
        // bindings by rolling this chain back. Release Audit witness dependencies first.
        await using (var identity = CreateIdentity())
        {
            await identity.GetService<IMigrator>().MigrateAsync(Migration.InitialDatabase);
        }

        // Education first: its four immutability triggers call Tenancy's function.
        await using (var education = CreateEducation())
        {
            await education.GetService<IMigrator>().MigrateAsync(Migration.InitialDatabase);
        }

        // Audit next, because it depends on another chain's tables:
        // fk_audit_config_tenant references `tenants` with ON DELETE RESTRICT, and a
        // DROP TABLE tenants while audit_config still exists fails on the dependency
        // rather than on any row. Reversal order is application order reversed, which
        // is what makes that fall out rather than have to be remembered.
        await using (var audit = CreateAudit())
        {
            await audit.GetService<IMigrator>().MigrateAsync(Migration.InitialDatabase);
        }

        await using (var customization = CreateCustomization())
        {
            await customization.GetService<IMigrator>().MigrateAsync(Migration.InitialDatabase);
        }

        await using (var platform = CreatePlatform())
        {
            await platform.GetService<IMigrator>().MigrateAsync(Migration.InitialDatabase);
        }

        await using var tenancy = CreateTenancy();
        await tenancy.GetService<IMigrator>().MigrateAsync(Migration.InitialDatabase);
    }

    private TenancyDbContext CreateTenancy() =>
        new(
            new DbContextOptionsBuilder<TenancyDbContext>()
                .UseNpgsql(Postgres.MigrationConnectionString, npgsql =>
                    npgsql.MigrationsHistoryTable(TenancyDbContextFactory.HistoryTable))
                .Options,
            StaticTenantContextAccessor.Unresolved);

    private IdentityDbContext CreateIdentity() =>
        new(new DbContextOptionsBuilder<IdentityDbContext>()
            .UseNpgsql(Postgres.MigrationConnectionString, provider =>
                provider.MigrationsHistoryTable(IdentityDbContextFactory.HistoryTable)).Options,
            StaticTenantContextAccessor.Unresolved, EmptyIdentityScope.Instance);

    private EducationDbContext CreateEducation() =>
        new(
            new DbContextOptionsBuilder<EducationDbContext>()
                .UseNpgsql(Postgres.MigrationConnectionString, npgsql =>
                    npgsql.MigrationsHistoryTable(EducationDbContextFactory.HistoryTable))
                .Options,
            StaticTenantContextAccessor.Unresolved);

    private PlatformDbContext CreatePlatform() =>
        new(new DbContextOptionsBuilder<PlatformDbContext>()
            .UseNpgsql(Postgres.MigrationConnectionString, npgsql =>
                npgsql.MigrationsHistoryTable(PlatformDbContextFactory.HistoryTable))
            .Options);

    private AuditDbContext CreateAudit() =>
        new(
            new DbContextOptionsBuilder<AuditDbContext>()
                .UseNpgsql(Postgres.MigrationConnectionString, npgsql =>
                    npgsql.MigrationsHistoryTable(AuditDbContextFactory.HistoryTable))
                .Options,
            StaticTenantContextAccessor.Unresolved);

    private CustomizationDbContext CreateCustomization() =>
        new(
            new DbContextOptionsBuilder<CustomizationDbContext>()
                .UseNpgsql(Postgres.MigrationConnectionString, npgsql =>
                    npgsql.MigrationsHistoryTable(CustomizationDbContextFactory.HistoryTable))
                .Options,
            StaticTenantContextAccessor.Unresolved);
}
