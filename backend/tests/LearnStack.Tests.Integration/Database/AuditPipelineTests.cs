using FluentAssertions;
using LearnStack.Modules.Customization.Application.Contracts.Customization;
using LearnStack.Modules.Tenancy.Application.Contracts.Locales;
using LearnStack.Modules.Tenancy.Application.Contracts.Tenant;
using LearnStack.SharedKernel.Audit;
using LearnStack.SharedKernel.Localization;
using LearnStack.SharedKernel.Persistence;
using LearnStack.SharedKernel.Results;
using LearnStack.Tools.Seeder;
using MediatR;
using LearnStack.Infrastructure.Caching;
using LearnStack.SharedKernel.Caching;
using LearnStack.SharedKernel.Identifiers;
using LearnStack.SharedKernel.Time;
using System.Diagnostics.Metrics;
using LearnStack.Infrastructure.Audit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Xunit;

namespace LearnStack.Tests.Integration.Database;

/// <summary>
/// A real command through the real pipeline, and the row it leaves in <c>audit_log</c>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Everything else in this suite proves a part.</b> The store writes rows against the
/// real table; the interceptor fills the capture; the behaviour classifies and reconciles
/// against doubles. None of that says a request produces a row — and until it does, every
/// one of those parts could be right while the thing they exist for never happens.
/// </para>
/// <para>
/// It runs the seeder's composition root because that is a real one: the same
/// <c>AddModuleDbContext</c>, the same <c>NpgsqlUnitOfWork</c>, the same catalogue merged
/// from the same module sources, and the same eight-step MediatR pipeline. A hand-built
/// provider would test the arrangement this case exists to doubt.
/// </para>
/// <para>
/// It connects as <c>learnstack_app</c>, which is the point: a non-owning
/// <c>NOBYPASSRLS</c> role. Connecting as the owner would pass against inert policies and
/// prove nothing about the half of the claim that is Row Level Security.
/// </para>
/// </remarks>
[Trait(RequiresDocker.Key, RequiresDocker.Value)]
[Collection(SharedSchema.Name)]
public sealed class AuditPipelineTests : IAsyncLifetime
{
    // The focused prefix keeps the production declaration, including the locale
    // prerequisite that must precede built-in initialization (ADR-0079/0080).
    private static readonly SeedTenant Tenant = SeedData.English;

    private readonly SchemaFixture _schema;
    private DisposableSchemaDatabase _database = null!; // Initialized by the per-test fixture.

    public AuditPipelineTests(SchemaFixture schema) => _schema = schema;

    public async Task InitializeAsync() => _database = await DisposableSchemaDatabase.CreateAsync(_schema.Postgres);

    public Task DisposeAsync() => _database.DisposeAsync().AsTask();

    /// <summary>
    /// Provisioning a tenant writes the two rows its matrix promises, on the business
    /// transaction.
    /// </summary>
    /// <remarks>
    /// Named for the catalogue rather than for the scenario: this is
    /// <see href="../../../../docs/standards/21-architecture-tests-catalogue.md">Standards
    /// 21</see>'s canonical rule, and a second spelling is the drift that document exists
    /// to prevent.
    /// </remarks>
    [Fact]
    public async Task MustClass_Audit_Writes_Share_The_Business_Transaction()
    {
        // ONE command, TWO rows — the case ADR-0033 Amendment 2 § 1 exists for.
        // ProvisionTenantCommand writes two aggregate roots on one transaction and the
        // Tenancy matrix classifies both MUST, so a singular reading of "one row per
        // request" would silently never write the Organization row the matrix promises.
        await using var dataSource = NpgsqlDataSource.Create(_database.AppConnectionString);

        await SeedPrefixAsync(dataSource);

        var rows = await RowsAsync(Tenant.TenantId.Value);

        // The six MUST subjects and the exact SHOULD locale prerequisite. The pair
        // is the point — ProvisionTenantCommand alone accounts for the first two —
        // and the rest are here because a case asserting only the pair would pass
        // while every other command audited nothing.
        rows.Select(row => row.Operation).Should().BeEquivalentTo(
            "tenancy.tenant.create",
            "tenancy.organization.create",
            "tenancy.organization.create",
            "tenancy.hostmapping.write",
            "tenancy.locale.write",
            "customization.content_type.initialize",
            "customization.level_taxonomy.initialize");

        rows.Count(row => row.Operation == "tenancy.organization.create").Should().Be(2,
            "the seed creates a second organization with CreateOrganizationCommand, and "
            + "one slug registered from two request types is one matrix row and two rows "
            + "in the log");
    }

