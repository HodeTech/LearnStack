using LearnStack.Infrastructure.Jobs;
using System.Data.Common;
using FluentAssertions;
using LearnStack.Application.Audit;
using LearnStack.Application.Pipeline;
using LearnStack.Application.Persistence;
using LearnStack.Application.Messaging;
using LearnStack.Infrastructure.Audit;
using LearnStack.Modules.Tenancy.Application.Contracts.Account;
using LearnStack.Modules.Tenancy.Application.Contracts.PublicReads;
using LearnStack.Modules.Tenancy.Infrastructure;
using LearnStack.SharedKernel.Audit;
using LearnStack.SharedKernel.Errors;
using LearnStack.SharedKernel.Localization;
using LearnStack.SharedKernel.Identifiers;
using LearnStack.SharedKernel.Jobs;
using LearnStack.SharedKernel.Persistence;
using LearnStack.SharedKernel.Permissions;
using LearnStack.SharedKernel.Results;
using LearnStack.SharedKernel.Tenancy;
using MediatR;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;

namespace LearnStack.Tests.Unit.Application.Pipeline;

/// <summary>
/// <c>TransactionBehavior</c> — step 6. The commit boundary: what it calls, in
/// what order, which outcome resolves the transaction which way, and what
/// survives a terminal call that itself fails.
/// </summary>
/// <remarks>
/// <para>
/// Against a recording <c>IUnitOfWork</c> rather than a database, because the
/// question here is the protocol. Whether the protocol produces the right rows in
/// PostgreSQL is <c>UnitOfWorkTests</c>, which runs against a real one.
/// </para>
/// <para>
/// <b>The fake models nesting depth and can fail its terminal call.</b> Its first
/// version did neither, and could therefore not fail against either of the two
/// defects this class now covers: a commit-time exception replaced by the
/// rollback's own complaint, and an absorbed inner failure poisoning the outer
/// frame. A fake that cannot reach the failure is a test that cannot see it.
/// </para>
/// </remarks>
public sealed class TransactionBehaviorTests
{
    public sealed record DummyCommand : IRequest<Result<string>>;

    public sealed record IdentityCommand : IRequest<Result<string>>, IIdentityPermissionRequest
    {
        public PermissionDefinition RequiredPermission => new(PermissionScope.Tenant, "identity.membership_profile.write");
    }

    [Theory]
    [InlineData("ordinary")]
    [InlineData("identity")]
    [InlineData("fixed-provider")]
    public async Task Identity_rollback_diagnostics_drop_secondary_provider_payload_without_replacing_the_primary(string kind)
    {
        var secondary = new ObjectDisposedException("NpgsqlTransaction", new DbTestException("private-rollback-canary"));
        var unit = new RecordingUnitOfWork { RollbackFailure = secondary };
        var producer = new ProducerExecution(unit);
        var logger = Substitute.For<ILogger<TransactionExecutionCoordinator>>();
        logger.IsEnabled(Arg.Any<LogLevel>()).Returns(true);
        var coordinator = new TransactionExecutionCoordinator(unit, UnresolvedTenantContext.Instance,
            new RecordingAuditStore(), new AuditStateCapture(), producer,
            new DomainEventCollector(producer, Substitute.For<IPublisher>()), logger);
        Exception primary = kind == "fixed-provider"
            ? new ProviderException("identity-storage", "Fixed primary failure.", isClientError: false)
            : new DbTestException("Fixed primary failure.");
        Func<Task> run = kind == "identity"
            ? () => new TransactionBehavior<IdentityCommand, Result<string>>(coordinator,
                BackgroundJobDefinitionRegistry.CreateEmpty(), new ExplicitReadOnlyRequestCatalog([]))
                .Handle(new IdentityCommand(), () => throw primary, default)
            : () => new TransactionBehavior<DummyCommand, Result<string>>(coordinator,
                BackgroundJobDefinitionRegistry.CreateEmpty(), new ExplicitReadOnlyRequestCatalog([]))
                .Handle(new DummyCommand(), () => throw primary, default);
        (await Record.ExceptionAsync(run)).Should().BeSameAs(primary);
        var exception = logger.ReceivedCalls().Where(call => call.GetMethodInfo().Name == "Log")
            .Select(call => call.GetArguments()[3]).Should().ContainSingle().Which;
        exception.Should().BeSameAs(kind == "ordinary" ? secondary : null);
        unit.HasActiveTransaction.Should().BeFalse();
        unit.IsRollbackOnly.Should().BeTrue();
    }

    [PublicSurface]
    public sealed record PublicQuery : IRequest<Result<string>>;

    public sealed record FrameworkQuery : IRequest<Result<string>>;

