using FluentAssertions;
using LearnStack.Infrastructure.Jobs;
using LearnStack.Modules.Identity.Application.Contracts.DataRequests;
using LearnStack.SharedKernel.Jobs;
using LearnStack.SharedKernel.DataProtection;
using LearnStack.SharedKernel.Permissions;
using LearnStack.SharedKernel.Platform;
using LearnStack.Tests.Fixtures;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static LearnStack.Tests.Integration.Database.DataRequestSchemaSeed;
using static LearnStack.Tests.Integration.Database.IdentityMembershipFixture;

namespace LearnStack.Tests.Integration.Database;

public sealed partial class DataExportExecutionTests
{
    // The real platform owner runs Begin. Its recording fan-out leaves the group pending so only the
    // export worker can settle the request. The administrator files for a member with no earlier file.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Publication_waiting_for_Begin_observes_its_commit_or_rollback(bool administrator, bool rollback)
    {
        await using var kit = await AccountClosureBeginKit.CreateAsync(fixture.Postgres);
        _database = kit.Database;
        var (person, request, closure) = await FileBeforeClosureAsync(kit, administrator);
        var before = await ArtifactsAsync(SchemaFixture.TenantA, null, person);
        var purges = await ExistingPurgesAsync();
        var gate = new GateParticipant();
        await using var host = Host(services => services.AddSingleton<IUserDataParticipant>(gate));
        var job = await SubmitAsync(SchemaFixture.TenantA, null, request);
        var run = RunAsync(host.Services, job);
        var holds = new GatedHolds(gate: true);
        var owner = kit.Owner(holds: holds, scope: rollback ? new LostCommitScope(kit.Scope()) : kit.Scope());
        Task<ClosureBeginResult> begin;
        try
        {
            // The Audit participant has finished, but there is no business fence during collection.
            await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
            begin = owner.BeginAsync(AccountClosureBeginKit.Admission(), closure);
            await holds.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
            gate.Release.TrySetResult();
            await kit.WaitUntilALockIsAwaitedAsync("learnstack_app", run, "publication must wait behind Begin");
        }
        finally
        {
            gate.Release.TrySetResult();
            holds.Release.TrySetResult();
        }

        if (rollback)
        {
            // LostCommitScope disposes the real transaction without sending COMMIT.
            var aborted = () => begin;
            await aborted.Should().ThrowAsync<OperatorRecoveryUnavailableException>();
            (await kit.UserAsync(person)).Status.Should().Be("Active");
            (await run).CommitAcknowledged.Should().BeTrue();
            await AssertPublishedAsync(person, request);
        }
        else
        {
            (await begin).Outcome.Should().Be(ClosureBeginOutcome.Begun);
            (await kit.UserAsync(person)).Status.Should().Be("Closing");
            (await run).CommitAcknowledged.Should().BeTrue();
            await AssertCancelledAsync(person, request, job, before, purges);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Begin_waiting_for_publication_does_not_retroactively_cancel_the_export(bool administrator)
    {
        await using var kit = await AccountClosureBeginKit.CreateAsync(fixture.Postgres);
        _database = kit.Database;
        var (person, request, closure) = await FileBeforeClosureAsync(kit, administrator);
        var hold = new ExportHold(gateFinalRead: true);
        await using var host = Host(services => services.AddSingleton<IDataRequestHoldSource>(hold));
        var run = RunAsync(host.Services, await SubmitAsync(SchemaFixture.TenantA, null, request));
        Task<ClosureBeginResult> begin;
        try
        {
            await hold.FinalRead.Task.WaitAsync(TimeSpan.FromSeconds(30));
            begin = kit.Owner().BeginAsync(AccountClosureBeginKit.Admission(), closure);
            await kit.WaitUntilALockIsAwaitedAsync("learnstack_platform", begin, "Begin must wait for publication");
        }
        finally
        {
            hold.Release.TrySetResult();
        }

        (await run).CommitAcknowledged.Should().BeTrue();
        (await begin).Outcome.Should().Be(ClosureBeginOutcome.Begun);
        (await kit.UserAsync(person)).Status.Should().Be("Closing");
        await AssertPublishedAsync(person, request);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Begin_before_collection_skips_participants_and_a_failed_cancellation_MUST_retries(bool administrator)
    {
        await using var kit = await AccountClosureBeginKit.CreateAsync(fixture.Postgres);
        _database = kit.Database;
        var (person, request, closure) = await FileBeforeClosureAsync(kit, administrator);
        var job = await SubmitAsync(SchemaFixture.TenantA, null, request);
        var before = await ArtifactsAsync(SchemaFixture.TenantA, null, person);
        if (!administrator)
        {
            await BackgroundJobRuntimeRows.InsertAsync(kit.Database.AppConnectionString,
                "identity.data_export_purge_tenant.v1", tenant: SchemaFixture.TenantA, parameters: BackgroundJobPayloadContract.Serialize(
                    new DataExportPurgeParameters(TenantWideA.Artifact!.Value), typeof(DataExportPurgeParameters), BackgroundJobPayloadKind.Parameters));
        }
        var purges = await ExistingPurgesAsync();
        if (!administrator) purges.Should().NotBeEmpty();
        var earlier = administrator ? null : await ChunkDigestAsync(TenantWideA.Artifact!.Value);
        var participant = new GateParticipant();
        participant.Release.TrySetResult();
        await using var host = Host(services => services.AddSingleton<IUserDataParticipant>(participant));
        (await kit.Owner().BeginAsync(AccountClosureBeginKit.Admission(), closure)).Outcome.Should().Be(ClosureBeginOutcome.Begun);

        await using var owner = await AccountClosureBeginKit.OpenAsync(kit.Database.MigrationConnectionString);
        await ExecuteAsync(owner, null, """
            ALTER TABLE public.audit_log ADD CONSTRAINT reject_export_result
                CHECK (operation <> 'identity.data_request.fulfill_export' OR outcome <> 'success') NOT VALID
            """);
        var failed = await RunAsync(host.Services, job);
        failed.KnownRollback.Should().BeTrue();
        failed.Decision.ErrorCode.Should().Be("audit_unavailable");
        (await RequestAsync(SchemaFixture.TenantA, null, request)).Status.Should().Be("requested");
        (await SuccessfulFulfilmentsAsync(request)).Should().Be(0);
        (await ArtifactsAsync(SchemaFixture.TenantA, null, person)).Should().BeEquivalentTo(before);
        await ExecuteAsync(owner, null, "ALTER TABLE public.audit_log DROP CONSTRAINT reject_export_result");

        var retry = await RetryAfterKnownRollbackAsync(host.Services, kit.Database, job, failed);
        retry.CommitAcknowledged.Should().BeTrue();
        participant.Entered.Task.IsCompleted.Should().BeFalse();
        await AssertCancelledAsync(person, request, job, before, purges, afterRollback: true);
        if (earlier is not null)
            (await ChunkDigestAsync(TenantWideA.Artifact!.Value)).Should().Equal(earlier);
    }

    [Fact]
    public async Task A_pending_export_in_an_unserved_group_cancels_after_Finalize_when_service_resumes()
    {
        await using var kit = await AccountClosureBeginKit.CreateAsync(fixture.Postgres);
        _database = kit.Database;
        var person = await kit.PersonAsync();
        var tenant = SchemaFixture.TenantA;
        var organization = SchemaFixture.OrgA1;
        var membership = await kit.MemberAsync(tenant, organization, person, BuiltInRoleKey.Learner);
        var request = await FileExportAsync(tenant, organization, person, membership);
        var job = await SubmitAsync(tenant, organization, request);
        var closure = await kit.ClosureAsync(tenant, organization, person);
        await kit.TenantStatusAsync(tenant, "Suspended");
        (await kit.Owner().BeginAsync(AccountClosureBeginKit.Admission(), closure)).Outcome.Should().Be(ClosureBeginOutcome.Begun);
        var finalized = await kit.Owner().FinalizeAsync(TestPlatformAdmissions.Admission(PlatformOperations.ClosureFinalize), closure);
        finalized.Outcome.Should().Be(ClosureFinalizeOutcome.Finalized);
        finalized.UnservedGroups.Should().ContainSingle();
        (await kit.UserAsync(person)).Status.Should().Be("Closed");
        await kit.TenantStatusAsync(tenant, "Active");

        await using var host = Host();
        (await RunAsync(host.Services, job)).CommitAcknowledged.Should().BeTrue();
        (await RequestAsync(tenant, organization, request)).Status.Should().Be("cancelled");
        (await ArtifactsAsync(tenant, organization, person)).Should().BeEmpty();
        (await AuditAsync(tenant, organization, "identity.data_request.fulfill_export", request.ToString("D"))).Should().Be(1);
    }

    [Fact]
    public async Task Closing_only_the_requesting_administrator_does_not_cancel_an_active_persons_export()
    {
        await using var kit = await AccountClosureBeginKit.CreateAsync(fixture.Postgres);
        _database = kit.Database;
        var tenant = SchemaFixture.TenantA;
        await kit.MemberAsync(tenant, null, await kit.PersonAsync(), BuiltInRoleKey.TenantAdmin);
        var (person, request, _) = await FileBeforeClosureAsync(kit, administrator: true);
        var job = await SubmitAsync(tenant, null, request);
        var closure = await kit.ClosureAsync(tenant, null, AdminA);
        (await kit.Owner().BeginAsync(AccountClosureBeginKit.Admission(), closure)).Outcome.Should().Be(ClosureBeginOutcome.Begun);
        (await kit.UserAsync(AdminA)).Status.Should().Be("Closing");
        (await kit.UserAsync(person)).Status.Should().Be("Active");

        await using var host = Host();
        (await RunAsync(host.Services, job)).CommitAcknowledged.Should().BeTrue();
        await AssertPublishedAsync(person, request);
    }

    [Fact]
    public async Task Missing_User_evidence_on_a_current_export_rolls_back_without_collecting_and_retries()
    {
        await using var database = await OpenDatabaseAsync();
        var request = await FileExportAsync(SchemaFixture.TenantA, null, PersonA, LearnerMembershipA);
        var before = await ArtifactsAsync(SchemaFixture.TenantA, null, PersonA);
        var job = await SubmitAsync(SchemaFixture.TenantA, null, request);
        var participant = new GateParticipant();
        participant.Release.TrySetResult();
        await using var host = Host(services => services.AddSingleton<IUserDataParticipant>(participant));
        // Hide this User from the projection owner in the disposable database. The job still runs as the app.
        await using var owner = await AccountClosureBeginKit.OpenAsync(database.MigrationConnectionString);
        await ExecuteAsync(owner, null, $"""
            CREATE POLICY hide_export_subject ON public.users AS RESTRICTIVE FOR SELECT
                TO learnstack_migration USING (id <> '{PersonA:D}'::uuid)
            """);
        var failed = await RunAsync(host.Services, job);
        failed.KnownRollback.Should().BeTrue();
        failed.Decision.ErrorCode.Should().Be("dependency_unavailable");
        participant.Entered.Task.IsCompleted.Should().BeFalse();
        (await RequestAsync(SchemaFixture.TenantA, null, request)).Status.Should().Be("requested");
        (await SuccessfulFulfilmentsAsync(request)).Should().Be(0);
        (await ArtifactsAsync(SchemaFixture.TenantA, null, PersonA)).Should().BeEquivalentTo(before);
        await ExecuteAsync(owner, null, "DROP POLICY hide_export_subject ON public.users");

        var retry = await RetryAfterKnownRollbackAsync(host.Services, database, job, failed);
        retry.CommitAcknowledged.Should().BeTrue();
        participant.Entered.Task.IsCompletedSuccessfully.Should().BeTrue();
        await AssertPublishedAsync(PersonA, request);
    }

    private async Task<(Guid Person, Guid Request, Guid Closure)> FileBeforeClosureAsync(
        AccountClosureBeginKit kit, bool administrator)
    {
        var tenant = SchemaFixture.TenantA;
        if (!administrator)
            return (PersonA, await FileExportAsync(tenant, null, PersonA, LearnerMembershipA), await kit.ClosureAsync(tenant, null, PersonA));

        var person = await kit.PersonAsync();
        var member = await kit.MemberAsync(tenant, null, person, BuiltInRoleKey.Learner);
        var request = Guid.CreateVersion7();
        await using var app = await OpenAppAsync();
        await using var transaction = await app.BeginTransactionAsync();
        await FenceAsync(app, transaction, tenant, null, person);
        await ExecuteAsync(app, transaction, """
            INSERT INTO public.data_subject_requests(id,tenant_id,organization_id,kind,origin,subject_user_id,requester_user_id,
                status,membership_snapshot,created_at,created_by)
            VALUES(@id,@tenant,NULL,'export','administrator',@subject,@admin,'requested',@snapshot::jsonb,now(),@admin)
            """, ("id", request), ("tenant", tenant), ("subject", person), ("admin", AdminA), ("snapshot", Snapshot(member)));
        await transaction.CommitAsync();
        return (person, request, await kit.ClosureAsync(tenant, null, person));
    }

    private async Task AssertPublishedAsync(Guid person, Guid request)
    {
        var tenant = SchemaFixture.TenantA;
        (await RequestAsync(tenant, null, request)).Status.Should().Be("completed");
        var stored = (await ArtifactsAsync(tenant, null, person)).Single(row => row.Request == request);
        stored.Status.Should().Be("available");
        stored.Chunks.Should().Be(stored.ChunkCount);
        (await PurgeJobsAsync(tenant, null, stored.Id)).Should().ContainSingle();
        (await SuccessfulFulfilmentsAsync(request)).Should().Be(1);
    }

    private async Task<string[]> ExistingPurgesAsync()
    {
        await using var app = await OpenAppAsync();
        await using var transaction = await app.BeginTransactionAsync();
        await ScopeAsync(app, transaction, SchemaFixture.TenantA);
        return await ScalarAsync<string[]>(app, transaction, """
            SELECT ARRAY(SELECT id::text || ':' || parameters::text FROM public.background_jobs
                WHERE definition_key='identity.data_export_purge_tenant.v1' ORDER BY id)
            """);
    }

    private async Task AssertCancelledAsync(Guid person, Guid request, BackgroundJobId job, List<ArtifactState> before, string[] purges, bool afterRollback = false)
    {
        var tenant = SchemaFixture.TenantA;
        (await RequestAsync(tenant, null, request)).Status.Should().Be("cancelled");
        (await ArtifactsAsync(tenant, null, person)).Should().BeEquivalentTo(before);
        (await SuccessfulFulfilmentsAsync(request)).Should().Be(1);
        (await ExistingPurgesAsync()).Should().Equal(purges);
        await using var app = await OpenAppAsync();
        await using var transaction = await app.BeginTransactionAsync();
        await ScopeAsync(app, transaction, tenant);
        (await ScalarAsync<long>(app, transaction, """
            SELECT count(*) FROM public.audit_log WHERE entity_id=@request
                AND operation='identity.data_request.fulfill_export' AND operation_class='Must' AND outcome='success'
                AND actor_user_id=@system AND metadata->>'job_id'=@job
            """, ("request", request.ToString("D")), ("system", SystemActor), ("job", job.Value.ToString("D")))).Should().Be(1);
        // Reconciliation records the known rollback separately under the same job ID.
        var storage = await ScalarAsync<string[]>(app, transaction, """
            SELECT ARRAY(SELECT CASE WHEN entity_id IS NULL AND before_state IS NULL AND after_state IS NULL
                    AND changes IS NULL AND actor_user_id=@system AND operation_class='Must'
                    THEN outcome::text ELSE 'unexpected storage evidence' END
                FROM public.audit_log WHERE operation='identity.data_export.store' AND metadata->>'job_id'=@job
                ORDER BY outcome::text)
            """, ("system", SystemActor), ("job", job.Value.ToString("D")));
        if (afterRollback)
            storage.Should().Equal("failed", "success");
        else
            storage.Should().Equal("success");
        (await ScalarAsync<bool>(app, transaction, """
            SELECT row_version=1 AND updated_by=@system AND progress='{}'::jsonb AND result='{}'::jsonb
            FROM public.data_subject_requests WHERE id=@request
            """, ("system", SystemActor), ("request", request))).Should().BeTrue();
    }
}