    [Fact]
    public async Task A_MUST_row_that_cannot_be_written_takes_its_business_write_down_with_it()
    {
        // The rule's second clause, against the real pipeline: its catalogue entry said
        // Packet 9 implemented it here, and nothing here forced a failure (the fifth review
        // of Packet 9). A trigger refuses the audit insert for one host only, so the
        // command's MUST row fails at the commit boundary — and the mapping it describes must
        // not commit without it. The reconcile's standalone attempt carries the same key and
        // is refused the same way, which is the one state that reports on the health check.
        //
        // Atomicity is the proof because `xmin` cannot be — measured: EF Core wraps each
        // SaveChanges inside an open transaction in a savepoint, so the business rows carry
        // subtransaction ids while the audit row, raw SQL at the top level, carries the
        // parent's. Rows on one transaction show different `xmin`s.
        await using var dataSource = NpgsqlDataSource.Create(_database.AppConnectionString);
        await SeedBeforeHostAsync(dataSource);

        // This is the next admitted fixed-seed act, not an undeclared host that
        // would be refused before reaching the business write and audit trigger.
        var host = Tenant.Host;

        await ExecuteAsOwnerAsync(
            $$"""
            CREATE FUNCTION refuse_probe_audit() RETURNS trigger LANGUAGE plpgsql AS $fn$
            BEGIN
                IF NEW.entity_id = '{{host}}' THEN
                    RAISE EXCEPTION 'forced audit failure';
                END IF;
                RETURN NEW;
            END
            $fn$;
            CREATE TRIGGER refuse_probe_audit BEFORE INSERT ON audit_log
                FOR EACH ROW EXECUTE FUNCTION refuse_probe_audit();
            """);

        try
        {
            await using var provider = SeedComposition.Build(
                dataSource,
                new SeedTenantContext(Tenant.TenantId, null),
                NullLoggerFactory.Instance);

            var act = async () =>
            {
                await using var scope = provider.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ISender>().Send(HostCommand());
            };

            (await act.Should().ThrowAsync<AuditWriteFailedException>()).Which.Error.Code
                .Should().Be("audit_unavailable", "the edge answers it 503");

            (await CountAsync("SELECT count(*) FROM platform_host_to_tenant WHERE host = @key", host))
                .Should().Be(0, "a mapping whose MUST row could not be written did not happen");
            (await CountAsync("SELECT count(*) FROM audit_log WHERE entity_id = @key", host))
                .Should().Be(0, "the premise: the trigger refused both attempts");

            provider.GetRequiredService<IAuditHealth>().IsHealthy.Should().BeFalse(
                "the standalone attempt failed too, and that is what the check reports");
        }
        finally
        {
            await ExecuteAsOwnerAsync(
                """
                DROP TRIGGER refuse_probe_audit ON audit_log;
                DROP FUNCTION refuse_probe_audit();
                """);
        }
    }

