using System.Diagnostics;
using System.Globalization;
using LearnStack.Application.Jobs;
using LearnStack.Infrastructure.Email;
using LearnStack.Infrastructure.Jobs;
using LearnStack.Modules.Identity.Application.Contracts.DataRequests;
using LearnStack.Modules.Identity.Application.DataRequests;
using LearnStack.SharedKernel.Audit;
using LearnStack.SharedKernel.DataProtection;
using LearnStack.SharedKernel.Identifiers;
using LearnStack.SharedKernel.Persistence;
using Npgsql;
using NpgsqlTypes;

namespace LearnStack.Api.Jobs;

/// <summary>
/// One self-export sequence on the job's already announced business transaction (ADR-0109).
/// Every issuance rechecks the live root, execution gate, physical pair and announcement generation.
/// PostgreSQL independently checks the live attempt, request, cursor and expiry on every call.
/// </summary>
internal sealed class DataRequestExportWitness(IUnitOfWork unit, SubjectExportSigner signer) : IDataRequestExportWitness
{
    private Lease? _lease;
    private Guid _nonce;
    private int _nextOrdinal;
    private int _signing;

    public async Task<SubjectExportProof> SignAsync(UserDataSubject subject, Guid nonce, int ordinal,
        DateTime? afterTimestamp, AuditEntryId? afterId, bool finish, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(subject);
        cancellationToken.ThrowIfCancellationRequested();
        if (Interlocked.Exchange(ref _signing, 1) != 0) throw Refused();
        try
        {
            if (subject.Kind != DataRequestKind.Export || subject.Origin != DataRequestOrigin.Self
                || subject.RequestId.Version != 7 || nonce == Guid.Empty || ordinal < 0 || ordinal != _nextOrdinal
                || (afterTimestamp is null) != (afterId is null) || !StronglyTypedId.IsAssignedWhenPresent(afterId)
                || afterTimestamp is { } timestamp && (timestamp.Kind != DateTimeKind.Utc || timestamp.Ticks % TimeSpan.TicksPerMicrosecond != 0)
                || (ordinal == 0 ? finish || afterId is not null : nonce != _nonce || !finish && afterId is null))
                throw Refused();

            var attempt = RequireAttempt(subject.Group);
            if (_lease is null)
            {
                var parameters = (DataExportJobParameters)BackgroundJobPayloadContract.Read(attempt.Parameters,
                    typeof(DataExportJobParameters), BackgroundJobPayloadKind.Parameters);
                if (parameters.RequestId != subject.RequestId || attempt.Parameters != BackgroundJobPayloadContract.Serialize(
                        parameters, typeof(DataExportJobParameters), BackgroundJobPayloadKind.Parameters))
                    throw Refused();

                await new InvitationEmailDatabasePrivacy(unit).RequireForSubjectExportAsync(cancellationToken).ConfigureAwait(false);
                if (RequireAttempt(subject.Group) != attempt) throw Refused();
                _nonce = nonce;
            }
            else if (_lease.Attempt != attempt || _lease.RequestId != subject.RequestId)
            {
                throw Refused();
            }

            // A lease may renew while the export is running. Cache the physical identity only within the
            // exact bound root and refresh its database-clock budget only as ownership approaches expiry.
            if (_lease is null || _lease.Remaining <= TimeSpan.FromSeconds(1))
            {
                var lease = await ReadLeaseAsync(attempt, subject, cancellationToken).ConfigureAwait(false);
                if (RequireAttempt(subject.Group) != attempt
                    || _lease is { } prior && (prior.BackendPid != lease.BackendPid || prior.TransactionId != lease.TransactionId))
                    throw Refused();
                _lease = lease;
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (_lease.Remaining <= TimeSpan.Zero) throw Refused();
            var proof = signer.Sign(attempt, subject, _lease.BackendPid, _lease.TransactionId, nonce, ordinal,
                afterTimestamp, afterId, SubjectExportSigner.UnixMicroseconds(_lease.Expires.UtcDateTime), finish);
            // A shutdown, rollback or closed request in another flow also revokes an in-flight signature.
            cancellationToken.ThrowIfCancellationRequested();
            if (RequireAttempt(subject.Group) != attempt || _lease.Remaining <= TimeSpan.Zero) throw Refused();
            _nextOrdinal = finish ? -1 : checked(ordinal + 1);
            return proof;
        }
        finally
        {
            Volatile.Write(ref _signing, 0);
        }
    }

    private SubjectExportAttempt RequireAttempt(DataRequestScopeGroup group) =>
        BackgroundJobExecutionAdmission.RequireSubjectExport(unit,
            group.IsTenantWide ? typeof(RunTenantDataExportCommand) : typeof(RunOrganizationDataExportCommand),
            DataExportJobKeys.ExportFor(group).Value, group);

    private async Task<Lease> ReadLeaseAsync(SubjectExportAttempt attempt, UserDataSubject subject, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT pg_backend_pid(), pg_current_xact_id()::text, ownership_until, clock_timestamp()
            FROM public.background_jobs
            WHERE id = @job AND tenant_id = @tenant AND organization_id IS NOT DISTINCT FROM @organization
              AND current_attempt_id = @attempt AND attempt_deadline = @deadline
              AND phase = 'executing' AND ownership_kind = 'execution'
              AND session_user = 'learnstack_app' AND current_user = 'learnstack_app'
            """;
        await using var command = new NpgsqlCommand(sql, (NpgsqlConnection)unit.Connection, (NpgsqlTransaction)unit.Transaction!)
        { CommandTimeout = 5 };
        command.Parameters.AddWithValue("job", attempt.JobId.Value);
        command.Parameters.AddWithValue("tenant", subject.Group.TenantId.Value);
        command.Parameters.AddWithValue("organization", NpgsqlDbType.Uuid, (object?)subject.Group.OrganizationId?.Value ?? DBNull.Value);
        command.Parameters.AddWithValue("attempt", attempt.AttemptId.Value);
        command.Parameters.AddWithValue("deadline", attempt.Deadline);
        var started = Stopwatch.GetTimestamp();
        await using var row = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await row.ReadAsync(cancellationToken).ConfigureAwait(false)
            || !ulong.TryParse(row.GetString(1), NumberStyles.None, CultureInfo.InvariantCulture, out var xid) || xid == 0)
            throw Refused();
        var until = row.GetFieldValue<DateTimeOffset>(2);
        var expires = until < attempt.Deadline ? until : attempt.Deadline;
        return new(attempt, subject.RequestId, row.GetInt32(0), xid, expires,
            started, expires - row.GetFieldValue<DateTimeOffset>(3));
    }

    private sealed record Lease(SubjectExportAttempt Attempt, Guid RequestId, int BackendPid, ulong TransactionId,
        DateTimeOffset Expires, long Started, TimeSpan Budget)
    {
        public TimeSpan Remaining => Budget - Stopwatch.GetElapsedTime(Started);
        public override string ToString() => nameof(Lease);
    }

    private static InvalidOperationException Refused() => new("The subject export witness requires its live transactional export root.");
}
