using System.Data;
using System.Data.Common;
using System.Text.Json;
using LearnStack.SharedKernel.Audit;
using LearnStack.SharedKernel.Identifiers;
using LearnStack.SharedKernel.Jobs;
using LearnStack.SharedKernel.Identity;
using LearnStack.SharedKernel.Persistence;
using LearnStack.SharedKernel.Tenancy;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using LearnStack.SharedKernel.Platform;

namespace LearnStack.Infrastructure.Audit;

/// <summary>
/// The only thing in the solution that inserts an <c>audit_log</c> row.
/// </summary>
/// <remarks>
/// <para>
/// <b>Parameterised SQL, never an EF entity.</b> Two reasons, and neither is
/// performance. Mapping <c>AuditEntry</c> into every module's <c>DbContext</c> would
/// need SharedKernel to reference the Audit module, which already references
/// SharedKernel; and a row written through a <c>DbContext</c> would re-enter
/// <see cref="Capture.AuditChangeTrackerInterceptor"/>, which is a capture loop no
/// exclusion list should have to be the only guard against
/// (<see href="../../../docs/decisions/0033-audit-durability-model.md">ADR-0033
/// § Implementation Notes</see>).
/// </para>
/// <para>
/// <b>It resolves no tenant.</b> Every value the row's own policy checks arrives on the
/// <see cref="AuditIntent"/> or the <see cref="AuditEntryDraft"/>, decided at pipeline
/// step 3 from the tenant context and the provisioning marker. Reading a tenant here
/// would throw on the one case the rule exists for: a provisioning command runs under an
/// <em>unresolved</em> context by construction, while its transaction has announced the
/// tenant it is creating
/// (<see href="../../../docs/decisions/0044-audit-write-path.md">ADR-0044 Amendment
/// 3 § 2</see>).
/// </para>
/// </remarks>
public sealed partial class PostgresAuditStore : IAuditStore
{
    /// <summary>The meter every audit-write counter hangs off.</summary>
    public const string MeterName = "LearnStack.Audit";

    /// <summary>
    /// Counts the duplicate-key outcome on a standalone re-write.
    /// </summary>
    /// <remarks>
    /// ADR-0033 § 4 and ADR-0044 § 5 both say the <c>23505</c> is "logged, counted, and
    /// swallowed", and the catch below said so too while counting nothing. The count is
    /// the half that matters operationally: each one is a business <c>COMMIT</c> whose
    /// outcome the process could not observe, so a rate that moves is a signal about the
    /// database connection rather than about any one request — and a log line nobody
    /// aggregates is not that signal.
    /// </remarks>
    public const string DurableDuplicateCounterName = "learnstack_audit_standalone_duplicates_total";

    /// <summary>
    /// Counts MUST-class standalone writes that failed outright.
    /// </summary>
    /// <remarks>
    /// The metric <see href="../../../docs/decisions/0033-audit-durability-model.md">ADR-0033
    /// Amendment 3</see> names, beside the <c>audit</c> health check and the
    /// <c>Critical</c> line. It answers a different question from the check: the check says
    /// whether the path is working <i>now</i>, and this says how often it has not — which
    /// is the one an alert threshold is written against. Labelled by operation and nothing
    /// else: the slug set is the catalogue's, so it is bounded and attacker-chosen by
    /// nobody (<see href="../../../docs/standards/10-observability.md">Observability
    /// Standards</see>).
    /// </remarks>
    public const string StandaloneWriteFailureCounterName =
        "learnstack_audit_standalone_write_failures_total";

    private readonly IAuditStateCapture _capture;
    private readonly Lazy<NpgsqlDataSource> _dataSource;
    private readonly ILogger<PostgresAuditStore> _logger;
    private readonly IAuditHealth _health;
    private readonly IAuditCatalog _catalog;
    private readonly ITenantContextAccessor _tenantAccessor;
    private readonly IGlobalIdentityEnrollment _globalEnrollment;
    private readonly IAuthorizationEvidenceSessionFactory? _authorizationEvidence;
    private readonly Counter<long> _durableDuplicates;
    private readonly Counter<long> _standaloneWriteFailures;

    public PostgresAuditStore(
        IAuditStateCapture capture,
        Lazy<NpgsqlDataSource> dataSource,
        ILogger<PostgresAuditStore> logger,
        IMeterFactory meterFactory,
        IAuditHealth health,
        IAuditCatalog catalog,
        ITenantContextAccessor tenantAccessor,
        IGlobalIdentityEnrollment globalEnrollment,
        IAuthorizationEvidenceSessionFactory? authorizationEvidence = null)
    {
        ArgumentNullException.ThrowIfNull(meterFactory);

        _capture = capture;
        _dataSource = dataSource;
        _logger = logger;
        _health = health ?? throw new ArgumentNullException(nameof(health));
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        // Context controls diagnostics only. Row authority still comes exclusively
        // from the caller's classified draft/intent, including unresolved provisioning.
        _tenantAccessor = tenantAccessor ?? throw new ArgumentNullException(nameof(tenantAccessor));
        _globalEnrollment = globalEnrollment ?? throw new ArgumentNullException(nameof(globalEnrollment));
        _authorizationEvidence = authorizationEvidence;

        var meter = meterFactory.Create(MeterName);
        _durableDuplicates = meter.CreateCounter<long>(DurableDuplicateCounterName);
        _standaloneWriteFailures = meter.CreateCounter<long>(StandaloneWriteFailureCounterName);
    }