    [Fact]
    public async Task Audit_Classification_Does_Not_Read_The_Database_On_The_Request_Path()
    {
        // AuditLogBehavior classifies at step 3, before TransactionBehavior announces the tenant
        // at step 6 — and audit_config carries ENABLE + FORCE row level security. A
        // classification query there would return ZERO ROWS SILENTLY, which is
        // indistinguishable from "this tenant has no overrides", so no catch could ever fire
        // (ADR-0033 § Decision). The in-process catalogue is what answers, and this is the case
        // that can tell the difference: with SELECT revoked the read would THROW rather than
        // filter, so a request that still completes and still writes its rows is a request that
        // never made it.
        await ExecuteAsOwnerAsync("REVOKE SELECT ON audit_config FROM learnstack_app;");

        try
        {
            await using var dataSource = NpgsqlDataSource.Create(_database.AppConnectionString);

            // Each prefix act must succeed: classification uses the in-process
            // catalogue, and an unavailable override read keeps the declared tier.
            await SeedPrefixAsync(dataSource);

            var rows = await RowsAsync(Tenant.TenantId.Value);

            rows.Where(row => MustOperations.Contains(row.Operation))
                .Should().NotBeEmpty("the MUST rows are written at the classification the catalogue carries")
                .And.OnlyContain(row => row.Outcome == "success",
                    "an unreadable audit_config changes nothing about the operations themselves");

            // The half the command cannot show, and it is not about the ANSWER. A read that
            // fails and a read that never happened return the same tier — the catch in
            // ClassifyAsync falls back to `declared` — so a case that only inspected the answer
            // would pass with the short-circuit deleted and every request reading the table.
            // Measured: moving the MUST short-circuit after the read left this file, and every
            // other suite, green. What separates the two is whether the DATA SOURCE was ever
            // asked for, and a Lazy whose factory records that is how this asks.
            var askedForMust = false;
            var mustTier = await Classifier(dataSource, () => askedForMust = true).ClassifyAsync(
                TenantId.From(SchemaFixture.TenantA),
                Operation("tenancy.tenant.create", OperationClass.Must),
                CancellationToken.None);

            mustTier.Should().Be(AuditClassification.Must);
            askedForMust.Should().BeFalse(
                "a MUST is not overridable, so classification answers it in process and never "
                + "opens a connection — the property this case is named for");

            // And the SHOULD, which is the tier that does reach the loader: the data source IS
            // asked for, the read fails under the REVOKE, and the declared tier still comes back
            // — ADR-0033's one non-rejecting failure.
            var askedForShould = false;
            var shouldTier = await Classifier(dataSource, () => askedForShould = true).ClassifyAsync(
                TenantId.From(SchemaFixture.TenantA),
                Operation("tenancy.tenant.create", OperationClass.Should),
                CancellationToken.None);

            shouldTier.Should().Be(AuditClassification.Should,
                "a tenant-override read failure falls back to the declared tier rather than "
                + "rejecting the operation (ADR-0033 § Decision)");
            askedForShould.Should().BeTrue(
                "the overridable tier is the one that reads, or the REVOKE above proves nothing");
        }
        finally
        {
            await ExecuteAsOwnerAsync("GRANT SELECT ON audit_config TO learnstack_app;");
        }
    }

    [Fact]
    public async Task The_row_carries_the_tenant_the_transaction_announced()
    {
        // The one value the row's own WITH CHECK accepts. A provisioning command runs
        // under an UNRESOLVED context by construction — the tenant does not exist yet — so
        // reading the context would give the all-zero tenant and the policy would refuse
        // the insert. Measured: it did, with 42501, before the behaviour read
        // IProvisionsTenant.ProvisioningTenantId instead (ADR-0044 § 2).
        await using var dataSource = NpgsqlDataSource.Create(_database.AppConnectionString);

        await SeedPrefixAsync(dataSource);

        var rows = await RowsAsync(Tenant.TenantId.Value);

        rows.Should().NotBeEmpty();
        rows.Should().OnlyContain(row => row.TenantId == Tenant.TenantId.Value);
        rows.Should().OnlyContain(row => row.Outcome == "success",
            "a clean seed refuses nothing");
    }

