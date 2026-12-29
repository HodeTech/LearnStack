using LearnStack.Application.Jobs;
using LearnStack.Application.Authorization;
using LearnStack.Application.Audit;
using System.Data.Common;
using LearnStack.Application.Messaging;
using LearnStack.SharedKernel.Audit;
using LearnStack.SharedKernel.Errors;
using LearnStack.SharedKernel.Identifiers;
using LearnStack.SharedKernel.Identity;
using LearnStack.SharedKernel.Persistence;
using LearnStack.SharedKernel.Permissions;
using LearnStack.SharedKernel.Results;
using LearnStack.SharedKernel.Tenancy;
using Microsoft.Extensions.Logging;

namespace LearnStack.Application.Persistence;

/// <summary>
/// Shared transaction entry and owner completion for requests and direct work.
/// The outer audit coordinator retains classification/reconciliation ownership.
/// </summary>
public sealed partial class TransactionExecutionCoordinator(
    IUnitOfWork unitOfWork,
    ITenantContext tenantContext,
    IAuditStore auditStore,
    IAuditStateCapture capture,
    ProducerExecution producer,
    DomainEventCollector collector,
    ILogger<TransactionExecutionCoordinator> logger,
    OperationAuthorizationCoordinator? authorization = null,
    AuthorizationEvidenceCoordinator? authorizationEvidence = null)
{
    /// <summary>
    /// Announces before dispatch, retains producer ancestry through completion,
    /// and reports the actual durability boundary (ADR-0057).
    /// </summary>
    internal Task<TResponse> ExecuteRequestAsync<TRequest, TResponse>(TRequest request,
        TransactionMode mode, Func<Task<TResponse>> next, CancellationToken cancellationToken = default)
        where TRequest : notnull where TResponse : IResultBase =>
        ExecuteCoreAsync(request as IProvisionsTenant, mode, typeof(TRequest).Name, next,
            typeof(TRequest), request as AdmitBackgroundJobAttemptCommand,
            request as RecordBackgroundJobCapacityCleanupCommand, BackgroundJobExternalCheckpointOwner.For(request),
            request as SubmitBackgroundJobRecipientCommand, cancellationToken, operation: request);

    public Task<TResponse> ExecuteAsync<TResponse>(IProvisionsTenant? provisioning, TransactionMode mode,
        string operationName, Func<Task<TResponse>> next, CancellationToken cancellationToken = default)
        where TResponse : IResultBase => ExecuteCoreAsync(provisioning, mode, operationName, next, null, null, null, null, null, cancellationToken);

    private async Task<TResponse> ExecuteCoreAsync<TResponse>(
        IProvisionsTenant? provisioning,
        TransactionMode mode,
        string operationName,
        Func<Task<TResponse>> next, Type? operationType, AdmitBackgroundJobAttemptCommand? admission,
        RecordBackgroundJobCapacityCleanupCommand? capacityCleanup,
        BackgroundJobExternalCheckpointOwner? externalCheckpoint,
        SubmitBackgroundJobRecipientCommand? recipient,
        CancellationToken cancellationToken, object? operation = null)
        where TResponse : IResultBase
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentException.ThrowIfNullOrWhiteSpace(operationName);
        RefuseGlobalIdentityEntry(unitOfWork);
        BackgroundJobExecutionAdmission.RequireContext(tenantContext, provisioning);
        BackgroundJobExecutionAdmission.RequireOperation(operationType);
        var jobCompletion = BackgroundJobExecutionAdmission.RequireOwnerEntry(unitOfWork, mode, operationType, tenantContext);
        var openingOwner = !unitOfWork.HasActiveTransaction;
        IUnitOfWorkScope scope;
        try
        {
            if (openingOwner) collector.RefreshTrackedSources();
            if (authorization?.CurrentInvitationWitness is { } invitation)
            {
                if (!openingOwner || invitation.Mode != mode || invitation.Invocation.Policy.RequestType != operationType
                    || !ReferenceEquals(invitation.Invocation.Operation, operation) || unitOfWork is not IInvitationEntryUnitOfWork entry)
                    throw new InvalidOperationException("Invitation execution requires its exact fresh owner.");
                scope = await entry.BeginInvitationEntryTransactionAsync(invitation, tenantContext, cancellationToken);
            }
            else if (authorization?.CurrentConsentWitness is { } consent)
            {
                if (!openingOwner || consent.Mode != mode || consent.Invocation.Policy.RequestType != operationType
                    || !ReferenceEquals(consent.Invocation.Operation, operation) || unitOfWork is not IConsentSubjectUnitOfWork entry)
                    throw new InvalidOperationException("Consent execution requires its exact fresh owner.");
                scope = await entry.BeginConsentSubjectTransactionAsync(consent, tenantContext, cancellationToken);
            }
            else if (authorization?.CurrentDataRequestWitness is { } dataRequest)
            {
                if (!openingOwner || dataRequest.Mode != mode || dataRequest.Invocation.Policy.RequestType != operationType
                    || !ReferenceEquals(dataRequest.Invocation.Operation, operation) || unitOfWork is not IOwnDataRequestUnitOfWork entry)
                    throw new InvalidOperationException("Own data request execution requires its exact fresh owner.");
                scope = await entry.BeginOwnDataRequestTransactionAsync(dataRequest, tenantContext, cancellationToken);
            }
            else scope = await unitOfWork.BeginTransactionAsync(mode, cancellationToken);
        }
        catch
        {
            if (openingOwner)
            {
                try
                {
                    collector.Clear();
                }
                catch
                {
                    // Retain the setup failure; the DI scope still owns cleanup.
                }
            }

            throw;
        }

        return await ExecuteFrameAsync(scope, provisioning, operationName, next,
            null, null, null, operationType, admission, jobCompletion, capacityCleanup, externalCheckpoint, recipient, cancellationToken,
            operation: operation);
    }

    /// <summary>
    /// Opens only the delivery's routing transaction, before full envelope metadata or
    /// module services exist. The private token retains the actual owner frame.
    /// </summary>
    public static Task<PreparedDeliveryOwner> PrepareDeliveryOwnerAsync(
        IUnitOfWork unitOfWork, ITenantContext routingContext,
        CancellationToken cancellationToken = default)
    {
        BackgroundJobExecutionAdmission.RefusePrivilegedEntry();
        RefuseGlobalIdentityEntry(unitOfWork);
        return PreparedDeliveryOwner.CreateAsync(unitOfWork, routingContext, cancellationToken);
    }

    /// <summary>Consumes the prepared owner without joining or announcing a second frame.</summary>
    public Task<TResponse> ExecutePreparedDeliveryAsync<TResponse>(
        PreparedDeliveryOwner owner,
        DeliveryCompletionParticipant completion,
        Guid incomingEventId,
        Func<Task<TResponse>> next,
        Type? operationType = null, CancellationToken cancellationToken = default)
        where TResponse : IResultBase
    {
        BackgroundJobExecutionAdmission.RefusePrivilegedEntry();
        RefuseGlobalIdentityEntry(unitOfWork);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(completion);
        ArgumentNullException.ThrowIfNull(next);
        if (incomingEventId == Guid.Empty)
        {
            throw new ArgumentException("Delivery production requires its incoming event identity.", nameof(incomingEventId));
        }

        completion.RequireUnit(unitOfWork);
        var frame = owner.Consume(unitOfWork, tenantContext);
        return ExecuteFrameAsync(frame, null, "delivery", next, owner, completion,
            incomingEventId, operationType, null, null, null, null, null, cancellationToken);
    }

    private async Task<TResponse> ExecuteFrameAsync<TResponse>(
        IUnitOfWorkScope scope,
        IProvisionsTenant? provisioning,
        string operationName,
        Func<Task<TResponse>> next,
        PreparedDeliveryOwner? preparedOwner,
        DeliveryCompletionParticipant? completion,
        Guid? incomingEventId, Type? operationType, AdmitBackgroundJobAttemptCommand? admission,
        BackgroundJobCompletionParticipant? jobCompletion,
        RecordBackgroundJobCapacityCleanupCommand? capacityCleanup,
        BackgroundJobExternalCheckpointOwner? externalCheckpoint,
        SubmitBackgroundJobRecipientCommand? recipient,
        CancellationToken cancellationToken,
        PreparedGlobalIdentityOwner? globalOwner = null,
        GlobalIdentityCreationReference? creation = null, object? operation = null)
        where TResponse : IResultBase
    {
        AuthorizationEvidenceCoordinator.ExecutionScope? evidenceScope = null;
        AuthorizationEvidenceCoordinator.CommitBatch? evidenceBatch = null;
        var committing = false;
        var failed = false;
        var confidential = CustomFieldDiagnosticOperations.Contains(operationType);

        try
        {
            evidenceScope = authorizationEvidence?.BeginExecution();
            BackgroundJobExecutionAdmission.RequireContext(tenantContext, provisioning);
            // Provisioning changes SQL authority only; the ambient accessor stays
            // unresolved. A resolved caller cannot announce another tenant here.
            if (globalOwner is not null)
            {
                globalOwner.RequireLive(unitOfWork, capture);
                creation!.RequireLive(unitOfWork);
                collector.RefreshTrackedSources();
            }
            else if (preparedOwner is not null)
            {
                preparedOwner.RequireLive(unitOfWork, tenantContext);
                collector.RefreshTrackedSources();
            }
            else if (authorization?.CurrentInvitationWitness is { } invitation)
            {
                if (!scope.IsOwner || unitOfWork is not IInvitationEntryUnitOfWork entry || !entry.IsInvitationEntryOwner(invitation))
                    throw new InvalidOperationException("Invitation execution lost its owner.");
            }
            else if (authorization?.CurrentConsentWitness is { } consent)
            {
                if (!scope.IsOwner || unitOfWork is not IConsentSubjectUnitOfWork entry || !entry.IsConsentSubjectOwner(consent))
                    throw new InvalidOperationException("Consent execution lost its owner.");
            }
            else if (authorization?.CurrentDataRequestWitness is { } dataRequest)
            {
                if (!scope.IsOwner || unitOfWork is not IOwnDataRequestUnitOfWork entry || !entry.IsOwnDataRequestOwner(dataRequest))
                    throw new InvalidOperationException("Own data request execution lost its owner.");
            }
            else if (!tenantContext.IsResolved && provisioning is not null)
            {
                await unitOfWork.SetProvisioningTenantContextAsync(
                    provisioning.ProvisioningTenantId, cancellationToken);
            }
            else
            {
                var announcementContext = BackgroundJobExecutionAdmission.AnnouncementContext(tenantContext, operationType);
                if (authorization?.CurrentReadWitness is { } readWitness && readWitness.Policy.RequestType == operationType)
                    await unitOfWork.SetTenantContextAsync(announcementContext, readWitness, cancellationToken);
                else
                    await unitOfWork.SetTenantContextAsync(announcementContext, cancellationToken);
            }

            // Diagnostic privacy attaches to the physical transaction, without
            // conferring scope, permission, or completion credit.
            if (confidential && unitOfWork is IConfidentialCommitUnitOfWork confidentialOwner)
                confidentialOwner.CaptureConfidentialCommitDiagnostics();

            // Capture causal identity at the trusted entry. Nested invocations inherit it;
            // asynchronous work keeps SystemActor effective without impersonating a human.
            var causalActor = tenantContext.IsResolved
                ? tenantContext.CausalActorUserId
                    ?? (tenantContext.UserId == UserId.SystemActor ? null : tenantContext.UserId)
                : null;
            admission?.BindOwner(unitOfWork, scope.IsOwner);
            capacityCleanup?.BindOwner(unitOfWork, scope.IsOwner);
            externalCheckpoint?.BindOwner(unitOfWork, scope.IsOwner);
            recipient?.Completion.BindOwner(unitOfWork, scope.IsOwner);
            if (jobCompletion is not null)
                await BackgroundJobExecutionAdmission.BindOwnerAsync(jobCompletion, unitOfWork, scope.IsOwner,
                    cancellationToken).ConfigureAwait(false);
            using var invocation = producer.BeginInvocation(scope.IsOwner, causalActor,
                incomingEventId ?? BackgroundJobExecutionAdmission.IncomingEventId,
                BackgroundJobExecutionAdmission.ProducerOperationType(operationType),
                BackgroundJobExecutionAdmission.ParentJobId);
            var refusalObservation = authorizationEvidence?.CaptureRefusalObservation(evidenceScope, operationType, operation);
            var response = await next();
            if (response.IsFailure)
            {
                // A decided refusal must survive a faulted rollback or cancellation
                // during cleanup, before the outer policy observer regains control.
                authorizationEvidence?.RecordRefusalResult(refusalObservation, operationType, operation, response);
                // Joiners are not savepoints. Successful production cannot escape
                // merely because an ancestor absorbs this refusal.
                if (invocation.HasProducedWork) unitOfWork.MarkRollbackOnly();
                await scope.FailAsync(CancellationToken.None);
                admission?.RecordRolledBack();
                jobCompletion?.Gate.RecordRolledBack();
                capacityCleanup?.RecordRolledBack();
                externalCheckpoint?.RecordRolledBack();
                recipient?.Completion.RecordRolledBack();
                if (scope.IsOwner) capture.MarkRolledBack();
                return response;
            }

            if (scope.IsOwner)
            {
                // Refuse before MUST composition. Refused commit is known rollback;
                // a failed COMMIT acknowledgement has an indeterminate outcome.
                if (unitOfWork.IsRollbackOnly
                    || (unitOfWork.Mode == TransactionMode.ReadOnly && invocation.HasProducedWork))
                {
                    throw new InvalidOperationException(
                        "The transaction is rollback-only or contains produced work in read-only mode.");
                }

                await collector.DrainAsync(invocation, cancellationToken);
                if (invocation.HasProducedWork) _ = producer.RequireAnnouncement();
                if (globalOwner is not null)
                {
                    await auditStore.WriteGlobalIdentityPendingAsync(unitOfWork, creation!, cancellationToken);
                    await ((IGlobalIdentityUnitOfWork)unitOfWork).ValidateGlobalIdentityConstraintsAsync(
                        globalOwner.Descriptor, cancellationToken);
                }
                else
                {
                    await auditStore.WritePendingAsync(unitOfWork, cancellationToken);
                }
                if (authorizationEvidence is not null && globalOwner is null)
                    evidenceBatch = await authorizationEvidence.BeforeOwnerCompletionAsync(unitOfWork, cancellationToken);
            }

            if (recipient is not null)
            {
                if (!scope.IsOwner || completion is not null || preparedOwner is not null || jobCompletion is not null)
                    throw new InvalidOperationException("Recipient submission belongs only to its fresh framework owner.");
                await recipient.Completion.FenceOwnerAsync(unitOfWork, response, cancellationToken).ConfigureAwait(false);
            }

            if (completion is not null)
            {
                preparedOwner!.RequireLive(unitOfWork, tenantContext);
                await completion.FenceOwnerAsync(unitOfWork, cancellationToken);
                preparedOwner.RequireLive(unitOfWork, tenantContext);
                if (!completion.Gate.TryBeginCommit())
                {
                    throw new OperationCanceledException("Delivery commit admission is closed.", cancellationToken);
                }
            }

            if (jobCompletion is not null)
            {
                if (!scope.IsOwner || completion is not null || preparedOwner is not null)
                    throw new InvalidOperationException("Job completion belongs only to its ordinary root owner.");
                await BackgroundJobExecutionAdmission.FenceOwnerAsync(jobCompletion, unitOfWork,
                    response, cancellationToken).ConfigureAwait(false);
                if (!BackgroundJobExecutionAdmission.TryBeginOwnerCommit(jobCompletion, unitOfWork))
                    throw new OperationCanceledException("Job commit admission is closed.", cancellationToken);
            }

            // No await between the atomic admission above and the owned Complete call.
            admission?.MarkCommitting(unitOfWork);
            capacityCleanup?.MarkCommitting(unitOfWork);
            externalCheckpoint?.MarkCommitting(unitOfWork, response);
            recipient?.Completion.MarkCommitting(unitOfWork);
            committing = true;
            try
            {
                await scope.CompleteAsync(cancellationToken);
            }
            catch (Exception commitFailure)
            {
                var reportedFailure = confidential && scope.IsOwner && !unitOfWork.HasActiveTransaction
                    && commitFailure is not OperationCanceledException
                    ? new ConfidentialCommitProviderException() : commitFailure;
                if (unitOfWork.HasActiveTransaction)
                {
                    // The adapter detaches its transaction before physical COMMIT.
                    // A live frame therefore refused completion before COMMIT (for
                    // example, a leaked joiner). Use the guarded rollback path,
                    // preserving the frame error even if cleanup also fails.
                    committing = false;
                }
                else if (scope.IsOwner)
                {
                    if (unitOfWork.IsRollbackOnly) capture.MarkRolledBack();
                    else capture.MarkIndeterminate(reportedFailure);
                }
                authorizationEvidence?.RecordOwnerOutcome(evidenceBatch, committed: false);

                // An admitted protected sensitive read, scoped or tenant-wide,
                // discloses nothing until evidence commits. Keep the actual completion state/cause, but
                // report unavailable evidence rather than a generic database 500.
                // Ordinary mutations and cancellation retain their primary failure.
                if (scope.IsOwner && commitFailure is DbException && globalOwner is null
                    && authorization?.CurrentDecision is { Outcome: ProtectedOperationOutcome.Allowed, IsActive: true } decision
                    && decision.Invocation.EntryKind == OperationEntryKind.Application
                    && (decision.Invocation.Policy.Kind == OperationPolicyKind.Protected
                        || (decision.Invocation.Policy.Kind == OperationPolicyKind.OwnMembershipRead
                            && operation is LearnStack.SharedKernel.Idempotency.IIdempotencyReceiptRead))
                    && decision.Invocation.Policy.RequestType == operationType
                    && ReferenceEquals(decision.Invocation.Operation, operation)
                    && !invocation.HasProducedWork && capture.Changes.Count == 0
                    && capture.Intents.Count != 0 && capture.Intents.All(intent =>
                        intent.OperationClass == OperationClass.Must && intent.OperationType == OperationType.ReadSensitive))
                    throw new AuditWriteFailedException("The sensitive read's MUST evidence could not be committed.", reportedFailure);

                if (!ReferenceEquals(reportedFailure, commitFailure)) throw reportedFailure;
                throw;
            }

            if (scope.IsOwner)
            {
                // COMMIT was acknowledged. Participant bookkeeping cannot undo
                // that fact or turn durable MUST rows into failed rewrites.
                capture.MarkCommitted();
                authorizationEvidence?.RecordOwnerOutcome(evidenceBatch, committed: true);
                jobCompletion?.Gate.RecordCommitted();
                admission?.RecordCommitted(unitOfWork);
                capacityCleanup?.RecordCommitted(unitOfWork);
                externalCheckpoint?.RecordCommitted(unitOfWork);
                recipient?.Completion.RecordCommitted(unitOfWork);
                completion?.Gate.RecordCommitted();
            }
            return response;
        }
        catch (Exception dispatchFailure) when (!committing)
        {
            failed = true;
            unitOfWork.MarkRollbackOnly();
            // Cleanup must neither be abandoned by cancellation nor replace the
            // original dispatch/audit failure with a bookkeeping exception.
            try
            {
                await scope.FailAsync(CancellationToken.None);
                admission?.RecordRolledBack();
                jobCompletion?.Gate.RecordRolledBack();
                capacityCleanup?.RecordRolledBack();
                externalCheckpoint?.RecordRolledBack();
                recipient?.Completion.RecordRolledBack();
            }
            catch (Exception rollbackFailure)
            {
                LogRollbackFailure(logger, operationName,
                    confidential || globalOwner is not null || typeof(IIdentityPermissionRequest).IsAssignableFrom(operationType)
                        || dispatchFailure is ProviderException { ProviderName: "identity-storage" }
                        || AsyncExecutionDiagnostics.IsTrusted(tenantContext) ? null : rollbackFailure);
            }

            if (scope.IsOwner && capture.State != AuditIntentState.Indeterminate)
            {
                capture.MarkRolledBack();
            }

            throw;
        }
        catch
        {
            failed = true;
            throw;
        }
        finally
        {
            try
            {
                if (evidenceBatch is not null && capture.State != AuditIntentState.Committed)
                    authorizationEvidence?.RecordOwnerOutcome(evidenceBatch, committed: false);
                globalOwner?.RecordOutcome(capture.State);
            }
            finally
            {
                // Release the physical owner before reconciling evidence, even
                // when evidence setup or boundary bookkeeping itself failed.
                await using var cleanup = evidenceScope;
                await CleanupFrameAsync(scope, failed);
            }
        }
    }

    internal static void RefuseGlobalIdentityEntry(IUnitOfWork unit)
    {
        if (unit is IGlobalIdentityUnitOfWork { IsGlobalIdentityTransaction: true })
            throw new InvalidOperationException("A global identity owner cannot enter an ordinary execution.");
    }

    private async ValueTask CleanupFrameAsync(IUnitOfWorkScope scope, bool failed)
    {
        // Announcement/setup failures also reach here. Child completion never
        // drains or clears sources belonging to the still-open physical owner.
        try
        {
            if (scope.IsOwner) collector.Clear();
        }
        catch when (failed)
        {
            // A source's cleanup cannot replace the primary failure.
        }
        catch
        {
            failed = true;
            throw;
        }
        finally
        {
            try
            {
                await scope.DisposeAsync();
            }
            catch when (failed)
            {
                // Preserve the original dispatch/COMMIT/cleanup exception.
                // Commit acknowledgment predates cleanup and remains definitive.
            }
        }
    }

    /// <summary>
    /// A single-use delivery owner, minted only by the closed preparation entry. An
    /// unconsumed token rolls back, including failures before audit classification.
    /// </summary>