    /// <summary>
    /// The one INSERT. Every write path uses it; only the connection differs.
    /// </summary>
    /// <remarks>
    /// <c>id</c> and <c>timestamp</c> are supplied rather than defaulted — the
    /// commit-in-doubt pair needs one identity across two connections and two different
    /// instants, which the column defaults cannot give it. The three <c>jsonb</c>
    /// parameters are typed explicitly; Npgsql maps a bare <c>string</c> to <c>text</c>,
    /// and PostgreSQL does not assign <c>text</c> to <c>jsonb</c>.
    /// </remarks>
    private const string InsertSql =
        """
        INSERT INTO audit_log (
            id, tenant_id, organization_id, actor_user_id, actor_email,
            module, operation, operation_type, operation_class,
            entity_type, entity_id, outcome, error_key, reason,
            before_state, after_state, changes,
            correlation_id, ip_address, user_agent, timestamp, metadata)
        VALUES (
            @id, @tenant_id, @organization_id, @actor_user_id, @actor_email,
            @module, @operation, @operation_type, @operation_class,
            @entity_type, @entity_id, @outcome, @error_key, @reason,
            @before_state, @after_state, @changes,
            @correlation_id, @ip_address, @user_agent, @timestamp, @metadata)
        """;

    /// <inheritdoc />
    public async Task WritePendingAsync(
        IUnitOfWork unitOfWork, CancellationToken cancellationToken = default)
    {
        JobApplicationSourceOwner.RefuseExternalEntry();
        ArgumentNullException.ThrowIfNull(unitOfWork);
        if (unitOfWork is IUnitOfWorkWriteGuard writeGuard) writeGuard.RequireWriteAllowed();

        if (_globalEnrollment.IsActive || unitOfWork is IGlobalIdentityUnitOfWork { IsGlobalIdentityTransaction: true }
            || _capture.Intents.Any(intent => intent.GlobalIdentity is not null
                || intent.TenantId == TenantId.PlatformSentinel))
            throw new ArgumentException("Ordinary pending audit cannot carry global identity or sentinel attribution.", nameof(unitOfWork));

        var pending = _capture.Intents
            .Where(intent => intent.OperationClass == OperationClass.Must)
            .ToList();

        if (pending.Count == 0)
        {
            return;
        }

        if (unitOfWork.Transaction is null)
        {
            // Not a silent skip. This method is called from the owning frame immediately
            // before COMMIT, so no transaction here means the caller's own invariant is
            // broken — and writing the rows anywhere else would give them a durability
            // nobody asked for.
            throw new AuditWriteFailedException(
                "WritePendingAsync ran with no ambient transaction. MUST-class rows are "
                + "written on the business transaction, immediately before COMMIT "
                + "(ADR-0033); there is nothing here for them to commit with.");
        }

        // Composed BEFORE anything is sent, through the shared composer, because the
        // reconcile writes the other rows and the two must not diverge — they did, and only
        // this path carried a snapshot. Each intent's own request's captures, and its own
        // result: the owner used to write every intent in the scope as `success`, so an
        // inner request refused and absorbed under ADR-0040's nesting was recorded as
        // having succeeded (ADR-0044 Amendment 6 § 3).
        var drafts = pending
            .Select(intent => AuditDraftComposer.InTransaction(intent, _capture.ChangesOf(intent)))
            .ToList();

        try
        {
            // ONE round trip for every pending row, which is what ADR-0044 § 3 decides and
            // what this method did not do: it sent one INSERT per intent, so provisioning
            // paid two network round trips inside the business transaction — the window
            // every lock it holds stays held for.
            await using var batch = unitOfWork.Connection.CreateBatch();
            batch.Transaction = unitOfWork.Transaction;

            foreach (var draft in drafts)
            {
                var insert = batch.CreateBatchCommand();
                insert.CommandText = InsertSql;
                Bind(insert.Parameters, draft);

                batch.BatchCommands.Add(insert);
            }

            if (unitOfWork is IUnitOfWorkWriteGuard finalWriteGuard) finalWriteGuard.RequireWriteAllowed();
            await batch.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbException failure)
        {
            // Fail-closed, and the exception is how: TransactionBehavior's catch rolls the
            // business write back and the caller is answered 503 audit_unavailable rather
            // than committing unaudited.
            throw new AuditWriteFailedException(
                "A MUST-class audit row could not be written on the business transaction.",
                ConfidentialAuditDiagnostics.IsActive ? null : failure);
        }

        _capture.MarkWrittenInTransaction();
    }