    [Fact]
    public async Task The_row_carries_the_snapshot_the_interceptor_captured()
    {
        // The whole seam, end to end: the interceptor captured the aggregate on
        // SaveChanges, the buffer held it across three flushes, and the store composed one
        // row from it on the business transaction. A snapshot that arrived empty here
        // would mean the interceptor never attached — which is exactly the failure that
        // reports success everywhere else.
        await using var dataSource = NpgsqlDataSource.Create(_database.AppConnectionString);

        await SeedPrefixAsync(dataSource);

        var tenantRow = (await RowsAsync(Tenant.TenantId.Value))
            .Single(row => row.Operation == "tenancy.tenant.create");

        tenantRow.EntityType.Should().Be("Tenant");
        tenantRow.EntityId.Should().Be(Tenant.TenantId.Value.ToString());

        // The EARLIEST capture's before state, and the tenant is created in this request —
        // so there is no prior state, and a non-null one would mean the merge walked past
        // the insert.
        tenantRow.BeforeState.Should().BeNull();

        tenantRow.AfterState.Should().NotBeNull();
        tenantRow.AfterState.Should().Contain(Tenant.Slug);

        // The LATEST capture's after state. ProvisionTenantCommand saves three times and
        // assigns the default organization on the third, so a merge that kept the first
        // capture would record a tenant that never had one.
        tenantRow.AfterState.Should().NotContain("\"DefaultOrganizationId\":null");
    }

    [Fact]
    public async Task The_host_mapping_row_carries_the_state_it_changed()
    {
        // The entity the first capture predicate would have missed. PlatformHostMapping is a
        // keyless projection row rather than an aggregate root, and a capture that only walked
        // roots wrote `tenancy.hostmapping.write` with no before, no after and no changes — a
        // row that records that something happened and not what.
        await using var dataSource = NpgsqlDataSource.Create(_database.AppConnectionString);

        await SeedPrefixAsync(dataSource);

        var mapping = (await RowsAsync(Tenant.TenantId.Value))
            .Single(row => row.Operation == "tenancy.hostmapping.write");

        mapping.EntityType.Should().Be("PlatformHostMapping");
        mapping.EntityId.Should().Be(Tenant.Host);

        mapping.BeforeState.Should().BeNull("the host is mapped for the first time here");
        mapping.AfterState.Should().NotBeNull().And.Contain(Tenant.Host,
            "the row says which host now points where");
        mapping.AfterState.Should().Contain("IsPubliclyLive",
            "and the flags that decide whether the host serves anything");

        // The tenant is the row's own column rather than a snapshot field: every row in
        // audit_log carries one, and repeating it inside the state would be a second place for
        // it to be wrong.
        mapping.TenantId.Should().Be(Tenant.TenantId.Value);
    }

    /// <summary>
    /// A refusal after both aggregates have been flushed must roll back both writes
    /// and leave exactly one independent failed row for each declared MUST intent.
    /// </summary>
    /// <remarks>
    /// The catalogue's canonical name. The fresh-instant half of the rule — the
    /// commit-in-doubt pair under one id, and the <c>23505</c> that is positive evidence
    /// rather than a failure — is asserted against the real table by
    /// <c>AuditStoreTests.The_indeterminate_pair_is_two_rows_under_one_id</c> and
    /// <c>A_duplicate_on_the_standalone_re_write_is_positive_evidence_and_is_swallowed</c>.
    /// </remarks>
    [Fact]
    public async Task Audit_Survives_Transaction_Rollback()
    {
        await using var dataSource = NpgsqlDataSource.Create(_database.AppConnectionString);
        await using var provider = SeedComposition.Build(dataSource, null, NullLoggerFactory.Instance);
        await using var scope = provider.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var request = new ProvisionTenantCommand(Tenant.TenantId, Tenant.Slug, Tenant.DisplayName,
            Tenant.DefaultOrganization.OrganizationId, Tenant.DefaultOrganization.Slug, Tenant.DefaultOrganization.DisplayName);
        var failure = new Error(new LocalizedMessage("lockey_business_rule_violation"));

        // Keep the registered behaviors in their real order. Only the innermost
        // delegate changes the handler's answer, after observing both inserts on
        // the live application-role transaction (not EF's tracked objects).
        RequestHandlerDelegate<Result<ProvisionedTenantDto>> run = async () =>
        {
            var handler = services.GetRequiredService<IRequestHandler<ProvisionTenantCommand, Result<ProvisionedTenantDto>>>();
            (await handler.Handle(request, CancellationToken.None)).IsSuccess.Should().BeTrue();
            var unit = services.GetRequiredService<IUnitOfWork>();
            await using var probe = unit.Connection.CreateCommand();
            probe.Transaction = unit.Transaction;
            probe.CommandText = """
                SELECT count(*) FROM tenants t
                JOIN organizations o ON o.tenant_id = t.id AND o.id = t.default_organization_id
                WHERE t.id = @tenant AND o.id = @org
                """;
            probe.Parameters.Add(new NpgsqlParameter("tenant", Tenant.TenantId.Value));
            probe.Parameters.Add(new NpgsqlParameter("org", request.DefaultOrganizationId.Value));
            (await probe.ExecuteScalarAsync()).Should().Be(1L);
            return Result.Fail<ProvisionedTenantDto>(failure);
        };
        foreach (var behavior in services.GetServices<IPipelineBehavior<ProvisionTenantCommand, Result<ProvisionedTenantDto>>>().Reverse())
        {
            var next = run;
            run = () => behavior.Handle(request, next, CancellationToken.None);
        }

        (await run()).Error.Should().BeSameAs(failure);
        var rows = await RowsAsync(Tenant.TenantId.Value);
        rows.Should().HaveCount(2).And.OnlyContain(row => row.Outcome == "failed");
        rows.Should().ContainSingle(row => row.Operation == "tenancy.tenant.create"
            && row.EntityId == Tenant.TenantId.Value.ToString());
        rows.Should().ContainSingle(row => row.Operation == "tenancy.organization.create"
            && row.EntityId == request.DefaultOrganizationId.Value.ToString());
        (await ScalarAsync("SELECT count(*) FROM tenants WHERE id = @tenant", Tenant.TenantId.Value)).Should().Be(0L);
        (await ScalarAsync("SELECT count(*) FROM organizations WHERE tenant_id = @tenant", Tenant.TenantId.Value)).Should().Be(0L);
    }