#pragma warning disable CA1034 // Nesting keeps prepared owner construction private without friend assemblies.
    public sealed class PreparedDeliveryOwner : IAsyncDisposable
#pragma warning restore CA1034
    {
        private readonly IUnitOfWork _unit;
        private readonly IUnitOfWorkScope _frame;
        private readonly DbTransaction _transaction;
        private readonly TenantContextAnnouncement _announcement;
        private bool _consumed;
        private bool _disposed;

        private PreparedDeliveryOwner(IUnitOfWork unit, IUnitOfWorkScope frame,
            DbTransaction transaction, TenantContextAnnouncement announcement)
        {
            _unit = unit;
            _frame = frame;
            _transaction = transaction;
            _announcement = announcement;
        }

        internal static async Task<PreparedDeliveryOwner> CreateAsync(
            IUnitOfWork unit, ITenantContext routingContext, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(unit);
            ArgumentNullException.ThrowIfNull(routingContext);
            cancellationToken.ThrowIfCancellationRequested();
            if (unit.HasActiveTransaction || unit.IsRollbackOnly || !routingContext.IsResolved
                || !routingContext.TenantId.IsInitialized()
                || routingContext.TenantId.Value == Guid.Empty
                || routingContext.TenantId == TenantId.PlatformSentinel
                || (routingContext.OrganizationId is { } organization
                    && (!organization.IsInitialized() || organization.Value == Guid.Empty)))
            {
                throw new InvalidOperationException("Delivery preparation requires a fresh unit and valid routing scope.");
            }

            var frame = await unit.BeginTransactionAsync(TransactionMode.ReadWrite, cancellationToken);
            try
            {
                if (!frame.IsOwner)
                {
                    throw new InvalidOperationException("Delivery preparation must own its transaction.");
                }

                await unit.SetTenantContextAsync(routingContext, cancellationToken);
                var transaction = unit.Transaction
                    ?? throw new InvalidOperationException("Delivery preparation lost its transaction.");
                var announcement = unit.GetTenantContextAnnouncement(transaction)
                    ?? throw new InvalidOperationException("Delivery preparation requires an announced transaction.");
                var owner = new PreparedDeliveryOwner(unit, frame, transaction, announcement);
                owner.RequireLive(unit, routingContext);
                return owner;
            }
            catch
            {
                unit.MarkRollbackOnly();
                try
                {
                    await frame.FailAsync(CancellationToken.None);
                }
                catch
                {
                    // Preserve preparation failure, including cancellation.
                }

                try
                {
                    await frame.DisposeAsync();
                }
                catch
                {
                    // The fresh DI scope still owns connection cleanup.
                }
                throw;
            }
        }

        internal void RequireLive(IUnitOfWork unit, ITenantContext context)
        {
            if (_disposed || !ReferenceEquals(_unit, unit) || !_frame.IsOwner
                || !unit.HasActiveTransaction || unit.IsRollbackOnly
                || unit.Mode != TransactionMode.ReadWrite
                || !ReferenceEquals(unit.Transaction, _transaction)
                || _announcement.Generation <= 0
                || unit.GetTenantContextAnnouncement(_transaction) != _announcement
                || !context.IsResolved || context.TenantId != _announcement.TenantId
                || context.OrganizationId != _announcement.OrganizationId)
            {
                throw new InvalidOperationException("The prepared delivery owner no longer matches its live transaction and context.");
            }
        }

        internal IUnitOfWorkScope Consume(IUnitOfWork unit, ITenantContext context)
        {
            RequireLive(unit, context);
            if (_consumed)
            {
                throw new InvalidOperationException("A prepared delivery owner can be consumed only once.");
            }

            _consumed = true;
            return _frame;
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed) return;
            _disposed = true;
            // Consumption transfers cleanup to the common owner body. Before that,
            // the original frame handle protects against later generations/units.
            if (!_consumed) await _frame.DisposeAsync();
        }
    }

    private static readonly Action<ILogger, string, Exception?> LogRollbackFailure =
        LoggerMessage.Define<string>(
            LogLevel.Error,
            new EventId(1, nameof(LogRollbackFailure)),
            "Rolling back the ambient transaction for {RequestName} failed. The original exception is rethrown; this one is recorded here only.");
}