    /// <inheritdoc />
    public async Task WriteStandaloneAsync(
        AuditEntryDraft entry, CancellationToken cancellationToken = default)
    {
        JobApplicationSourceOwner.RefuseExternalEntry();
        ArgumentNullException.ThrowIfNull(entry);
        RefuseGlobalCapture();
        EnsureNotPlatformScope(entry);

        try
        {
            await WriteOwnTransactionAsync(entry, cancellationToken).ConfigureAwait(false);
        }
        catch (PostgresException duplicate)
            when (duplicate.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            // Positive evidence that the business COMMIT landed: the in-transaction row is
            // already there under this id and timestamp, so the row this call exists to
            // rescue is durable. Logged, counted, and swallowed — it is not an audit
            // failure and must not produce audit_unavailable
            // (ADR-0044 § 5).
            // Logged AND counted, which is what the two ADRs say and what the comment
            // above used to claim on its own.
            LogDurableDuplicate(_logger, entry.Operation, DiagnosticException(duplicate));
            _durableDuplicates.Add(1, new KeyValuePair<string, object?>("operation", entry.Operation));

            // And healthy: the row is durable, which is the opposite of the state the
            // check reports. Reporting a failure here would take the deployment unhealthy
            // on the one outcome that proves the write path worked.
            _health.ReportStandaloneWriteSucceeded();

            return;
        }
        catch (DbException failure)
        {
            // The three ADR-0033 Amendment 3 assigns to this packet, at the one site that
            // can leave an operation SUCCEEDED and unrecorded: Critical, counted, and the
            // health check unhealthy. What is deferred to Phase 11 is only the act of
            // ceasing to serve past a configured unhealthy window.
            ReportFailure(entry.Operation, failure);

            throw new AuditWriteFailedException(
                $"A MUST-class audit row for {entry.Operation} could not be written "
                + "standalone.",
                ConfidentialAuditDiagnostics.IsActive ? null : failure);
        }
        catch (Exception failure) when (failure is not DbException)
        {
            // The SAME three signals, for the failures that never reach the catch above.
            // `DbException` is not the only way this write dies: the application data
            // source is built lazily, so a missing credential surfaces as an
            // InvalidOperationException from the Lazy factory, and the physical-connection
            // initializer that refuses a role able to bypass row security throws one too —
            // both from inside OpenConnectionAsync, both from inside this try.
            //
            // Before this, every one of them left the `audit` health check GREEN while no
            // row could be written at all, which is the precise question that check exists
            // to answer. Rethrown UNCHANGED rather than wrapped: each caller's exception
            // contract stays exactly as it was, and only the reporting was missing.
            ReportFailure(entry.Operation, failure);

            if (ConfidentialAuditDiagnostics.IsActive && failure is not OperationCanceledException)
                throw new AuditWriteFailedException("A confidential MUST-class audit row could not be written standalone.");
            throw;
        }

        _health.ReportStandaloneWriteSucceeded();
    }

    /// <summary>
    /// Refuses a draft carrying <see cref="TenantId.PlatformSentinel"/>, before any write.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The FIFTH announcement site, and it needs the same refusal the other four carry.
    /// TenantId's own remarks enumerate the guards — SetProvisioningTenantContextAsync,
    /// TenantOwnership.EnsureRealTenant, EventTenantContext.FromEnvelope and
    /// SetTenantContextAsync — because a CHECK on <c>tenants</c> cannot stop a session variable
    /// from being announced. The two standalone writes announce one from a draft, on a
    /// <c>learnstack_app</c> connection, and <c>audit_log</c> deliberately has no foreign key
    /// to <c>tenants</c> — so nothing else in the stack refuses it. Measured before the guard:
    /// a draft carrying the sentinel wrote a platform-scope row through the runtime role. The
    /// sentinel's rows have one writer: WritePlatformScopeAsync, on the scope's own
    /// platform-role connection (ADR-0044 § 10).
    /// </para>
    /// <para>
    /// <b>Before the write, and an <see cref="ArgumentException"/>.</b> It is a caller error,
    /// not an outage: raised inside the write it was reported as one — the <c>audit</c> health
    /// check taken unhealthy and the failure counted — for a draft no connection could ever
    /// write (the fifth review of Packet 9).
    /// </para>
    /// </remarks>
    private static void EnsureNotPlatformScope(AuditEntryDraft entry)
    {
        if (!StronglyTypedId.IsAssigned(entry.TenantId) || entry.TenantId == TenantId.PlatformSentinel)
        {
            throw new ArgumentException(
                "A tenant row requires an assigned, nonnil tenant. A platform-scope row "
                + "carries TenantId.PlatformSentinel and belongs to "
                + "WritePlatformScopeAsync, which writes it on the scope's own platform-role "
                + "connection. Announcing the sentinel on a runtime connection is refused here "
                + "as it is at every other announcement site (ADR-0044 § 1, § 10).",
                nameof(entry));
        }
    }