    [Fact]
    public async Task Repeated_seed_commands_record_each_refusal_without_changing_committed_rows()
    {
        // Completed seed acts skip writers. Explicitly repeat the commands to prove
        // real refusals retain audit intents after their business transaction rolls back.
        await using var dataSource = NpgsqlDataSource.Create(_database.AppConnectionString);

        await SeedPrefixAsync(dataSource);
        await using (var unresolved = SeedComposition.Build(dataSource, null, NullLoggerFactory.Instance))
        {
            (await unresolved.GetRequiredService<ISender>().Send(new ProvisionTenantCommand(
                Tenant.TenantId, Tenant.Slug, Tenant.DisplayName, Tenant.DefaultOrganization.OrganizationId,
                Tenant.DefaultOrganization.Slug, Tenant.DefaultOrganization.DisplayName))).IsFailure.Should().BeTrue();
        }
        // Observe the plural provisioning refusal before a second request can
        // contribute an Organization row with the same operation slug.
        var provisionRefusal = (await RowsAsync(Tenant.TenantId.Value))
            .Where(row => row.Outcome != "success").ToList();
        provisionRefusal.Should().HaveCount(2);
        provisionRefusal.Should().ContainSingle(row => row.Operation == "tenancy.tenant.create"
            && row.EntityId == Tenant.TenantId.Value.ToString());
        provisionRefusal.Should().ContainSingle(row => row.Operation == "tenancy.organization.create"
            && row.EntityId == null);

        await using (var resolved = SeedComposition.Build(dataSource,
            new SeedTenantContext(Tenant.TenantId, null), NullLoggerFactory.Instance))
        {
            (await resolved.GetRequiredService<ISender>().Send(new CreateOrganizationCommand(
                Tenant.SecondOrganization.OrganizationId, Tenant.SecondOrganization.Slug,
                Tenant.SecondOrganization.DisplayName))).IsFailure.Should().BeTrue();
        }

        var rows = await RowsAsync(Tenant.TenantId.Value);

        // The repeated commands REFUSE, and every refusal is recorded. That is the point rather
        // than an inconvenience: a repeated provisioning attempt is exactly the shape a
        // probe takes, and Audit Coverage justifies the whole `denied` class with it.
        rows.Count(row => row.Outcome == "success").Should().Be(7,
            "the six MUST rows and the exact SHOULD locale prerequisite are untouched");

        rows.Where(row => row.Outcome != "success").Should().NotBeEmpty(
            "the explicit refused commands are on the record too");

        rows.Where(row => row.Outcome != "success")
            .Should().OnlyContain(row => row.Outcome == "failed" || row.Outcome == "denied");

        // INTENTS ARE PLURAL, and a refusal is where that is easiest to get wrong: the refused
        // provisioning declares two — the tenant and its default organization — and both are
        // reconciled, so the refusal is two rows rather than one (ADR-0033 Amendment 2 § 1).
        // The immediate snapshot distinguishes provisioning's Organization intent
        // from the later standalone refusal with the same slug. Neither refused
        // Organization was constructed, so its instance remains undesignated.
        var refused = rows.Where(row => row.Outcome != "success").ToList();

        refused.Should().Contain(
            row => row.Operation == "tenancy.tenant.create"
                && row.EntityId == Tenant.TenantId.Value.ToString(),
            "the refused provisioning records its first intent");
        // The fixed-prefix guard refuses the standalone command before an
        // Organization exists to capture, so it names no instance either. The
        // earlier snapshot already proved provisioning's two independent intents;
        // this second invocation contributes exactly one further Organization row.
        refused.Should().HaveCount(provisionRefusal.Count + 1);
        var organizations = refused
            .Where(row => row.Operation == "tenancy.organization.create")
            .ToList();
        organizations.Should().HaveCount(2).And.OnlyContain(row => row.EntityId == null,
            "both refusals precede aggregate construction; incoming IDs are not captured resources");

        // And the refused run wrote no business row: the counts are the first run's, exactly.
        (await ScalarAsync("SELECT count(*) FROM tenants WHERE id = @tenant",
            Tenant.TenantId.Value)).Should().Be(1L,
            "a refused run leaves the row the first run committed and adds none");
        (await ScalarAsync("SELECT count(*) FROM organizations WHERE tenant_id = @tenant",
            Tenant.TenantId.Value)).Should().Be(2L,
            "the seed's two organizations, and the refused run added neither");
    }