    private static class Namesake
    {
        public sealed record GetAccountSiteQuery : IRequest<Result<string>>;
    }

    [Fact]
    public async Task The_declared_account_read_uses_read_only_before_announcement_and_freezes_its_exact_type_set()
    {
        var services = new ServiceCollection();
        services.AddTenantSiteReads();
        using var provider = services.BuildServiceProvider();
        var declarations = provider.GetServices<ExplicitReadOnlyRequest>().ToList();
        declarations.Should().ContainSingle().Which.RequestType.Should().Be<GetAccountSiteQuery>();
        var unit = new RecordingUnitOfWork();
        var producer = new ProducerExecution(unit);
        var behavior = new TransactionBehavior<GetAccountSiteQuery, Result<AccountSite>>(
            new TransactionExecutionCoordinator(unit, UnresolvedTenantContext.Instance, new RecordingAuditStore(),
                new AuditStateCapture(), producer, new DomainEventCollector(producer, Substitute.For<IPublisher>()),
                NullLogger<TransactionExecutionCoordinator>.Instance), BackgroundJobDefinitionRegistry.CreateEmpty(), new ExplicitReadOnlyRequestCatalog(declarations));
        declarations.Clear();

        var result = await behavior.Handle(new GetAccountSiteQuery(), () =>
        {
            unit.Mode.Should().Be(TransactionMode.ReadOnly);
            unit.Calls.Add("account-handler");
            return Task.FromResult(Result.Ok(new AccountSite(UserId.From(Guid.NewGuid()), TenantId.From(Guid.NewGuid()), null,
                new PublicSite("Site", ["en"], "en", null, true))));
        }, default);

        result.IsSuccess.Should().BeTrue();
        unit.Calls.Should().Equal("begin", "set-tenant", "account-handler", "commit");
        unit.ModeOnAnnouncement.Should().Be(TransactionMode.ReadOnly);
    }