    /// <summary>Critical, counted, and the health check unhealthy — the three, together.</summary>
    /// <remarks>
    /// One helper because they are one event, and because two catch clauses reach it. A
    /// site that logged without counting would be an alert nobody can threshold, and one
    /// that counted without marking the check would leave a readiness surface reporting a
    /// path that cannot write.
    /// </remarks>
    private void ReportFailure(string operation, Exception failure)
    {
        LogStandaloneWriteFailed(_logger, operation, DiagnosticException(failure));
        _standaloneWriteFailures.Add(1, new KeyValuePair<string, object?>("operation", operation));
        _health.ReportStandaloneWriteFailed(operation);
    }

    /// <inheritdoc />
    public async Task WriteBestEffortAsync(
        AuditEntryDraft entry, CancellationToken cancellationToken = default)
    {
        JobApplicationSourceOwner.RefuseExternalEntry();
        ArgumentNullException.ThrowIfNull(entry);
        RefuseGlobalCapture();
        EnsureNotPlatformScope(entry);

        try
        {
            await WriteOwnTransactionAsync(entry, cancellationToken).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Best effort's whole contract is that an outage leaves the operation unaffected.
        catch (Exception failure) when (failure is not OperationCanceledException)
#pragma warning restore CA1031
        {
            // The opposite posture to WriteStandaloneAsync, and the accepted loss is
            // written down in the module's coverage matrix rather than assumed here.
            //
            // Every OUTAGE and not only a DbException, for the reason WriteStandaloneAsync
            // gives: the data source is built lazily, so a missing credential arrives as an
            // InvalidOperationException from the Lazy factory, and the connection
            // initializer that refuses a row-security-bypassing role throws one too. A
            // best-effort write that let those escape turned a SHOULD row's loss into the
            // caller's exception — from inside the reconcile's finally, replacing whatever
            // the request had actually returned.
            //
            // A cancellation still leaves: it is the caller's, not a loss. So does a draft
            // carrying the platform sentinel — refused before this try, as the caller error
            // it is, so that swallowing it here cannot hide the one misuse the guard exists
            // to surface.
            LogBestEffortLost(_logger, entry.Operation, DiagnosticException(failure));
        }
    }

    private Exception? DiagnosticException(Exception failure) =>
        ConfidentialAuditDiagnostics.IsActive || AsyncExecutionDiagnostics.IsTrusted(_tenantAccessor.Current) ? null : failure;

    /// <inheritdoc />
    public async Task WritePlatformScopeAsync(
        AuditEntryDraft entry,
        DbConnection connection,
        DbTransaction transaction,
        CancellationToken cancellationToken = default)
    {
        JobApplicationSourceOwner.RefuseExternalEntry();
        ArgumentNullException.ThrowIfNull(entry);
        RefuseGlobalCapture();
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);

        if (entry.ModuleName == "identity" || entry.Operation == GlobalIdentityCreationReference.Operation)
            throw new ArgumentException("Global identity creation cannot use the platform audit seam.", nameof(entry));

        if (!StronglyTypedId.IsAssigned(entry.TenantId) || entry.TenantId != TenantId.PlatformSentinel)
            throw new ArgumentException("A platform-scope entry must use the platform sentinel.", nameof(entry));

        // The caller's connection and the caller's transaction, because the row runs as
        // learnstack_platform under the sentinel tenant and the request's transaction is
        // the wrong lifetime for a record that must outlive it. No announcement is issued
        // here: the platform role holds BYPASSRLS, and announcing the sentinel on a
        // request connection is what the four guards refuse (ADR-0044 § 10).
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = InsertSql;
            command.Transaction = transaction;

            Bind(command.Parameters, entry);

            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbException failure)
        {
            throw new AuditWriteFailedException(
                "The platform-scope audit row could not be written, so the scope must not "
                + "be entered.",
                failure);
        }
    }

    /// <inheritdoc />
    public async Task WritePlatformOperatorResultAsync(
        AuditEntryDraft entry,
        PlatformAdmission admission,
        DbConnection connection,
        DbTransaction transaction,
        CancellationToken cancellationToken = default)
    {
        JobApplicationSourceOwner.RefuseExternalEntry();
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(admission);
        RefuseGlobalCapture();
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);

        // The admission binds the row: the operation, the closed reason and the operator
        // must be the admitted ones, the actor column stays NULL because an operator is not a
        // user, and only a success is written here. A caller cannot present a different act.
        if (!StronglyTypedId.IsAssigned(entry.TenantId)
            || entry.ModuleName == "identity"
            || !PlatformOperations.IsRegistered(admission.Operation)
            || !(admission.Operation.RunsInPipeline || admission.Operation.NeedsPlatformRole)
            || !string.Equals(entry.Operation, admission.Operation.AuditSlug, StringComparison.Ordinal)
            || !string.Equals(entry.Reason, admission.Operation.ReasonSlug, StringComparison.Ordinal)
            || entry.ActorUserId is not null
            || entry.Outcome != AuditOutcome.Success
            || entry.OperationClass != OperationClass.Must
            || !string.Equals(entry.CorrelationId, admission.Operator.CorrelationId, StringComparison.Ordinal)
            || !MetadataNamesAdmittedOperator(entry, admission))
        {
            throw new ArgumentException(
                "The platform operator result row does not match its admission.", nameof(entry));
        }

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = InsertSql;
            command.Transaction = transaction;

            Bind(command.Parameters, entry);

            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbException failure)
        {
            throw new AuditWriteFailedException(
                "The platform operator result row could not be written, so the act must not "
                + "commit.",
                failure);
        }
    }

    /// <inheritdoc />
    public async Task WritePlatformOperatorIntentAsync(
        AuditEntryDraft entry,
        PlatformAdmission admission,
        DbConnection connection,
        DbTransaction transaction,
        CancellationToken cancellationToken = default)
    {
        JobApplicationSourceOwner.RefuseExternalEntry();
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(admission);
        RefuseGlobalCapture();
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);

        // The admission binds the row exactly as it binds the result row, to the attempt slug instead: only an act
        // that entered the platform scope and declares a checkpoint can present one, the effect has not happened so
        // the outcome is indeterminate, and the identity module's own rows are never written here.
        if (!StronglyTypedId.IsAssigned(entry.TenantId)
            || entry.ModuleName == "identity"
            || !PlatformOperations.IsRegistered(admission.Operation)
            || !admission.Operation.NeedsPlatformRole
            || admission.Operation.AttemptAuditSlug is not { } attemptSlug
            || !string.Equals(entry.Operation, attemptSlug, StringComparison.Ordinal)
            || !string.Equals(entry.Reason, admission.Operation.ReasonSlug, StringComparison.Ordinal)
            || entry.ActorUserId is not null
            || entry.Outcome != AuditOutcome.Indeterminate
            || entry.OperationClass != OperationClass.Must
            || !string.Equals(entry.CorrelationId, admission.Operator.CorrelationId, StringComparison.Ordinal)
            || !MetadataNamesAdmittedOperator(entry, admission))
        {
            throw new ArgumentException(
                "The platform operator intent row does not match its admission.", nameof(entry));
        }

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = InsertSql;
            command.Transaction = transaction;

            Bind(command.Parameters, entry);

            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbException failure)
        {
            throw new AuditWriteFailedException(
                "The platform operator intent row could not be written, so the effect must not start.",
                failure);
        }
    }

    /// <inheritdoc />
    public Task WriteIdentityRebindIntentAsync(
        AuditEntryDraft entry,
        PlatformAdmission admission,
        DbConnection connection,
        DbTransaction transaction,
        CancellationToken cancellationToken = default) =>
        WriteIdentityRebindAsync(entry, admission, connection, transaction, result: false, cancellationToken);

    /// <inheritdoc />
    public Task WriteIdentityRebindResultAsync(
        AuditEntryDraft entry,
        PlatformAdmission admission,
        DbConnection connection,
        DbTransaction transaction,
        CancellationToken cancellationToken = default) =>
        WriteIdentityRebindAsync(entry, admission, connection, transaction, result: true, cancellationToken);

    private async Task WriteIdentityRebindAsync(
        AuditEntryDraft entry,
        PlatformAdmission admission,
        DbConnection connection,
        DbTransaction transaction,
        bool result,
        CancellationToken cancellationToken)
    {
        JobApplicationSourceOwner.RefuseExternalEntry();
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(admission);
        RefuseGlobalCapture();
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);

        // The same facts the role's policy arm restates in SQL, checked first so a caller error is an argument
        // error rather than a database refusal: the one rebind operation, its attempt or result slug as
        // declared off-path, the platform sentinel, no actor, no organization, no network or mail attribution,
        // and the admitted operator and correlation id. The intent is indeterminate; the result is a success.
        var operation = admission.Operation;
        var slug = result ? operation.AuditSlug : operation.AttemptAuditSlug;
        if (!ReferenceEquals(operation, PlatformOperations.IdentityAuthorityRebind)
            || slug is null
            || !_catalog.TryGetOffPath(slug, out var declared)
            || declared.Operation != slug || declared.ModuleName != "identity"
            || declared.OperationClass != OperationClass.Must || declared.OperationType != OperationType.SecurityEvent
            || declared.EntityType is null
            || entry.TenantId != TenantId.PlatformSentinel
            || entry.OrganizationId is not null
            || entry.Operation != declared.Operation || entry.ModuleName != declared.ModuleName
            || entry.OperationClass != declared.OperationClass || entry.OperationType != declared.OperationType
            || !string.Equals(entry.EntityType, declared.EntityType.Name, StringComparison.Ordinal)
            || !string.Equals(entry.Reason, operation.ReasonSlug, StringComparison.Ordinal)
            || entry.ActorUserId is not null || entry.ActorEmail is not null
            || entry.IpAddress is not null || entry.UserAgent is not null
            || entry.Outcome != (result ? AuditOutcome.Success : AuditOutcome.Indeterminate)
            || !string.Equals(entry.CorrelationId, admission.Operator.CorrelationId, StringComparison.Ordinal)
            || !MetadataNamesAdmittedOperator(entry, admission))
        {
            throw new ArgumentException(
                "The identity rebind row does not match its admission and its declared operation.", nameof(entry));
        }

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = InsertSql;
            command.Transaction = transaction;

            Bind(command.Parameters, entry);

            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbException failure)
        {
            throw new AuditWriteFailedException(
                result
                    ? "The identity rebind result row could not be written, so the rebind must not commit."
                    : "The identity rebind intent row could not be written, so the rebind must not begin.",
                failure);
        }
    }

    /// <summary>
    /// Whether <c>metadata.operator</c> names exactly the admitted issuer and subject digest,
    /// and carries a ticket only on a sentinel-tenant row, and only the admitted one.
    /// </summary>
    /// <remarks>
    /// A substring search would accept a row whose digest appeared anywhere, in a field an
    /// operator can influence; the parse reads the one place the attribution lives.
    /// </remarks>
    private static bool MetadataNamesAdmittedOperator(AuditEntryDraft entry, PlatformAdmission admission)
    {
        if (entry.Metadata is null)
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(entry.Metadata);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("operator", out var op)
                || op.ValueKind != JsonValueKind.Object
                || !StringIs(op, "subjectDigest", admission.Operator.SubjectDigest)
                || !StringIs(op, "issuer", admission.Operator.Issuer))
            {
                return false;
            }

            if (!op.TryGetProperty("ticket", out _))
            {
                return true;
            }

            // The ticket appears only in sentinel-tenant rows, which no tenant can read.
            return entry.TenantId == TenantId.PlatformSentinel
                && admission.Ticket is not null
                && StringIs(op, "ticket", admission.Ticket);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool StringIs(JsonElement parent, string name, string expected) =>
        parent.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
        && string.Equals(value.GetString(), expected, StringComparison.Ordinal);

    /// <inheritdoc />
    public async Task WriteEventTerminalAsync(
        AuditEntryDraft entry,
        EventTerminalTransition transition,
        DbConnection connection,
        DbTransaction transaction,
        CancellationToken cancellationToken = default)
    {
        JobApplicationSourceOwner.RefuseExternalEntry();
        RefuseGlobalCapture();
        ArgumentNullException.ThrowIfNull(transition);
        transition.EnsureMatches(entry, connection, transaction);

        var operation = (transition.Kind, transition.SubscriptionId) switch
        {
            ("producer", null) => "platform.outbox.dead_letter",
            ("subscriber", not null) => "platform.delivery.dead_letter",
            _ => throw new ArgumentException("The terminal transition kind is not supported.", nameof(transition)),
        };
        if (!_catalog.TryGetOffPath(operation, out var declared)
            || declared.Operation != operation || declared.ModuleName != "platform"
            || declared.OperationClass != OperationClass.Must
            || declared.OperationType != OperationType.SecurityEvent || declared.EntityType is not null
            || entry.Operation != declared.Operation || entry.ModuleName != declared.ModuleName
            || entry.OperationClass != declared.OperationClass || entry.OperationType != declared.OperationType)
        {
            throw new ArgumentException("The terminal audit requires its declared MUST security event.", nameof(entry));
        }

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = InsertSql;
            command.Transaction = transaction;
            Bind(command.Parameters, entry);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbException failure)
        {
            throw new AuditWriteFailedException(
                "The terminal audit could not be written; its state transition must roll back.", failure);
        }
    }

    /// <inheritdoc />
    public async Task WriteOperatorRecoveryAsync(
        AuditEntryDraft entry,
        OperatorRecoveryTransition transition,
        DbConnection connection,
        DbTransaction transaction,
        CancellationToken cancellationToken = default)
    {
        JobApplicationSourceOwner.RefuseExternalEntry();
        RefuseGlobalCapture();
        ArgumentNullException.ThrowIfNull(transition);
        transition.EnsureMatches(entry, connection, transaction);

        var operation = transition.Kind switch
        {
            "replay" => PlatformOperations.DeliveryReplay.AuditSlug,
            "reset" => PlatformOperations.DeliveryReset.AuditSlug,
            _ => throw new ArgumentException("The recovery transition kind is not supported.", nameof(transition)),
        };
        if (!_catalog.TryGetOffPath(operation, out var declared)
            || declared.Operation != operation || declared.ModuleName != "platform"
            || declared.OperationClass != OperationClass.Must
            || declared.OperationType != OperationType.SecurityEvent || declared.EntityType is not null
            || entry.Operation != declared.Operation || entry.ModuleName != declared.ModuleName
            || entry.OperationClass != declared.OperationClass || entry.OperationType != declared.OperationType)
        {
            throw new ArgumentException("The recovery audit requires its declared MUST security event.", nameof(entry));
        }

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = InsertSql;
            command.Transaction = transaction;
            Bind(command.Parameters, entry);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbException failure)
        {
            throw new AuditWriteFailedException(
                "The recovery audit could not be written; its reset must roll back.", failure);
        }
    }

    /// <inheritdoc />
    public async Task WriteJobTerminalAsync(
        AuditEntryDraft entry,
        JobTerminalTransition transition,
        DbConnection connection,
        DbTransaction transaction,
        CancellationToken cancellationToken = default)
    {
        JobApplicationSourceOwner.RefuseExternalEntry();
        RefuseGlobalCapture();
        ArgumentNullException.ThrowIfNull(transition);
        transition.EnsureMatches(entry, connection, transaction);
        const string operation = "platform.job.dead_letter";
        if (!_catalog.TryGetOffPath(operation, out var declared)
            || declared.Operation != operation || declared.ModuleName != "platform"
            || declared.OperationClass != OperationClass.Must || declared.OperationType != OperationType.SecurityEvent
            || declared.EntityType is not null || entry.Operation != declared.Operation
            || entry.ModuleName != declared.ModuleName || entry.OperationClass != declared.OperationClass
            || entry.OperationType != declared.OperationType)
            throw new ArgumentException("Job terminal audit requires its declared MUST security event.", nameof(entry));

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = InsertSql;
            command.Transaction = transaction;
            Bind(command.Parameters, entry);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbException failure)
        {
            throw new AuditWriteFailedException("The job terminal audit failed; its state transition must roll back.", failure);
        }
    }

    /// <summary>
    /// <c>BEGIN; SET LOCAL app.tenant_id; SET LOCAL app.organization_id; INSERT; COMMIT</c>
    /// on a connection of this call's own.
    /// </summary>
    /// <remarks>
    /// <b>Both</b> session variables, from the draft. <c>audit_log</c> is org-scoped, so a
    /// row whose <c>organization_id</c> is non-null while the organization GUC is unset
    /// fails <c>WITH CHECK</c> — the unset GUC reads as the empty string, <c>NULLIF</c>
    /// makes it <c>NULL</c>, and the comparison is <c>NULL</c>, which is false. Measured,
    /// and every <c>denied</c> row for an org-scoped resource travels this path
    /// (<see href="../../../docs/decisions/0033-audit-durability-model.md">ADR-0033
    /// Amendment 2 § 5</see>).
    /// </remarks>
    private Task WriteOwnTransactionAsync(AuditEntryDraft entry, CancellationToken cancellationToken)
    {
        JobApplicationSourceOwner.RefuseExternalEntry();
        var owner = LearnStack.SharedKernel.Jobs.JobApplicationSourceOwner.Current;
        if (owner is null) return WriteOwnTransactionCoreAsync(entry, null, cancellationToken);
        var resources = owner.BeginStandaloneAudit();
        var actual = WriteOwnTransactionCoreAsync(entry, resources, cancellationToken);
        resources.HoldActualTask(actual);
        return actual;
    }

    private async Task WriteOwnTransactionCoreAsync(AuditEntryDraft entry,
        LearnStack.SharedKernel.Jobs.JobApplicationAuxiliaryResources? resources, CancellationToken cancellationToken)
    {
        NpgsqlConnection? connection = null;
        NpgsqlTransaction? transaction = null;
        NpgsqlCommand? announce = null;
        NpgsqlCommand? command = null;
        try
        {
            connection = _dataSource.Value.CreateConnection();
            resources?.HoldConnection(connection);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            resources?.HoldTransaction(transaction);
            announce = connection.CreateCommand();
            resources?.HoldCommand(announce);
            announce.Transaction = transaction;
            announce.CommandText =
                "SELECT set_config('app.tenant_id', @tenant, true), "
                + "set_config('app.organization_id', @organization, true)";
            Add(announce.Parameters, "tenant", entry.TenantId.Value.ToString());
            Add(announce.Parameters, "organization", entry.OrganizationId?.Value.ToString() ?? string.Empty);
            await announce.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            command = connection.CreateCommand();
            resources?.HoldCommand(command);
            command.Transaction = transaction;
            command.CommandText = InsertSql;
            Bind(command.Parameters, entry);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (resources is not null) await resources.CleanupAsync().ConfigureAwait(false);
            else await CleanupUnownedAsync(command, announce, transaction, connection).ConfigureAwait(false);
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
        Justification = "All outer resources receive their cleanup attempt; the final disposal failure is rethrown.")]
    private static async ValueTask CleanupUnownedAsync(NpgsqlCommand? command, NpgsqlCommand? announce, NpgsqlTransaction? transaction, NpgsqlConnection? connection)
    {
        System.Runtime.ExceptionServices.ExceptionDispatchInfo? failure = null;
        if (command is not null)
        {
            try { await command.DisposeAsync().ConfigureAwait(false); }
            catch (Exception exception) { failure = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception); }
        }
        if (announce is not null)
        {
            try { await announce.DisposeAsync().ConfigureAwait(false); }
            catch (Exception exception) { failure = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception); }
        }
        if (transaction is not null)
        {
            try { await transaction.DisposeAsync().ConfigureAwait(false); }
            catch (Exception exception) { failure = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception); }
        }
        if (connection is not null)
        {
            try { await connection.DisposeAsync().ConfigureAwait(false); }
            catch (Exception exception) { failure = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception); }
        }
        failure?.Throw();
    }

    /// <summary>Binds one row's parameters, for a command or for one command of a batch.</summary>
    /// <remarks>
    /// Onto the parameter collection rather than the command, because the in-transaction
    /// path writes through a <see cref="DbBatch"/> and the other four through a
    /// <see cref="DbCommand"/>, and one binding is what keeps the five writing one row
    /// shape.
    /// </remarks>
    private static void Bind(DbParameterCollection parameters, AuditEntryDraft entry)
    {
        Add(parameters, "id", entry.Id.Value);
        Add(parameters, "tenant_id", entry.TenantId.Value);
        Add(parameters, "organization_id", entry.OrganizationId?.Value);
        Add(parameters, "actor_user_id", entry.ActorUserId?.Value);
        Add(parameters, "actor_email", entry.ActorEmail);
        Add(parameters, "module", entry.ModuleName);
        Add(parameters, "operation", entry.Operation);
        Add(parameters, "operation_type", entry.OperationType.ToString());
        Add(parameters, "operation_class", entry.OperationClass.ToString());
        Add(parameters, "entity_type", entry.EntityType);
        Add(parameters, "entity_id", entry.EntityId);

        // Lowercase, because two Accepted ADRs write the four values that way and
        // ck_audit_log_outcome admits nothing else. The other two closed sets store the
        // C# member name unchanged, which is why only this one is transformed.
        Add(parameters, "outcome", entry.Outcome.ToString().ToLowerInvariant());

        Add(parameters, "error_key", entry.ErrorKey);
        Add(parameters, "reason", entry.Reason);
        AddJsonb(parameters, "before_state", entry.BeforeState);
        AddJsonb(parameters, "after_state", entry.AfterState);
        AddJsonb(parameters, "changes", entry.Changes);
        Add(parameters, "correlation_id", entry.CorrelationId);
        Add(parameters, "ip_address", entry.IpAddress);
        Add(parameters, "user_agent", entry.UserAgent);
        Add(parameters, "timestamp", entry.Timestamp);
        AddJsonb(parameters, "metadata", entry.Metadata);
    }

    private static void Add(DbParameterCollection parameters, string name, object? value) =>
        parameters.Add(new NpgsqlParameter(name, value ?? DBNull.Value));

    private void RefuseGlobalCapture()
    {
        if (_globalEnrollment.IsActive || _capture.Intents.Any(intent => intent.GlobalIdentity is not null))
            throw new ArgumentException("A global identity capture cannot use an ordinary or platform audit seam.");
    }

    /// <summary>
    /// Binds a <c>jsonb</c> parameter, typed explicitly.
    /// </summary>
    /// <remarks>
    /// Npgsql infers <c>text</c> from a <c>string</c>, and PostgreSQL will not assign
    /// <c>text</c> to <c>jsonb</c> — so an inferred parameter fails at execute time on
    /// every row carrying a snapshot, which is every row this store exists to write.
    /// </remarks>
    private static void AddJsonb(DbParameterCollection parameters, string name, string? json) =>
        parameters.Add(new NpgsqlParameter(name, NpgsqlDbType.Jsonb)
        {
            Value = (object?)json ?? DBNull.Value,
        });

    // LoggerMessage source-generated delegates (CA1848), matching the house style in
    // TransactionBehavior and LoggingBehavior.
    private static readonly Action<ILogger, string, Exception?> LogDurableDuplicate =
        LoggerMessage.Define<string>(
            LogLevel.Warning,
            new EventId(1, nameof(LogDurableDuplicate)),
            "The standalone audit re-write for {Operation} hit a duplicate key, which is positive evidence that the business COMMIT landed: the in-transaction row is durable.");

    private static readonly Action<ILogger, string, Exception?> LogStandaloneWriteFailed =
        LoggerMessage.Define<string>(
            LogLevel.Critical,
            new EventId(3, nameof(LogStandaloneWriteFailed)),
            "A MUST-class audit row for {Operation} could not be written standalone. The operation is not on the record, the audit health check is unhealthy, and it stays unhealthy until a later standalone write succeeds (ADR-0033 Amendment 1, Amendment 3).");

    private static readonly Action<ILogger, string, Exception?> LogBestEffortLost =
        LoggerMessage.Define<string>(
            LogLevel.Error,
            new EventId(2, nameof(LogBestEffortLost)),
            "A SHOULD/MAY-class audit row for {Operation} was lost. The accepted loss is written down in the module's coverage matrix; the operation itself is unaffected.");
}