    /// <summary>Reads one number as <c>learnstack_platform</c>, which the rows outlive a context.</summary>
    private async Task<long> ScalarAsync(string sql, Guid tenant)
    {
        await using var connection = await PostgresFixture.OpenAsync(
            _database.PlatformConnectionString);
        await using var command = new NpgsqlCommand(sql, (NpgsqlConnection)connection);
        command.Parameters.AddWithValue("tenant", tenant);

        return (long)(await command.ExecuteScalarAsync())!;
    }

    private sealed record Row(
        Guid TenantId,
        string Operation,
        string Outcome,
        string? EntityType,
        string? EntityId,
        string? BeforeState,
        string? AfterState);

    private static async Task SeedBeforeHostAsync(NpgsqlDataSource dataSource)
    {
        await SendSeedActAsync(dataSource, null, new ProvisionTenantCommand(
            Tenant.TenantId, Tenant.Slug, Tenant.DisplayName, Tenant.DefaultOrganization.OrganizationId,
            Tenant.DefaultOrganization.Slug, Tenant.DefaultOrganization.DisplayName));
        await SendSeedActAsync(dataSource, new SeedTenantContext(Tenant.TenantId, null),
            new CreateOrganizationCommand(Tenant.SecondOrganization.OrganizationId,
                Tenant.SecondOrganization.Slug, Tenant.SecondOrganization.DisplayName));
    }

    private static async Task SeedPrefixAsync(NpgsqlDataSource dataSource)
    {
        // Exercise the exact admitted prefix through the production composition;
        // do not alter the immutable continuation declarations to shorten a seed.
        await SeedBeforeHostAsync(dataSource);
        var context = new SeedTenantContext(Tenant.TenantId, null);
        await SendSeedActAsync(dataSource, context, HostCommand());
        long version = 1;
        foreach (var locale in Tenant.Curriculum!.Locales.OrderByDescending(value => value.IsDefault).ThenBy(value => value.Sort))
            await SendSeedActAsync(dataSource, context, new AddTenantLocaleCommand(version++, locale.Locale,
                locale.IsEnabled, locale.IsDefault, locale.Sort));
        await SendSeedActAsync(dataSource, context, new InitializeTenantContentTypeDefaultCommand());
        await SendSeedActAsync(dataSource, context, new InitializeTenantLevelTaxonomyDefaultCommand());
    }

