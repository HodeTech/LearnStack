using FluentAssertions;
using LearnStack.Application.Jobs;
using LearnStack.Infrastructure.Jobs;
using LearnStack.SharedKernel.Jobs;
using LearnStack.SharedKernel.Permissions;
using LearnStack.SharedKernel.Platform;
using LearnStack.SharedKernel.Time;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace LearnStack.Tests.Integration.Database;

public sealed partial class InvitationSmtpRuntimeTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Prepare_waits_for_Begin_and_only_a_rollback_leaves_the_inviter_eligible(bool organization, bool rollback)
    {
        await using var kit = await AccountClosureBeginKit.CreateAsync(fixture.Postgres);
        _database = kit.Database;
        await using var smtp = new InvitationSmtpTransportServer(InvitationSmtpTransportBehavior.Accept);
        await using var host = Host(smtp.Port);
        Guid? branch = organization ? SchemaFixture.OrgA1 : null;
        var facts = await SeedAsync(branch);
        var closure = await InviterClosureAsync(kit);
        var executor = host.Services.GetRequiredService<JobExecutor>();
        var receipt = await StartInvitationJobAsync(executor, facts.Job);
        var holds = new GatedHolds(gate: true);
        var begin = BeginInviterClosureAsync(kit, closure, rollback, holds);
        Task<JobBusinessExecutionResult> prepare;
        try
        {
            await holds.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
            prepare = executor.ExecuteBusinessAsync(receipt, receipt.Run.OpenBoundary(BackgroundJobCheckpointKind.Prepare));
            await kit.WaitUntilALockIsAwaitedAsync("learnstack_app", prepare, "Prepare waits for Begin's exclusive tenant fence");
        }
        finally
        {
            holds.Release.TrySetResult();
        }

        await begin;
        var result = await prepare;
        result.CommitAcknowledged.Should().Be(rollback);
        if (!rollback)
        {
            result.Decision.Disposition.Should().Be(BackgroundJobFailureDisposition.Terminal);
            result.Decision.ErrorCode.Should().Be("permanent_failure");
        }
        await AssertCurrentOfferAsync(facts.Job, facts.Invitation, branch, prepared: rollback);
        smtp.Connections.Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Begin_waits_for_Prepare_and_late_Finalize_records_the_admitted_submission(bool rollback)
    {
        await using var kit = await AccountClosureBeginKit.CreateAsync(fixture.Postgres);
        _database = kit.Database;
        await using var smtp = new InvitationSmtpTransportServer(InvitationSmtpTransportBehavior.Accept);
        await using var host = Host(smtp.Port);
        var facts = await SeedAsync(SchemaFixture.OrgA1);
        var closure = await InviterClosureAsync(kit);
        var executor = host.Services.GetRequiredService<JobExecutor>();
        var receipt = await StartInvitationJobAsync(executor, facts.Job);

        // Pause Prepare at the row lock. The observer holds no advisory lock, so only Prepare can block Begin.
        await using var observer = await DataExportTestKit.OpenAppAsync(kit.Database.AppConnectionString);
        await using var transaction = await observer.BeginTransactionAsync();
        await IdentityMembershipFixture.ScopeAsync(observer, transaction, SchemaFixture.TenantA, SchemaFixture.OrgA1);
        await using var row = new NpgsqlCommand("SELECT id FROM public.invitations WHERE id=@id FOR UPDATE", observer, transaction);
        row.Parameters.AddWithValue("id", facts.Invitation);
        (await row.ExecuteScalarAsync()).Should().Be(facts.Invitation);
        var prepare = executor.ExecuteBusinessAsync(receipt, receipt.Run.OpenBoundary(BackgroundJobCheckpointKind.Prepare));
        await kit.WaitUntilALockIsAwaitedAsync("learnstack_app", prepare, "Prepare holds the shared tenant fence and waits for the offer");
        var begin = BeginInviterClosureAsync(kit, closure, rollback);
        await kit.WaitUntilALockIsAwaitedAsync("learnstack_platform", begin, "Begin must wait for Prepare to commit");
        await transaction.RollbackAsync();
        (await prepare).CommitAcknowledged.Should().BeTrue();
        await begin;

        var read = await executor.ReadExternalStateAsync(receipt, CancellationToken.None);
        var arm = await executor.RecordExternalArmAsync(receipt, read.Handle!,
            receipt.Run.OpenBoundary(BackgroundJobCheckpointKind.Arm), CancellationToken.None);
        arm.CommitAcknowledged.Should().BeTrue();
        var result = await executor.ExecuteExternalAsync(read.Handle!, arm, CancellationToken.None);
        result.Observation!.State.Should().Be(BackgroundJobExternalState.Succeeded);
        (await executor.RecordExternalOutcomeAsync(receipt, read.Handle!,
            receipt.Run.OpenBoundary(BackgroundJobCheckpointKind.Outcome), result.Observation, CancellationToken.None))
            .CommitAcknowledged.Should().BeTrue();
        var finalizer = await StartInvitationJobAsync(executor, facts.Job);
        (await executor.ExecuteBusinessAsync(finalizer, finalizer.Run.OpenBoundary(BackgroundJobCheckpointKind.Finalize)))
            .CommitAcknowledged.Should().BeTrue();

        smtp.Messages.Should().Be(1);
        var recorded = await ReadLateSubmissionAsync(facts.Job, facts.Invitation);
        recorded.Receipt.Should().NotBeNull();
        recorded.Should().Be(new LateSubmission("SubmissionAccepted", recorded.Receipt, true, 1, 1, 1, 1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Prepare_retries_a_current_offer_when_eligibility_is_unknown_or_unavailable(bool denyExecution)
    {
        await using var database = await OpenDatabaseAsync();
        await using var smtp = new InvitationSmtpTransportServer(InvitationSmtpTransportBehavior.Accept);
        await using var host = Host(smtp.Port);
        var facts = await SeedAsync();
        var executor = host.Services.GetRequiredService<JobExecutor>();
        var receipt = await StartInvitationJobAsync(executor, facts.Job);
        // In this disposable database, hide the User from the definer or refuse execution itself.
        await using (var owner = (NpgsqlConnection)await PostgresFixture.OpenAsync(database.MigrationConnectionString))
        await using (var fault = new NpgsqlCommand(denyExecution
            ? "REVOKE EXECUTE ON FUNCTION public.fn_identity_invitation_prepare_allowed(uuid,uuid,uuid) FROM learnstack_app"
            : "CREATE POLICY hide_inviter ON public.users AS RESTRICTIVE FOR SELECT TO learnstack_migration USING (false)", owner))
        {
            await fault.ExecuteNonQueryAsync();
        }

        var result = await executor.ExecuteBusinessAsync(receipt, receipt.Run.OpenBoundary(BackgroundJobCheckpointKind.Prepare));

        result.CommitAcknowledged.Should().BeFalse();
        result.Decision.Disposition.Should().Be(BackgroundJobFailureDisposition.Retry);
        result.Decision.ErrorCode.Should().Be("dependency_unavailable");
        await AssertCurrentOfferAsync(facts.Job, facts.Invitation, null, prepared: false);
        smtp.Connections.Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Prepare_uses_database_expiry_even_when_the_worker_clock_disagrees(bool expired)
    {
        await using var database = await OpenDatabaseAsync();
        await using var smtp = new InvitationSmtpTransportServer(InvitationSmtpTransportBehavior.Accept);
        // The seeded offer lasts fourteen days. The worker sees the opposite side of its deadline.
        var now = DateTimeOffset.UtcNow;
        var created = now.AddDays(expired ? -15 : -13);
        var clock = new WorkerClock(now.AddDays(expired ? -2 : 2));
        await using var host = Host(smtp.Port, configure: services => services.AddSingleton<IClock>(clock));
        var facts = await SeedAsync(created: created);
        var executor = host.Services.GetRequiredService<JobExecutor>();
        var receipt = await StartInvitationJobAsync(executor, facts.Job);

        var result = await executor.ExecuteBusinessAsync(receipt, receipt.Run.OpenBoundary(BackgroundJobCheckpointKind.Prepare));

        result.CommitAcknowledged.Should().Be(!expired);
        if (expired)
            result.Decision.Disposition.Should().Be(BackgroundJobFailureDisposition.Terminal);
        await AssertCurrentOfferAsync(facts.Job, facts.Invitation, null, prepared: !expired, expired: expired);
        smtp.Connections.Should().Be(0);
    }

    private sealed record WorkerClock(DateTimeOffset UtcNow) : IClock;

    private async Task<ConfirmedStartReceipt> StartInvitationJobAsync(JobExecutor executor, BackgroundJobId job)
    {
        var start = await executor.ExecuteAsync(await RoutingClaim.ClaimAsync(_database!.OutboxConnectionString, job), BackgroundJobTestRun.Create());
        start.Outcome.Should().Be(JobStartExecutionOutcome.Started);
        return start.Receipt!;
    }

    private static async Task<Guid> InviterClosureAsync(AccountClosureBeginKit kit)
    {
        await kit.MemberAsync(SchemaFixture.TenantA, null, await kit.PersonAsync(), BuiltInRoleKey.TenantAdmin);
        return await kit.ClosureAsync(SchemaFixture.TenantA, null, IdentityMembershipFixture.AdminA);
    }

    private static async Task BeginInviterClosureAsync(AccountClosureBeginKit kit, Guid closure, bool rollback, GatedHolds? holds = null)
    {
        var owner = kit.Owner(holds: holds, scope: rollback ? new LostCommitScope(kit.Scope()) : null);
        var begin = () => owner.BeginAsync(AccountClosureBeginKit.Admission(), closure);
        if (rollback)
            (await begin.Should().ThrowAsync<OperatorRecoveryUnavailableException>()).Which.InnerException.Should().BeOfType<TimeoutException>();
        else
            (await begin()).Outcome.Should().Be(ClosureBeginOutcome.Begun);
        (await kit.UserAsync(IdentityMembershipFixture.AdminA)).Status.Should().Be(rollback ? "Active" : "Closing");
    }

    private async Task AssertCurrentOfferAsync(BackgroundJobId job, Guid invitation, Guid? organization, bool prepared, bool expired = false)
    {
        await using var app = await DataExportTestKit.OpenAppAsync(_database!.AppConnectionString);
        await using var transaction = await app.BeginTransactionAsync();
        await IdentityMembershipFixture.ScopeAsync(app, transaction, SchemaFixture.TenantA, organization);
        await using var query = new NpgsqlCommand("""
            SELECT j.plan IS NOT NULL, j.prepared_at IS NOT NULL
            FROM public.invitations i JOIN public.background_jobs j ON i.current_delivery_job_id=j.id
            WHERE i.id=@invitation AND j.id=@job AND i.status='Pending' AND (i.expires_at<=clock_timestamp())=@expired
                AND i.generation_id::text=j.parameters::jsonb->>'GenerationId'
                AND i.inviter_user_id=@inviter AND i.submission_status='Queued' AND i.submission_receipt_id IS NULL
            """, app, transaction);
        query.Parameters.AddWithValue("job", job.Value);
        query.Parameters.AddWithValue("invitation", invitation);
        query.Parameters.AddWithValue("inviter", IdentityMembershipFixture.AdminA);
        query.Parameters.AddWithValue("expired", expired);
        await using var row = await query.ExecuteReaderAsync();
        (await row.ReadAsync()).Should().BeTrue();
        row.GetBoolean(0).Should().Be(prepared);
        row.GetBoolean(1).Should().Be(prepared);
    }
}
