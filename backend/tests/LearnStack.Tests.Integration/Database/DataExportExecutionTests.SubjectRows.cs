using System.Globalization;
using System.Text.Json;
using FluentAssertions;
using LearnStack.Modules.Audit.Infrastructure.Persistence;
using LearnStack.Modules.Identity.Infrastructure.Bindings;
using LearnStack.Modules.Identity.Infrastructure.Persistence;
using LearnStack.SharedKernel.DataProtection;
using LearnStack.SharedKernel.Identifiers;
using LearnStack.SharedKernel.Identity;
using LearnStack.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Xunit;
using static LearnStack.Tests.Integration.Database.IdentityMembershipFixture;

namespace LearnStack.Tests.Integration.Database;

public sealed partial class DataExportExecutionTests
{
    [Fact]
    public async Task The_projection_upgrade_indexes_retained_and_new_global_creations_without_indexing_unrelated_metadata()
    {
        await using var database = await DisposableSchemaDatabase.CreateAsync(fixture.Postgres, applyMigrations: false);
        _database = database;
        await MigrationChains.ApplyTenancyAsync(database.MigrationConnectionString);
        await using var audit = new AuditDbContext(new DbContextOptionsBuilder<AuditDbContext>()
            .UseNpgsql(database.MigrationConnectionString, provider =>
                provider.MigrationsHistoryTable(AuditDbContextFactory.HistoryTable)).Options, StaticTenantContextAccessor.Unresolved);
        await audit.GetService<IMigrator>().MigrateAsync("20261122074947_index_audit_log_data_request_selection");
        await using (var identity = new IdentityDbContext(new DbContextOptionsBuilder<IdentityDbContext>()
            .UseNpgsql(database.MigrationConnectionString, provider =>
                provider.MigrationsHistoryTable(IdentityDbContextFactory.HistoryTable)).Options,
            StaticTenantContextAccessor.Unresolved, EmptyIdentityScope.Instance))
            await identity.GetService<IMigrator>().MigrateAsync("20261028155736_add_identity_self_entry");
        await using (var owner = (NpgsqlConnection)await PostgresFixture.OpenAsync(database.MigrationConnectionString))
            await IdentityAuthorityDeploymentInstaller.InstallAsync(owner, Authority);
        await InsertUserAsync(database.AppConnectionString, PersonA);
        var key = ExportSubject(PersonA).SubjectKey.Hex;
        await using (var app = await OpenAppAsync())
        await using (var transaction = await app.BeginTransactionAsync())
        {
            await ScopeAsync(app, transaction, SchemaFixture.TenantA);
            await ExecuteAsync(app, transaction, """
                INSERT INTO public.audit_log(id,"timestamp",tenant_id,module,operation,operation_type,operation_class,outcome,metadata)
                VALUES(uuidv7(),now(),@tenant,'identity','fixture.metadata','SecurityEvent','Must','success',
                    jsonb_build_object('identity_subject_key',@key::text)),
                    (uuidv7(),now(),@tenant,'tenancy','fixture.nonpersonal','Action','Must','success',NULL)
                """, ("tenant", SchemaFixture.TenantA), ("key", key));
            await transaction.CommitAsync();
        }

        await audit.Database.MigrateAsync();
        await AddFailedCreationAsync(PersonA);

        await using (var app = await OpenAppAsync())
        await using (var transaction = await app.BeginTransactionAsync())
        {
            await ScopeAsync(app, transaction, SchemaFixture.TenantA);
            (await ScalarAsync<long>(app, transaction, """
                SELECT count(*) FROM public.audit_log WHERE operation IN ('fixture.metadata','fixture.nonpersonal')
                    AND identity_creation_subject_key IS NULL
                """)).Should().Be(2);
            (await ScalarAsync<bool>(app, transaction, """
                SELECT attgenerated='s' AND atttypid='text'::regtype FROM pg_attribute
                WHERE attrelid='public.audit_log'::regclass AND attname='identity_creation_subject_key' AND NOT attisdropped
                """)).Should().BeTrue();
            var indexes = await SchemaQueries.ReadStringsAsync(app, """
                SELECT replace(pg_get_indexdef(indexrelid), '"', '') FROM pg_index
                WHERE indrelid='public.audit_log'::regclass AND indisvalid AND indisready
                    AND indexrelid IN ('public.ix_audit_log_subject_actor'::regclass, 'public.ix_audit_log_subject_creation'::regclass)
                ORDER BY 1
                """, transaction);
            indexes.Should().Equal(
                "CREATE INDEX ix_audit_log_subject_actor ON public.audit_log USING btree (tenant_id, actor_user_id, timestamp DESC, id DESC) WHERE (actor_user_id IS NOT NULL)",
                "CREATE INDEX ix_audit_log_subject_creation ON public.audit_log USING btree (identity_creation_subject_key, timestamp DESC, id DESC) WHERE (identity_creation_subject_key IS NOT NULL)");
        }

        // The Platform credential checks physical storage and the existing redaction trigger only.
        // The disclosure tests below read through the registered learnstack_app job.
        await using var platform = (NpgsqlConnection)await PostgresFixture.OpenAsync(database.PlatformConnectionString);
        (await ScalarAsync<bool>(platform, null, """
            INSERT INTO public.audit_log(id,"timestamp",tenant_id,module,operation,operation_type,operation_class,outcome,metadata)
            VALUES(uuidv7(),now(),@sentinel,'platform','fixture.other_platform','PlatformAdmin','Must','success',
                jsonb_build_object('identity_subject_key',@key::text))
            RETURNING identity_creation_subject_key IS NULL
            """, ("sentinel", TenantId.PlatformSentinel.Value), ("key", key))).Should().BeTrue(
                "another platform event cannot enter the creation index through a metadata name");
        (await SchemaQueries.ReadStringsAsync(platform, """
            SELECT outcome || ':' || identity_creation_subject_key FROM public.audit_log
            WHERE operation='identity.user.create' ORDER BY outcome
            """, null)).Should().Equal("failed:" + key, "success:" + key);
        (await ScalarAsync<string>(platform, null, """
            UPDATE public.audit_log SET after_state=NULL WHERE operation='identity.user.create'
                AND outcome='failed' AND after_state IS NOT NULL RETURNING identity_creation_subject_key
            """)).Should().Be(key, "redaction of an allowed payload preserves the generated key");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_self_export_merges_own_tenant_and_global_events_across_a_tied_page_boundary(bool tenantWide)
    {
        await using var database = await OpenDatabaseAsync();
        Guid? organization = tenantWide ? null : SchemaFixture.OrgA1;
        var created = await AddFailedCreationAsync(PersonA);
        await AddFailedCreationAsync(PersonB);
        await SeedSubjectRowsAsync(organization, created);
        await using var host = Host();
        var request = await FileExportAsync(SchemaFixture.TenantA, organization, PersonA, tenantWide ? LearnerMembershipA : BranchMembershipA1);

        var result = await RunAsync(host.Services, await SubmitAsync(SchemaFixture.TenantA, organization, request));

        result.CommitAcknowledged.Should().BeTrue("disposition {0}, code {1}", result.Decision.Disposition, result.Decision.ErrorCode);
        var stored = (await ArtifactsAsync(SchemaFixture.TenantA, organization, PersonA)).Single(item => item.Request == request);
        using var bundle = await DecryptAsync(host.Services, SchemaFixture.TenantA, organization, stored.Id);
        var audit = bundle.RootElement.GetProperty("sections").GetProperty("audit");
        var scope = audit.GetProperty("audit_scope").EnumerateArray().Single();
        scope.GetProperty("reach").GetString().Should().Be("tenant_subject_whole");
        scope.GetProperty("complete").GetBoolean().Should().BeTrue();
        scope.TryGetProperty("truncated", out _).Should().BeFalse();
        bundle.RootElement.GetProperty("truncated").EnumerateObject().Should().BeEmpty();
        var text = audit.GetRawText();
        Identifier().IsMatch(text).Should().BeFalse();
        text.Should().NotContain("private-canary").And.NotContain("subject_key").And.NotContain(ExportSubject(PersonA).SubjectKey.Hex)
            .And.NotContain("identity-bootstrap").And.NotContain("fixture-subject").And.NotContain("metadata");
        var entries = audit.GetProperty("entries").EnumerateArray().ToArray();
        var expected = Enumerable.Range(1, 199).Reverse().Select(number => "fixture.page." + number.ToString(CultureInfo.InvariantCulture))
            .Concat(["identity.user.create", "fixture.membership", "fixture.user", "fixture.actor", "identity.user.create", "fixture.old"]);
        entries.Select(row => row.GetProperty("operation").GetString()).Should().Equal(expected,
            "the failed attempt is row 200 of the tie and the actor/entity overlap appears exactly once");
        entries.Select(row => row.GetProperty("at").GetDateTimeOffset()).Should().BeInDescendingOrder();

        var global = entries.Where(row => row.GetProperty("operation").GetString() == "identity.user.create").ToArray();
        global.Select(row => row.GetProperty("outcome").GetString()).Should().Equal("failed", "success");
        global[1].GetProperty("at").GetDateTimeOffset().UtcDateTime.Should().Be(created);
        foreach (var row in global)
        {
            row.EnumerateObject().Select(item => item.Name).Should().Equal("at", "module", "operation", "outcome", "entity_type");
        }

        var membership = entries.Single(row => row.GetProperty("operation").GetString() == "fixture.membership");
        membership.GetProperty("actor").GetString().Should().Be("third_party");
        membership.TryGetProperty("ip_address", out _).Should().BeFalse();
        membership.TryGetProperty("user_agent", out _).Should().BeFalse();
        var after = membership.GetProperty("payload").GetProperty("after");
        after.GetProperty("Id").GetString().Should().Be("self");
        after.GetProperty("UserId").GetString().Should().Be("self");
        after.GetProperty("UpdatedBy").GetString().Should().Be("third_party");
        var actor = entries.Single(row => row.GetProperty("operation").GetString() == "fixture.actor");
        actor.GetProperty("actor").GetString().Should().Be("self");
        actor.GetProperty("ip_address").GetString().Should().Be("192.0.2.1");
        actor.GetProperty("user_agent").GetString().Should().Be("Personal/1");
        actor.TryGetProperty("payload", out _).Should().BeFalse();
    }

    [Fact]
    public async Task A_self_export_closes_a_capped_page_and_counts_tenant_and_sentinel_rows_in_one_receipt()
    {
        await using var database = await OpenDatabaseAsync();
        await using (var app = await OpenAppAsync())
        await using (var transaction = await app.BeginTransactionAsync())
        {
            await ScopeAsync(app, transaction, SchemaFixture.TenantA, SchemaFixture.OrgA2);
            await ExecuteAsync(app, transaction, """
                INSERT INTO public.audit_log(id,"timestamp",tenant_id,organization_id,actor_user_id,module,operation,operation_type,
                    operation_class,entity_type,entity_id,outcome,user_agent)
                SELECT uuidv7(), TIMESTAMPTZ '2000-01-01 00:00:00+00' + n * interval '1 second', @tenant, @organization, @person, 'identity',
                    'fixture.capped','SecurityEvent','Must','User',@person::text,'success', repeat('x',512)
                FROM generate_series(1,1000) n
                """, ("tenant", SchemaFixture.TenantA), ("organization", SchemaFixture.OrgA2), ("person", PersonA));
            await transaction.CommitAsync();
        }

        await using var host = Host(maxBytes: DataRequestLimits.MinimumBundleBytes);
        var request = await FileExportAsync(SchemaFixture.TenantA, null, PersonA, LearnerMembershipA);

        var result = await RunAsync(host.Services, await SubmitAsync(SchemaFixture.TenantA, null, request));

        result.CommitAcknowledged.Should().BeTrue("disposition {0}, code {1}", result.Decision.Disposition, result.Decision.ErrorCode);
        var stored = (await ArtifactsAsync(SchemaFixture.TenantA, null, PersonA)).Single(item => item.Request == request);
        using var bundle = await DecryptAsync(host.Services, SchemaFixture.TenantA, null, stored.Id);
        var audit = bundle.RootElement.GetProperty("sections").GetProperty("audit");
        var summary = audit.GetProperty("audit_scope").EnumerateArray().Single();
        summary.GetProperty("complete").GetBoolean().Should().BeFalse();
        var cap = summary.GetProperty("truncated");
        cap.GetProperty("reason").GetString().Should().Be("section_bytes");
        cap.GetProperty("limit").GetInt64().Should().Be(DataRequestLimits.MinimumBundleBytes / 2);
        var entries = audit.GetProperty("entries");
        entries[0].GetProperty("operation").GetString().Should().Be("identity.user.create");
        entries.GetArrayLength().Should().BeInRange(601, 799, "the cap cuts the fourth page");
        using var receipt = JsonDocument.Parse(stored.Truncation);
        foreach (var truncated in new[] { bundle.RootElement.GetProperty("truncated"), receipt.RootElement })
        {
            var counts = truncated.GetProperty("audit.entries");
            counts.GetProperty("included").GetInt64().Should().Be(entries.GetArrayLength());
            counts.GetProperty("total").GetInt64().Should().Be(1_001);
        }
    }

    [Fact]
    public async Task The_census_includes_retained_memberships_through_4096_and_omits_all_entries_at_4097()
    {
        await using var database = await OpenDatabaseAsync();
        // Fixture setup only. Three current memberships are already seeded. The actual export runs as learnstack_app.
        Task AddTombstonesAsync(int count) => fixture.Postgres.ExecuteAsSuperuserAsync($"""
            SET session_replication_role = replica;
            INSERT INTO public.memberships(id,tenant_id,organization_id,user_id,status,created_at,created_by,deleted_at,deleted_by)
            SELECT uuidv7(), '{SchemaFixture.TenantA}', '{SchemaFixture.OrgA2}', '{PersonA}', 'Revoked',
                clock_timestamp(), '{UserId.SystemActor.Value}', clock_timestamp(), '{UserId.SystemActor.Value}'
            FROM generate_series(1,{count});
            """, RebindProofSupport.DatabaseOf(database.MigrationConnectionString));
        await AddTombstonesAsync(4093);
        await using (var app = await OpenAppAsync())
        await using (var transaction = await app.BeginTransactionAsync())
        {
            await ScopeAsync(app, transaction, SchemaFixture.TenantA, SchemaFixture.OrgA2);
            await ExecuteAsync(app, transaction, """
                INSERT INTO public.audit_log(id,"timestamp",tenant_id,organization_id,actor_user_id,module,operation,operation_type,
                    operation_class,entity_type,entity_id,outcome)
                SELECT uuidv7(), now(), tenant_id, organization_id, @admin, 'identity','fixture.retained','SecurityEvent',
                    'Must','Membership',id::text,'success'
                FROM public.memberships WHERE user_id = @person AND status = 'Revoked'
                ORDER BY id DESC LIMIT 199
                """, ("admin", AdminA), ("person", PersonA));
            await transaction.CommitAsync();
        }

        await using var host = Host();
        var first = await FileExportAsync(SchemaFixture.TenantA, null, PersonA, LearnerMembershipA);
        var completed = await RunAsync(host.Services, await SubmitAsync(SchemaFixture.TenantA, null, first));
        completed.CommitAcknowledged.Should().BeTrue();
        var previous = (await ArtifactsAsync(SchemaFixture.TenantA, null, PersonA)).Single(item => item.Request == first);
        using var full = await DecryptAsync(host.Services, SchemaFixture.TenantA, null, previous.Id);
        var section = full.RootElement.GetProperty("sections").GetProperty("audit");
        section.GetProperty("entries").GetArrayLength().Should().Be(200,
            "the 199 retained entities and the creation fill a page, requiring an empty page before finish");
        section.GetProperty("audit_scope")[0].GetProperty("complete").GetBoolean().Should().BeTrue();

        await AddTombstonesAsync(1);
        var request = await FileExportAsync(SchemaFixture.TenantA, null, PersonA, LearnerMembershipA);

        var result = await RunAsync(host.Services, await SubmitAsync(SchemaFixture.TenantA, null, request));

        result.CommitAcknowledged.Should().BeTrue("disposition {0}, code {1}", result.Decision.Disposition, result.Decision.ErrorCode);
        var stored = (await ArtifactsAsync(SchemaFixture.TenantA, null, PersonA)).Single(item => item.Request == request);
        using var bundle = await DecryptAsync(host.Services, SchemaFixture.TenantA, null, stored.Id);
        var audit = bundle.RootElement.GetProperty("sections").GetProperty("audit");
        audit.TryGetProperty("entries", out _).Should().BeFalse("even the matching global creation is withheld");
        var summary = audit.GetProperty("audit_scope").EnumerateArray().Single();
        summary.GetProperty("reach").GetString().Should().Be("tenant_subject_whole");
        summary.GetProperty("complete").GetBoolean().Should().BeFalse();
        var limit = summary.GetProperty("truncated");
        limit.GetProperty("reason").GetString().Should().Be("membership_limit");
        limit.GetProperty("limit").GetInt32().Should().Be(4096);
        bundle.RootElement.GetProperty("truncated").TryGetProperty("audit.entries", out _).Should().BeFalse(
            "the census stops before selecting entries, so there is no entry count");
    }

    private static GlobalIdentitySubject ExportSubject(Guid user) =>
        new(Authority.AuthorityId, Authority.Issuer, "fixture-subject-" + user.ToString("N"));

    private async Task<DateTime> AddFailedCreationAsync(Guid user)
    {
        var subject = ExportSubject(user);
        await using var app = await OpenAppAsync();
        await using var transaction = await app.BeginTransactionAsync();
        await GlobalIdentitySchemaTests.AnnounceAsync(app, transaction, subject);
        var created = await ScalarAsync<DateTime>(app, transaction,
            "SELECT creation_audit_timestamp FROM public.users WHERE id=@user", ("user", user));
        await ExecuteAsync(app, transaction, """
            INSERT INTO public.audit_log(id,"timestamp",tenant_id,module,operation,operation_type,operation_class,entity_type,
                entity_id,outcome,after_state,metadata)
            VALUES(@id,@at,@sentinel,'identity','identity.user.create','SecurityEvent','Must','User',@entity,'failed',
                '{"Status":"private-canary"}'::jsonb,
                jsonb_build_object('identity_authority_id',@authority::text,'identity_subject_key',@key::text,
                    'identity_source','identity-bootstrap'))
            """, ("id", user == PersonA ? Guid.Parse("10000000-0000-7000-8000-000000000001") : Guid.CreateVersion7()),
            ("at", created.AddSeconds(2)), ("sentinel", TenantId.PlatformSentinel.Value), ("entity", Guid.CreateVersion7().ToString("D")),
            ("authority", subject.AuthorityId.Value), ("key", subject.SubjectKey.Hex));
        await transaction.CommitAsync();
        return created;
    }

    private async Task SeedSubjectRowsAsync(Guid? organization, DateTime created)
    {
        await using var app = await OpenAppAsync();
        await using var transaction = await app.BeginTransactionAsync();
        await ScopeAsync(app, transaction, SchemaFixture.TenantA, SchemaFixture.OrgA2);
        await ExecuteAsync(app, transaction, """
            INSERT INTO public.audit_log(id,"timestamp",tenant_id,organization_id,actor_user_id,module,operation,operation_type,
                operation_class,entity_type,entity_id,outcome)
            SELECT ('20000000-0000-7000-8000-' || lpad(n::text,12,'0'))::uuid, @tie, @tenant, @organization,
                @person,'identity','fixture.page.' || n,'SecurityEvent','Must','User',@person::text,'success'
            FROM generate_series(1,199) n
            """, ("tie", created.AddSeconds(2)), ("tenant", SchemaFixture.TenantA), ("organization", SchemaFixture.OrgA2),
            ("person", PersonA));
        await ExecuteAsync(app, transaction, """
            INSERT INTO public.audit_log(id,"timestamp",tenant_id,organization_id,actor_user_id,module,operation,operation_type,
                operation_class,entity_type,entity_id,outcome,ip_address,user_agent,after_state,metadata)
            VALUES ('09000000-0000-7000-8000-000000000001', @tie, @tenant, @organization, @admin, 'identity','fixture.membership',
                'SecurityEvent','Must','Membership',@branch::text,'success','192.0.2.2','private-canary',
                jsonb_build_object('Id',@branch::text,'UserId',@person::text,'UpdatedBy',@admin::text),'{"tag":"private-canary"}'),
                ('08000000-0000-7000-8000-000000000001', @tie, @tenant, @organization, @admin, 'identity','fixture.user',
                'SecurityEvent','Must','User',@person::text,'success',NULL,NULL,'{"name":"private-canary"}',NULL),
                ('07000000-0000-7000-8000-000000000001', @tie, @tenant, @organization, @person, 'identity','fixture.actor',
                'SecurityEvent','Must','Membership',@other::text,'success','192.0.2.1','Personal/1','{"name":"private-canary"}',NULL)
            """, ("tie", created.AddSeconds(2)), ("tenant", SchemaFixture.TenantA), ("organization", SchemaFixture.OrgA2),
            ("admin", AdminA), ("branch", BranchMembershipA2), ("person", PersonA), ("other", AdminMembershipA));
        await ScopeAsync(app, transaction, SchemaFixture.TenantA, organization);
        await ExecuteAsync(app, transaction, """
            INSERT INTO public.audit_log(id,"timestamp",tenant_id,organization_id,actor_user_id,module,operation,operation_type,
                operation_class,entity_type,entity_id,outcome)
            VALUES(uuidv7(),@old,@tenant,@organization,@person,'identity','fixture.old','SecurityEvent','Must','Invitation',NULL,'success'),
                (uuidv7(),@old,@tenant,@organization,@admin,'identity','fixture.unrelated','SecurityEvent','Must','User',@admin::text,'success')
            """, ("old", created.AddSeconds(-1)), ("tenant", SchemaFixture.TenantA), ("organization", organization),
            ("person", PersonA), ("admin", AdminA));
        await ScopeAsync(app, transaction, SchemaFixture.TenantB);
        await ExecuteAsync(app, transaction, """
            INSERT INTO public.audit_log(id,"timestamp",tenant_id,actor_user_id,module,operation,operation_type,
                operation_class,entity_type,entity_id,outcome)
            VALUES(uuidv7(),@old,@tenant,@person,'identity','fixture.foreign','SecurityEvent','Must','User',@person::text,'success')
            """, ("old", created.AddSeconds(-1)), ("tenant", SchemaFixture.TenantB), ("person", PersonA));
        await transaction.CommitAsync();
    }
}