    private static MapHostToTenantCommand HostCommand() => new(Tenant.Host,
        Tenant.MapHostToDefaultOrganization ? Tenant.DefaultOrganization.OrganizationId : null, true, true);

    private static async Task SendSeedActAsync<T>(NpgsqlDataSource dataSource, SeedTenantContext? context,
        IRequest<Result<T>> request)
    {
        await using var provider = SeedComposition.Build(dataSource, context, NullLoggerFactory.Instance);
        await using var scope = provider.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<ISender>().Send(request);
        result.IsSuccess.Should().BeTrue("each exact fixed-prefix act must be admitted by the production guards");
    }

    /// <summary>
    /// Reads the rows as <c>learnstack_platform</c>.
    /// </summary>
    /// <remarks>
    /// The READ is the bypass, and only the read: every row asserted here was written by
    /// <c>learnstack_app</c> under the policy. A test that also wrote as the platform role
    /// would prove nothing about the insert, which is the half that matters.
    /// </remarks>
    private async Task<IReadOnlyList<Row>> RowsAsync(Guid tenantId)
    {
        await using var connection = await PostgresFixture.OpenAsync(
            _database.PlatformConnectionString);

        await using var command = new NpgsqlCommand(
            """
            SELECT tenant_id, operation, outcome, entity_type, entity_id,
                   before_state::text, after_state::text
            FROM audit_log
            WHERE tenant_id = @tenant
            ORDER BY operation
            """, (NpgsqlConnection)connection);
        command.Parameters.AddWithValue("tenant", tenantId);

        var rows = new List<Row>();

        await using var reader = await command.ExecuteReaderAsync();

        while (await reader.ReadAsync())
        {
            rows.Add(new Row(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetString(6)));
        }

        return rows;
    }

    private async Task<long> CountAsync(string sql, object key)
    {
        await using var connection = await PostgresFixture.OpenAsync(_database.PlatformConnectionString);
        await using var command = new NpgsqlCommand(sql, (NpgsqlConnection)connection);
        command.Parameters.AddWithValue("key", key);

        return (long)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>DDL on the shared schema, as its owner — the only role that may alter it.</summary>
    /// <summary>The MUST operations the seed writes, by slug.</summary>
    private static readonly string[] MustOperations =
    [
        "tenancy.tenant.create",
        "tenancy.organization.create",
        "tenancy.hostmapping.write",
        "customization.content_type.initialize",
        "customization.level_taxonomy.initialize",
    ];

    /// <summary>
    /// The real classifier, with the cache implementation the composition roots pick and a
    /// <paramref name="asked"/> callback that fires the first time it reaches for the data source.
    /// </summary>
    /// <remarks>
    /// The callback is the whole point of the seam: the loader takes a <c>Lazy</c>, so the factory
    /// runs on the first read and never if there is none. A cache instance per call, so one
    /// classification's answer cannot satisfy the next one's read.
    /// </remarks>
    private static AuditConfigService Classifier(NpgsqlDataSource dataSource, Action? asked = null)
    {
        var meterFactory = new ServiceCollection().AddMetrics()
            .BuildServiceProvider().GetRequiredService<IMeterFactory>();

        return new AuditConfigService(
            new InMemoryCacheService(new SystemClock(), meterFactory),
            new Lazy<NpgsqlDataSource>(() =>
            {
                asked?.Invoke();
                return dataSource;
            }),
            NullLogger<AuditConfigService>.Instance);
    }

    private static AuditCatalogEntry Operation(string operation, OperationClass operationClass) =>
        new("tenancy", operation, OperationType.Create, operationClass, typeof(object));

    private async Task ExecuteAsOwnerAsync(string sql)
    {
        await using var owner = await PostgresFixture.OpenAsync(_database.MigrationConnectionString);
        await using var command = new NpgsqlCommand(sql, (NpgsqlConnection)owner);
        await command.ExecuteNonQueryAsync();
    }

}