    [Fact]
    public void Repeated_site_declarations_leave_one_shared_catalog_entry_across_scopes()
    {
        var services = new ServiceCollection();
        services.AddLearnStackMediatRPipeline();
        services.AddTenantSiteReads();
        services.AddTenantSiteReads();
        using var provider = services.BuildServiceProvider();
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();
        first.ServiceProvider.GetServices<ExplicitReadOnlyRequest>().Select(declaration => declaration.RequestType)
            .Distinct().Should().Equal(typeof(GetAccountSiteQuery));
        var catalog = first.ServiceProvider.GetRequiredService<ExplicitReadOnlyRequestCatalog>();
        second.ServiceProvider.GetRequiredService<ExplicitReadOnlyRequestCatalog>().Should().BeSameAs(catalog);
        catalog.RequestTypes.Should().Equal(typeof(GetAccountSiteQuery));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Site_registration_preserves_other_exact_read_only_declarations_in_either_order(bool existingFirst)
    {
        var services = new ServiceCollection();
        services.AddLearnStackMediatRPipeline();
        if (existingFirst) services.AddSingleton(new ExplicitReadOnlyRequest(typeof(DummyCommand)));
        services.AddTenantSiteReads();
        if (!existingFirst) services.AddSingleton(new ExplicitReadOnlyRequest(typeof(DummyCommand)));
        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<ExplicitReadOnlyRequestCatalog>().RequestTypes.Should()
            .BeEquivalentTo([typeof(DummyCommand), typeof(GetAccountSiteQuery)],
                "each exact declaration survives regardless of module registration order");
    }

    [Fact]
    public async Task A_namesake_request_remains_writable_despite_the_account_declaration()
    {
        var unit = new RecordingUnitOfWork();
        var producer = new ProducerExecution(unit);
        var declarations = new List<ExplicitReadOnlyRequest> { new(typeof(GetAccountSiteQuery)) };
        var behavior = new TransactionBehavior<Namesake.GetAccountSiteQuery, Result<string>>(
            new TransactionExecutionCoordinator(unit, UnresolvedTenantContext.Instance, new RecordingAuditStore(),
                new AuditStateCapture(), producer, new DomainEventCollector(producer, Substitute.For<IPublisher>()),
                NullLogger<TransactionExecutionCoordinator>.Instance), BackgroundJobDefinitionRegistry.CreateEmpty(), new ExplicitReadOnlyRequestCatalog(declarations));
        declarations.Add(new(typeof(Namesake.GetAccountSiteQuery)));

        var result = await behavior.Handle(new Namesake.GetAccountSiteQuery(), () =>
        {
            unit.Mode.Should().Be(TransactionMode.ReadWrite);
            return Task.FromResult(Result.Ok("writable"));
        }, default);

        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task Caller_framework_metadata_cannot_choose_a_physical_read_only_transaction()
    {
        var unit = new RecordingUnitOfWork();
        var producer = new ProducerExecution(unit);
        var requests = Substitute.For<IBackgroundJobRequestCatalog>();
        requests.TryGet(typeof(FrameworkQuery), out Arg.Any<BackgroundJobRequestDescriptor?>()).Returns(call =>
        {
            call[1] = new BackgroundJobRequestDescriptor(typeof(FrameworkQuery), BackgroundJobRequestClassification.FrameworkReadOnly, null);
            return true;
        });
        var behavior = new TransactionBehavior<FrameworkQuery, Result<string>>(
            new TransactionExecutionCoordinator(unit, UnresolvedTenantContext.Instance, new RecordingAuditStore(),
                new AuditStateCapture(), producer, new DomainEventCollector(producer, Substitute.For<IPublisher>()),
                NullLogger<TransactionExecutionCoordinator>.Instance), requests, new ExplicitReadOnlyRequestCatalog([]));
        var result = await behavior.Handle(new FrameworkQuery(), () =>
        {
            unit.Mode.Should().Be(TransactionMode.ReadWrite);
            unit.Calls.Add("framework-handler");
            return Task.FromResult(Result.Ok("read"));
        }, default);
        result.IsSuccess.Should().BeTrue();
        unit.Calls.Should().Equal("begin", "set-tenant", "framework-handler", "commit");
    }

    [Fact]
    public async Task Step_seven_refuses_dispatch_without_an_enrolled_invocation()
    {
        var producer = new ProducerExecution(new RecordingUnitOfWork());
        var guard = new OutboxFlushBehavior<DummyCommand, Result<string>>(producer);
        var reached = false;
        var run = () => guard.Handle(new DummyCommand(), () =>
        {
            reached = true;
            return Task.FromResult(Result.Ok("ok"));
        }, default);

        await run.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*invocation*transaction*");
        reached.Should().BeFalse();
    }

    [Theory]
    [InlineData(TransactionMode.ReadWrite)]
    [InlineData(TransactionMode.ReadOnly)]
    public async Task Step_seven_preserves_event_free_enrollment_and_refuses_ended_authority(TransactionMode mode)
    {
        var unit = new RecordingUnitOfWork();
        var producer = new ProducerExecution(unit);
        var coordinator = new TransactionExecutionCoordinator(unit, UnresolvedTenantContext.Instance,
            new RecordingAuditStore(), new AuditStateCapture(), producer,
            new DomainEventCollector(producer, Substitute.For<IPublisher>()),
            NullLogger<TransactionExecutionCoordinator>.Instance);
        var guard = new OutboxFlushBehavior<DummyCommand, Result<string>>(producer);
        var reached = false;

        (await coordinator.ExecuteAsync(null, mode, "guard-control", () => guard.Handle(new DummyCommand(), () =>
        {
            reached = true;
            return Task.FromResult(Result.Ok("ok"));
        }, default))).IsSuccess.Should().BeTrue();
        reached.Should().BeTrue("an event-free unresolved announcement is valid");

        var run = () => coordinator.ExecuteAsync(null, mode, "guard-ended", () => guard.Handle(new DummyCommand(), async () =>
        {
            await unit.CommitAsync();
            return Result.Ok("ended");
        }, default));
        await run.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*invocation*transaction*");
        unit.IsRollbackOnly.Should().BeTrue();
        producer.HasInvocation.Should().BeFalse();
    }

    [Fact]
    public async Task Public_surface_selects_read_only_before_announcement_and_dispatch()
    {
        var unitOfWork = new RecordingUnitOfWork();
        var producer = new ProducerExecution(unitOfWork);
        var behavior = new TransactionBehavior<PublicQuery, Result<string>>(
            new TransactionExecutionCoordinator(
                unitOfWork, UnresolvedTenantContext.Instance, new RecordingAuditStore(),
                new AuditStateCapture(), producer,
                new DomainEventCollector(producer, Substitute.For<IPublisher>()),
                NullLogger<TransactionExecutionCoordinator>.Instance), BackgroundJobDefinitionRegistry.CreateEmpty(), new ExplicitReadOnlyRequestCatalog([]));

        var result = await behavior.Handle(new PublicQuery(), () =>
        {
            unitOfWork.Mode.Should().Be(TransactionMode.ReadOnly);
            unitOfWork.Calls.Add("handler");
            return Task.FromResult(Result.Ok("ok"));
        }, default);

        result.IsSuccess.Should().BeTrue();
        unitOfWork.Calls.Should().Equal("begin", "set-tenant", "handler", "commit");
    }

    [Fact]
    public async Task Opens_The_Transaction_Then_Sets_The_Session_Variables_Then_Runs_The_Handler()
    {
        // The order is the assertion. SET LOCAL is transaction-local, so issuing
        // it before the BEGIN discards it; issuing it after the handler protects
        // nothing the handler did.
        var unitOfWork = new RecordingUnitOfWork();
        var behavior = Build(unitOfWork);

        var result = await behavior.Handle(
            new DummyCommand(), () => Next(unitOfWork, Result.Ok("ok")), default);

        result.IsSuccess.Should().BeTrue();
        unitOfWork.Calls.Should().Equal("begin", "set-tenant", "handler", "commit");
        unitOfWork.Mode.Should().Be(TransactionMode.ReadWrite);
    }

    [Fact]
    public async Task Rolls_Back_A_Failure_Result_Without_Marking_The_Unit()
    {
        // A business-rule violation is a fail-Result, not an exception
        // (ADR-0032 § Sub-decision 4) — and it must still not commit: the handler
        // may have written before deciding it could not finish.
        //
        // It must ALSO not call MarkRollbackOnly. ADR-0040 § Nesting: an inner
        // Result.Fail that an outer handler deliberately absorbs is not a failure
        // of the unit. Marking it here would poison the outer frame, which is the
        // one case the ADR names and forbids.
        var unitOfWork = new RecordingUnitOfWork();
        var behavior = Build(unitOfWork);

        var failure = Result.FailFor<Result<string>>(
            new Error(new LocalizedMessage("lockey_business_rule_violation")));

        var result = await behavior.Handle(
            new DummyCommand(), () => Next(unitOfWork, failure), default);

        result.IsFailure.Should().BeTrue();
        unitOfWork.Calls.Should().Equal("begin", "set-tenant", "handler", "rollback");
        unitOfWork.Calls.Should().NotContain("mark-rollback-only");
    }

    [Fact]
    public async Task Rolls_Back_And_Rethrows_An_Exception_After_Marking_The_Unit()
    {
        // An exception IS a failure of the unit, so the mark comes first: an
        // outer frame that absorbs the exception must not then commit a partial
        // one. Rethrown rather than converted — AuditLogBehavior, three behaviors
        // out at step 3, audits the failure and rethrows through
        // ExceptionDispatchInfo, and the L1 IExceptionHandler turns it into
        // Problem Details.
        var unitOfWork = new RecordingUnitOfWork();
        var behavior = Build(unitOfWork);

        var act = async () => await behavior.Handle(
            new DummyCommand(),
            () =>
            {
                unitOfWork.Calls.Add("handler");
                throw new InvalidOperationException("handler blew up");
            },
            default);

        (await act.Should().ThrowAsync<InvalidOperationException>())
            .WithMessage("handler blew up");
        unitOfWork.Calls.Should().Equal(
            "begin", "set-tenant", "handler", "mark-rollback-only", "rollback");
    }

    [Fact]
    public async Task A_Failed_Commit_Reaches_The_Caller_Unchanged()
    {
        // The defect this case exists for: the cleanup path used to run after a
        // faulted COMMIT, and the rollback's own complaint replaced the database's
        // exception with no inner exception. A constraint violation deferred to
        // commit time — or a cancellation — arrived as a bookkeeping error.
        var unitOfWork = new RecordingUnitOfWork { CommitFailure = new DbTestException("23505") };
        var behavior = Build(unitOfWork);

        var act = async () => await behavior.Handle(
            new DummyCommand(), () => Next(unitOfWork, Result.Ok("ok")), default);

        (await act.Should().ThrowAsync<DbTestException>()).WithMessage("23505");
        unitOfWork.Calls.Should().Equal("begin", "set-tenant", "handler", "commit");
        unitOfWork.Calls.Should().NotContain("rollback",
            "a faulted COMMIT leaves the outcome unknown — ADR-0033's Indeterminate — "
            + "and rolling back on top of it is both wrong and what destroyed the exception");
    }

    [Fact]
    public async Task A_Cancelled_Commit_Stays_An_OperationCanceledException()
    {
        // Three ADR-0032 behaviours key on the exception TYPE: AuditLogBehavior
        // skips its catch for OperationCanceledException, HttpStatusMap answers
        // 499, and the error-tracking provider does not capture it. Replacing it
        // with an InvalidOperationException inverted all three at once.
        var unitOfWork = new RecordingUnitOfWork
        {
            CommitFailure = new OperationCanceledException("client went away"),
        };
        var behavior = Build(unitOfWork);

        var act = async () => await behavior.Handle(
            new DummyCommand(), () => Next(unitOfWork, Result.Ok("ok")), default);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task An_Absorbed_Inner_Failure_Leaves_The_Outer_Frame_Able_To_Commit()
    {
        // ADR-0040 § Nesting's worked example, end to end: an application contract
        // reaches a second handler through ISender, that handler returns a
        // fail-Result, and the outer handler absorbs it and reports success. The
        // outer handler's own work must still commit.
        var unitOfWork = new RecordingUnitOfWork();
        var outer = Build(unitOfWork);
        var inner = Build(unitOfWork);

        var failure = Result.FailFor<Result<string>>(
            new Error(new LocalizedMessage("lockey_business_rule_violation")));

        var result = await outer.Handle(
            new DummyCommand(),
            async () =>
            {
                unitOfWork.Calls.Add("outer-handler");

                var innerResult = await inner.Handle(
                    new DummyCommand(), () => Next(unitOfWork, failure), default);

                innerResult.IsFailure.Should().BeTrue();
                return Result.Ok("absorbed");
            },
            default);

        result.IsSuccess.Should().BeTrue();
        unitOfWork.Committed.Should().BeTrue(
            "the outer handler took responsibility for the inner failure, and its own work commits");
        unitOfWork.Calls.Should().Equal(
            "begin", "set-tenant", "outer-handler",
            "begin", "handler", "rollback",
            "commit");
    }

    [Fact]
    public async Task A_Nested_Exception_Makes_The_Outer_Commit_Impossible()
    {
        // The other half of § Nesting. The inner frame's exception marks the unit,
        // so even an outer handler that catches it cannot commit a partial one.
        var unitOfWork = new RecordingUnitOfWork();
        var outer = Build(unitOfWork);
        var inner = Build(unitOfWork);

        var act = async () => await outer.Handle(
            new DummyCommand(),
            async () =>
            {
                try
                {
                    return await inner.Handle(
                        new DummyCommand(),
                        () => throw new InvalidOperationException("inner blew up"),
                        default);
                }
                catch (InvalidOperationException)
                {
                    return Result.Ok("swallowed");
                }
            },
            default);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*rollback-only*");
        unitOfWork.Committed.Should().BeFalse();
    }

    [Fact]
    public async Task Passes_The_Ambient_Tenant_Context_Through()
    {
        // Not a context of its own. Whatever the resolution stage populated is what
        // reaches the announcement — which, for a request no resolver touched, is
        // UnresolvedTenantContext, and that is correct and fail-closed. Packet 7 gave the
        // resolver something to populate; it did not change what this behavior reads.
        var unitOfWork = new RecordingUnitOfWork();
        var behavior = Build(unitOfWork);

        await behavior.Handle(new DummyCommand(), () => Next(unitOfWork, Result.Ok("ok")), default);

        unitOfWork.TenantContext.Should().BeSameAs(UnresolvedTenantContext.Instance);
    }

    [Fact]
    public async Task A_failing_rollback_does_not_replace_the_exception_it_is_cleaning_up_after()
    {
        // The measured shape: an exception breaks the connection, Npgsql disposes
        // the NpgsqlTransaction with it, and the rollback then throws
        // ObjectDisposedException. Unguarded, that is what the caller,
        // AuditLogBehavior and IErrorTrackingProvider all see — the handler's own
        // exception simply gone, not even as an inner.
        var unitOfWork = new RecordingUnitOfWork
        {
            RollbackFailure = new ObjectDisposedException("NpgsqlTransaction"),
        };

        var behavior = Build(unitOfWork);
        var original = new DbTestException("the handler's own");

        var act = async () => await behavior.Handle(
            new DummyCommand(),
            () => throw original,
            default);

        (await act.Should().ThrowAsync<DbTestException>()).Which.Should().BeSameAs(original);
        unitOfWork.Calls.Should().Contain("rollback", "the cleanup was still attempted");
        unitOfWork.Committed.Should().BeFalse();
    }

    [Fact]
    public async Task A_failing_rollback_does_not_turn_a_cancellation_into_a_failure()
    {
        // Three ADR-0032 behaviours hang off the exception TYPE: AuditLogBehavior
        // does not audit an OperationCanceledException, LearnStackExceptionHandler
        // does not capture one, and HttpStatusMap answers 499 rather than 500. A
        // rollback that replaced it inverted all three at once.
        var unitOfWork = new RecordingUnitOfWork
        {
            RollbackFailure = new ObjectDisposedException("NpgsqlTransaction"),
        };

        var act = async () => await Build(unitOfWork).Handle(
            new DummyCommand(),
            () => throw new OperationCanceledException("Query was cancelled"),
            default);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task A_faulted_commit_leaves_the_audit_state_indeterminate()
    {
        // The COMMIT was attempted and its outcome is genuinely unknown — the server may
        // have applied it and lost the acknowledgement. Indeterminate prefers a duplicate
        // to a loss, so the reconcile writes the row again with a fresh timestamp.
        var capture = new AuditStateCapture();
        var unitOfWork = new RecordingUnitOfWork
        {
            CommitFailure = new InvalidOperationException("connection reset during COMMIT"),
        };

        var act = async () => await Build(unitOfWork, capture: capture).Handle(
            new DummyCommand(), () => Next(unitOfWork, Result.Ok("ok")), default);

        await act.Should().ThrowAsync<InvalidOperationException>();

        capture.State.Should().Be(AuditIntentState.Indeterminate);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_pre_commit_frame_failure_rolls_back_without_replacing_the_original(bool rollbackFails)
    {
        var original = new InvalidOperationException("Frame completion refused before COMMIT");
        var capture = new AuditStateCapture();
        var unit = new RecordingUnitOfWork
        {
            CompletionFailure = original,
            RollbackFailure = rollbackFails ? new DbTestException("rollback transport failed") : null,
        };
        var run = () => Build(unit, capture: capture).Handle(
            new DummyCommand(), () => Next(unit, Result.Ok("ok")), default);

        (await run.Should().ThrowAsync<InvalidOperationException>()).Which.Should().BeSameAs(original);
        unit.Calls.Should().Equal("begin", "set-tenant", "handler", "mark-rollback-only", "rollback");
        unit.IsRollbackOnly.Should().BeTrue();
        unit.HasActiveTransaction.Should().BeFalse();
        unit.Committed.Should().BeFalse();
        capture.State.Should().Be(AuditIntentState.RolledBack);
    }

    [Fact]
    public async Task A_joiner_frame_writes_no_MUST_rows_and_claims_no_commit()
    {
        // ADR-0044 § 4, and until now nothing held it: removing the `scope.IsOwner` guard
        // from the WritePendingAsync call left the whole suite green. A joiner's
        // CompleteAsync commits nothing, so a joiner that wrote here would insert rows and
        // then report a durability it does not have — and the owner flushes every intent
        // in the scope afterwards anyway, so the rows would also be duplicated.
        var capture = new AuditStateCapture();
        var store = new RecordingAuditStore();
        var unitOfWork = new RecordingUnitOfWork();

        var response = await Build(unitOfWork, store: store, capture: capture).Handle(
            new DummyCommand(), async () =>
            {
                var joined = await Build(unitOfWork, store: store, capture: capture).Handle(
                    new DummyCommand(), () => Next(unitOfWork, Result.Ok("ok")), default);

                joined.IsSuccess.Should().BeTrue();
                store.PendingWrites.Should().Be(0,
                    "a joiner commits nothing, so it has nothing to write MUST rows onto");
                capture.State.Should().NotBe(AuditIntentState.Committed,
                    "only the owning frame may claim durability");
                unitOfWork.Committed.Should().BeFalse();

                return joined;
            }, default);

        response.IsSuccess.Should().BeTrue();
        store.PendingWrites.Should().Be(1, "the physical owner must write exactly once after the joiner returns");
        capture.State.Should().Be(AuditIntentState.Committed);
        unitOfWork.Committed.Should().BeTrue();
    }

    [Fact]
    public async Task A_commit_refused_because_the_unit_is_rollback_only_is_not_indeterminate()
    {
        // NOT a faulted COMMIT. CompleteAsync refuses to commit a unit an inner frame
        // marked rollback-only, and it issues a real ROLLBACK before it throws — so the
        // server-side outcome is known with certainty and nothing committed.
        //
        // Labelling it Indeterminate would put a permanent row on an append-only table
        // saying the COMMIT may have landed, and would tell the reconcile that a 23505 on
        // the re-write is positive evidence it did. Neither is true, and neither can be
        // corrected afterwards.
        var capture = new AuditStateCapture();
        var unitOfWork = new RecordingUnitOfWork();

        // What an inner frame's catch does before the outer frame reaches its commit —
        // and the whole of the setup. No CommitFailure is configured, deliberately: the
        // double refuses a rollback-only unit before it ever consults one, exactly as
        // NpgsqlUnitOfWork.CommitFrameAsync does (it issues a real ROLLBACK, then throws).
        // Setting one here as well read as though the exception came from it, which would
        // make this case look like the faulted one it exists to distinguish itself from.
        //
        // The FLAG is what separates the two cases, not the exception type — a genuine
        // COMMIT fault can be an InvalidOperationException too.
        unitOfWork.MarkRollbackOnly();

        var act = async () => await Build(unitOfWork, capture: capture).Handle(
            new DummyCommand(), () => Next(unitOfWork, Result.Ok("ok")), default);

        await act.Should().ThrowAsync<InvalidOperationException>();

        capture.State.Should().Be(AuditIntentState.RolledBack);
    }

    [Fact]
    public async Task ExecuteAsync_EvidenceSetupThrows_RollsBackAndClosesThePhysicalOwner()
    {
        var unit = new RecordingUnitOfWork();
        var producer = new ProducerExecution(unit);
        var capture = new AuditStateCapture();
        var store = new RecordingAuditStore();
        var evidence = new AuthorizationEvidenceCoordinator(store, capture, unit, new HarnessClock(DateTimeOffset.UnixEpoch),
            new HarnessGuidFactory(), () => throw new InvalidOperationException(), [],
            NullLogger<AuthorizationEvidenceCoordinator>.Instance);
        evidence.Dispose();
        var coordinator = new TransactionExecutionCoordinator(unit, UnresolvedTenantContext.Instance, store, capture,
            producer, new DomainEventCollector(producer, Substitute.For<IPublisher>()),
            NullLogger<TransactionExecutionCoordinator>.Instance, authorizationEvidence: evidence);

        var run = () => coordinator.ExecuteAsync(null, TransactionMode.ReadWrite, "test", () => Next(unit, Result.Ok("ok")));

        await run.Should().ThrowAsync<ObjectDisposedException>();
        unit.HasActiveTransaction.Should().BeFalse();
        unit.Calls.Should().Equal("begin", "mark-rollback-only", "rollback");
        capture.State.Should().Be(AuditIntentState.RolledBack);
    }

    [Fact]
    public async Task A_committed_request_marks_the_audit_state_committed()
    {
        // The only place durability is claimed. Without it the reconcile would re-write
        // every row a successful request already committed.
        var capture = new AuditStateCapture();
        var unitOfWork = new RecordingUnitOfWork();

        await Build(unitOfWork, capture: capture).Handle(
            new DummyCommand(), () => Next(unitOfWork, Result.Ok("ok")), default);

        capture.State.Should().Be(AuditIntentState.Committed);
    }

    [Fact]
    public async Task A_refused_request_marks_the_audit_state_rolled_back()
    {
        // The handler decided it could not finish, so nothing commits — and the reconcile
        // writes the attempt standalone, because a `denied` row is what makes a probe
        // visible.
        var capture = new AuditStateCapture();
        var unitOfWork = new RecordingUnitOfWork();

        await Build(unitOfWork, capture: capture).Handle(
            new DummyCommand(),
            () => Next(unitOfWork, Result.Fail<string>(
                new Error(new LocalizedMessage(LocalizedMessage.RequiredPrefix + "forbidden")))),
            default);

        capture.State.Should().Be(AuditIntentState.RolledBack);
    }

    [Fact]
    public async Task The_MUST_class_rows_are_written_before_the_commit()
    {
        // Immediately before, and on the owning frame only. The ordering is the whole of
        // ADR-0033's guarantee: the row and the state change commit together or neither
        // does, so a write AFTER the commit would be a row that could outlive a rollback.
        //
        // ONE trace for both, which is the only thing that can show an order: the store
        // writes into the unit's own call list. Two separate counters — the write happened,
        // and the commit came after the handler — were both true of a write placed after the
        // commit.
        var unitOfWork = new RecordingUnitOfWork();
        var store = new RecordingAuditStore { OnWritePending = () => unitOfWork.Calls.Add("audit") };

        await Build(unitOfWork, store).Handle(
            new DummyCommand(), () => Next(unitOfWork, Result.Ok("ok")), default);

        store.PendingWrites.Should().Be(1);
        unitOfWork.Calls.Should().ContainInOrder("handler", "audit", "commit");
        unitOfWork.Calls.IndexOf("audit").Should().Be(
            unitOfWork.Calls.IndexOf("commit") - 1, "IMMEDIATELY before, with nothing between");
    }

    private static TransactionBehavior<DummyCommand, Result<string>> Build(
        IUnitOfWork unitOfWork,
        RecordingAuditStore? store = null,
        AuditStateCapture? capture = null)
    {
        var producer = new ProducerExecution(unitOfWork);
        return new(new TransactionExecutionCoordinator(
            unitOfWork,
            UnresolvedTenantContext.Instance,
            store ?? new RecordingAuditStore(),
            capture ?? new AuditStateCapture(),
            producer,
            new DomainEventCollector(producer, Substitute.For<IPublisher>()),
            NullLogger<TransactionExecutionCoordinator>.Instance), BackgroundJobDefinitionRegistry.CreateEmpty(), new ExplicitReadOnlyRequestCatalog([]));
    }

    private static Task<Result<string>> Next(RecordingUnitOfWork unitOfWork, Result<string> result)
    {
        unitOfWork.Calls.Add("handler");
        return Task.FromResult(result);
    }

    /// <summary>Stands in for a provider exception the behavior must not touch.</summary>
    public sealed class DbTestException(string message) : Exception(message);

    /// <summary>
    /// An <see cref="IUnitOfWork"/> that records the protocol and models the parts
    /// of it the behavior depends on: frame depth, the rollback-only mark, and a
    /// terminal call that can fail.
    /// </summary>
    private sealed class RecordingUnitOfWork : IUnitOfWork
    {
        private int _depth;
        private bool _rollbackOnly;

        public List<string> Calls { get; } = [];

        public ITenantContext? TenantContext { get; private set; }

        public TransactionMode? ModeOnAnnouncement { get; private set; }

        /// <summary>Thrown by the outermost commit, to model a faulted COMMIT.</summary>
        public Exception? CommitFailure { get; init; }

        /// <summary>Thrown while the frame is still live, before attempting COMMIT.</summary>
        public Exception? CompletionFailure { get; init; }

        /// <summary>
        /// Thrown by the rollback, to model the cleanup path failing on a
        /// connection the original exception already broke.
        /// </summary>
        public Exception? RollbackFailure { get; init; }

        public bool Committed { get; private set; }

        public DbConnection Connection =>
            throw new NotSupportedException("the behavior must never reach for the connection");

        public DbTransaction? Transaction => null;

        public TenantContextAnnouncement? GetTenantContextAnnouncement(DbTransaction? transaction) => null;

        // This double records the context it was handed rather than announcing anything,
        // and its Transaction is always null — so the honest answer tracks whether the
        // announcement was made, which is what the behaviour under test drives.
        public bool IsTenantContextIssuedOn(DbTransaction? transaction) => TenantContext is not null;

        /// <summary>What a provisioning request announced, if it announced one.</summary>
        public TenantId? ProvisionedTenantId { get; private set; }

        public Task SetProvisioningTenantContextAsync(
            TenantId tenantId, CancellationToken cancellationToken = default)
        {
            Calls.Add("provision");
            ProvisionedTenantId = tenantId;
            return Task.CompletedTask;
        }

        public TransactionMode? Mode { get; private set; }

        public bool HasActiveTransaction => _depth > 0;

        public Task<IUnitOfWorkScope> BeginTransactionAsync(CancellationToken cancellationToken = default) =>
            BeginTransactionAsync(TransactionMode.ReadWrite, cancellationToken);

        public Task<IUnitOfWorkScope> BeginTransactionAsync(
            TransactionMode mode, CancellationToken cancellationToken = default)
        {
            Calls.Add("begin");
            Mode = mode;
            return Task.FromResult<IUnitOfWorkScope>(new Frame(this, ++_depth));
        }

        public Task SetTenantContextAsync(
            ITenantContext context, CancellationToken cancellationToken = default)
        {
            if (_depth > 1)
            {
                // A joiner. The real seam does the same, so a test that recorded
                // it here would assert a call the behavior does not make.
                return Task.CompletedTask;
            }

            Calls.Add("set-tenant");
            ModeOnAnnouncement = Mode;
            TenantContext = context;
            return Task.CompletedTask;
        }

        public Task CommitAsync(CancellationToken cancellationToken = default)
        {
            Calls.Add("commit");

            if (--_depth > 0)
            {
                return Task.CompletedTask;
            }

            if (_rollbackOnly)
            {
                return Task.FromException(new InvalidOperationException(
                    "The ambient transaction is marked rollback-only and has been rolled back."));
            }

            if (CommitFailure is not null)
            {
                return Task.FromException(CommitFailure);
            }

            Committed = true;
            return Task.CompletedTask;
        }

        public Task RollbackAsync(CancellationToken cancellationToken = default)
        {
            if (_depth == 0)
            {
                return Task.CompletedTask;
            }

            Calls.Add("rollback");
            --_depth;

            return RollbackFailure is null
                ? Task.CompletedTask
                : Task.FromException(RollbackFailure);
        }

        /// <summary>The read half, set by MarkRollbackOnly and never reset.</summary>
        public bool IsRollbackOnly => _rollbackOnly;

        public void MarkRollbackOnly()
        {
            Calls.Add("mark-rollback-only");
            _rollbackOnly = true;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        private sealed class Frame(RecordingUnitOfWork unitOfWork, int depth) : IUnitOfWorkScope
        {
            public bool IsOwner => depth == 1;

            public Task CompleteAsync(CancellationToken cancellationToken = default) =>
                unitOfWork.CompletionFailure is { } failure
                    ? Task.FromException(failure)
                    : unitOfWork.CommitAsync(cancellationToken);

            public Task FailAsync(CancellationToken cancellationToken = default) =>
                unitOfWork.RollbackAsync(cancellationToken);

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
