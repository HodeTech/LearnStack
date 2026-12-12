using System.Runtime.InteropServices;
using System.Security.Cryptography;
using LearnStack.Modules.Identity.Application.Contracts.DataRequests;
using LearnStack.Modules.Identity.Domain;
using LearnStack.SharedKernel.Audit;
using LearnStack.SharedKernel.DataProtection;
using LearnStack.SharedKernel.Identifiers;
using LearnStack.SharedKernel.Results;
using LearnStack.SharedKernel.Tenancy;
using LearnStack.SharedKernel.Time;

namespace LearnStack.Modules.Identity.Application.DataRequests;

/// <summary>
/// The ticketed download cores of ADR-0107 § 4: the subject mints a fifteen-minute cursor bound to the session and reads
/// the artifact's chunks through it. The one aggregate this executor writes is the <see cref="DataExportTicket"/>, through
/// <see cref="IDataExportTicketStore"/>; the artifact and its chunks are read through their own ports.
/// </summary>
/// <remarks>
/// A ticket is returned once and stored only as its digest; a chunk's plaintext is handed to the transport, which clears it
/// once written. Neither reaches a log, an exception, an audit row or an idempotency receipt: neither operation is keyed,
/// and the audit capture redacts the ticket's digests.
/// </remarks>
public sealed class DataExportDownloadService(IDataRequestReader reader, IDataExportTicketStore tickets, IDataExportArtifactStore artifacts,
    IDataExportSessionBinding sessions, ITenantContext context, IAuditSubject audit, IGuidFactory ids, IClock clock) : IDisposable
{
    private DataRequestScopeGroup Group => new(context.TenantId, context.OrganizationId);

    /// <summary>
    /// Mints a fifteen-minute download cursor bound to the session, over the subject's own readable artifact
    /// (ADR-0107 § 4). Only the subject is ever served: an administrator who filed the export never gets a ticket.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Under the artifact's row lock, so concurrent mints count each other. An artifact that is gone, unreadable or
    /// whose key the ring no longer holds is refused with <c>data_export_unavailable</c>: only a new export helps. A
    /// ticket row and its MUST audit row are permanent receipts, so minting is bounded and a bound reached is refused
    /// with <c>data_export_ticket_limit</c> for a binding, <c>data_export_unavailable</c> for an exhausted artifact.
    /// At most <see cref="DataRequestLimits.MaximumOpenTicketsPerBinding"/> open
    /// tickets per session binding (wait for one to be consumed or to expire), and at most
    /// <see cref="DataRequestLimits.MaximumTicketsPerArtifact"/> ever per artifact (final: file a new export).
    /// </para>
    /// <para>
    /// Each call records one <see cref="DataExportTelemetry.DownloadCounterName"/> measurement.
    /// </para>
    /// </remarks>
    public async Task<Result<DataExportTicketGrant>> MintTicketAsync(DataRequestCaller caller, Guid requestId,
        CancellationToken cancellationToken)
    {
        var (result, outcome) = await MintCoreAsync(caller, requestId, cancellationToken).ConfigureAwait(false);
        DataExportTelemetry.Download(DataExportDownloadOperation.Mint, outcome);
        return result;
    }

    private async Task<(Result<DataExportTicketGrant> Result, DataExportDownloadOutcome Outcome)> MintCoreAsync(DataRequestCaller caller,
        Guid requestId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (caller.Role != DataRequestRole.Subject)
        {
            return Refused(DataRequestRules.Fail<DataExportTicketGrant>("lockey_forbidden"));
        }

        var request = await DataRequestRules.FindVisibleAsync(reader, caller, requestId, cancellationToken).ConfigureAwait(false);
        var found = request is { Kind: DataRequestKind.Export }
            ? await reader.FindArtifactLockedAsync(request.Id, cancellationToken).ConfigureAwait(false)
            : null;
        var current = await caller.RecheckAsync(cancellationToken).ConfigureAwait(false);
        if (current.IsFailure)
        {
            return Refused(Result<DataExportTicketGrant>.Fail(current.Error));
        }

        if (request is null || request.Kind != DataRequestKind.Export)
        {
            return Refused(DataRequestRules.Fail<DataExportTicketGrant>("lockey_not_found"));
        }

        if (found is null || !found.Readable || found.Artifact.SubjectUserId != caller.Actor)
        {
            return Refused(Unavailable());
        }

        if (!artifacts.CanOpen(found.Artifact.KeyVersion))
        {
            return (Unavailable(), DataExportDownloadOutcome.CustodyFailed);
        }

        var binding = sessions.Capture(caller.Actor, context.TenantId, context.OrganizationId);
        if (binding is null)
        {
            return Refused(DataRequestRules.Fail<DataExportTicketGrant>("lockey_forbidden"));
        }

        var counts = await tickets.CountAsync(found.Artifact.Id, binding, cancellationToken).ConfigureAwait(false);
        // The final limit takes precedence when both apply. Waiting for a binding cannot reopen this artifact.
        if (counts.Minted >= DataRequestLimits.MaximumTicketsPerArtifact)
        {
            return (Unavailable(), DataExportDownloadOutcome.Limit);
        }

        if (counts.OpenInBinding >= DataRequestLimits.MaximumOpenTicketsPerBinding)
        {
            return (DataRequestRules.Rule<DataExportTicketGrant>("artifact", "lockey_data_export_ticket_limit"),
                DataExportDownloadOutcome.Limit);
        }

        var (ticket, digest) = DataExportTicketCodec.Mint();
        var minted = DataExportTicket.Mint(DataExportTicketId.From(DataRequestRules.NewId(ids)), found.Artifact, digest, binding, clock.UtcNow, caller.Actor);
        if (minted.IsFailure)
        {
            return Refused(Unavailable());
        }

        audit.Designate(minted.Value);
        await tickets.AddAsync(minted.Value, cancellationToken).ConfigureAwait(false);
        return (Result.Ok(new DataExportTicketGrant(ticket, minted.Value.ExpiresAt, found.Artifact.ChunkCount, found.Artifact.ByteCount)),
            DataExportDownloadOutcome.Served);
    }

    private static Result<DataExportTicketGrant> Unavailable() =>
        DataRequestRules.Rule<DataExportTicketGrant>("artifact", "lockey_data_export_unavailable");

    private static (Result<T> Result, DataExportDownloadOutcome Outcome) Refused<T>(Result<T> refusal) =>
        (refusal, DataExportDownloadOutcome.Refused);

    /// <summary>
    /// Serves one decrypted chunk through a ticket (ADR-0107 § 4). The ticket is a download cursor: while it is unconsumed,
    /// unexpired and presented in the session that minted it, it authorizes the reads of that artifact's chunks; serving
    /// the final chunk (index <c>count - 1</c>) consumes it on the same transaction, after which every read through it is
    /// refused and a resumed or repeated download mints a new ticket. Every refusal is the same <c>not_found</c>; a
    /// chunk the store cannot open is counted as <c>custody_failed</c> in
    /// <see cref="DataExportTelemetry.DownloadCounterName"/>, every other refusal as <c>refused</c>.
    /// </summary>
    public async Task<Result<DataExportChunkView>> ReadChunkAsync(DataRequestCaller caller, Guid requestId, string ticket, int index,
        CancellationToken cancellationToken)
    {
        var batch = await ReadChunkBatchAsync(caller, requestId, ticket, index, 1, cancellationToken).ConfigureAwait(false);
        return batch.IsFailure ? Result<DataExportChunkView>.Fail(batch.Error)
            : Result.Ok(new DataExportChunkView(index, batch.Value.ChunkCount, batch.Value.Bytes));
    }

    /// <summary>One ticket fence, one decision and one audit intent for the entire consecutive range (ADR-0110).</summary>
    public async Task<Result<DataExportChunkBatchView>> ReadChunkBatchAsync(DataRequestCaller caller, Guid requestId,
        string ticket, int startIndex, int count, CancellationToken cancellationToken)
    {
        var (result, outcome) = await ReadCoreAsync(caller, requestId, ticket, startIndex, count, cancellationToken).ConfigureAwait(false);
        DataExportTelemetry.Download(DataExportDownloadOperation.Chunk, outcome);
        return result;
    }

    private async Task<(Result<DataExportChunkBatchView> Result, DataExportDownloadOutcome Outcome)> ReadCoreAsync(
        DataRequestCaller caller, Guid requestId, string ticket, int index, int count, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        var digest = DataExportTicketCodec.TryDigest(ticket);
        if (digest is null || index < 0 || count is < 1 or > DataRequestLimits.MaximumBatchChunks || !DataRequestRules.ValidId(requestId))
        {
            return Refused(DataRequestRules.Fail<DataExportChunkBatchView>("lockey_validation_failed"));
        }

        if (caller.Role != DataRequestRole.Subject)
        {
            return Refused(DataRequestRules.Fail<DataExportChunkBatchView>("lockey_forbidden"));
        }

        var held = await LockTicketAsync(caller, requestId, digest, cancellationToken).ConfigureAwait(false);
        if (held.IsFailure)
        {
            return Refused(Result<DataExportChunkBatchView>.Fail(held.Error));
        }

        var (artifact, found) = held.Value;
        audit.Designate(found);
        var binding = sessions.Capture(caller.Actor, context.TenantId, context.OrganizationId);
        var now = clock.UtcNow;
        if (binding is null || !found.Matches(digest, binding) || found.CreatedBy != caller.Actor || !found.IsUsable(now)
            || !artifact.Readable || artifact.Artifact.SubjectUserId != caller.Actor || index >= artifact.Artifact.ChunkCount)
        {
            return Refused(DataRequestRules.Fail<DataExportChunkBatchView>("lockey_not_found"));
        }

        return await ServeAsync(found, artifact.Artifact, index, Math.Min(count, artifact.Artifact.ChunkCount - index),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The ticket row under its lock, with the artifact it names, once the caller's authority is rechecked: the subject's
    /// own request, its readable-or-not artifact and the ticket the digest selects. Anything absent is the one
    /// <c>not_found</c> refusal.
    /// </summary>
    private async Task<Result<(DataRequestArtifactRow Artifact, DataExportTicket Ticket)>> LockTicketAsync(DataRequestCaller caller, Guid requestId, string digest,
        CancellationToken cancellationToken)
    {
        var request = await DataRequestRules.FindVisibleAsync(reader, caller, requestId, cancellationToken).ConfigureAwait(false);
        var artifact = request is { Kind: DataRequestKind.Export }
            ? await reader.FindArtifactLockedAsync(request.Id, cancellationToken).ConfigureAwait(false)
            : null;
        var found = artifact is null ? null
            : await tickets.FindLockedAsync(artifact.Artifact.Id, digest, cancellationToken).ConfigureAwait(false);
        var current = await caller.RecheckAsync(cancellationToken).ConfigureAwait(false);
        if (current.IsFailure)
        {
            return Result<(DataRequestArtifactRow Artifact, DataExportTicket Ticket)>.Fail(current.Error);
        }

        return found is null
            ? DataRequestRules.Fail<(DataRequestArtifactRow Artifact, DataExportTicket Ticket)>("lockey_not_found")
            : Result.Ok((artifact!, found));
    }

    // The HTTP writer clears the returned buffer. Keep a scoped fallback for a failed MUST write, commit or filter
    // that prevents the writer from ever receiving it. Each HTTP invocation owns one service and one disclosure.
    private byte[]? _plaintext;

    public void Dispose()
    {
        if (_plaintext is not null) CryptographicOperations.ZeroMemory(_plaintext);
        _plaintext = null;
    }

    private async Task<(Result<DataExportChunkBatchView> Result, DataExportDownloadOutcome Outcome)> ServeAsync(
        DataExportTicket ticket, DataExportArtifact artifact, int start, int count, CancellationToken cancellationToken)
    {
        var locator = new DataExportArtifactLocator(artifact.Id.Value, Group);
        const int size = DataRequestLimits.ChunkPlaintextBytes;
        var length = checked((int)Math.Min(count * size, artifact.ByteCount - start * size));
        var bytes = new byte[length];
        var served = false;
        try
        {
            for (var offset = 0; offset < count; offset++)
            {
                var chunk = await artifacts.ReadChunkAsync(locator, start + offset, cancellationToken).ConfigureAwait(false);
                if (!CopyAndClear(chunk, start + offset, artifact.ChunkCount,
                    bytes.AsSpan(offset * size, Math.Min(size, length - offset * size))))
                    return (DataRequestRules.Fail<DataExportChunkBatchView>("lockey_not_found"), DataExportDownloadOutcome.CustodyFailed);
            }

            var now = clock.UtcNow;
            if (!ticket.IsUsable(now) || now >= artifact.ExpiresAt)
                return Refused(DataRequestRules.Fail<DataExportChunkBatchView>("lockey_not_found"));
            if (start + count == artifact.ChunkCount)
            {
                if (ticket.Consume(now).IsFailure)
                    return Refused(DataRequestRules.Fail<DataExportChunkBatchView>("lockey_not_found"));
                await tickets.UpdateAsync(ticket, cancellationToken).ConfigureAwait(false);
            }

            if (_plaintext is not null) CryptographicOperations.ZeroMemory(_plaintext);
            _plaintext = bytes;
            served = true;
            return (Result.Ok(new DataExportChunkBatchView(start, count, artifact.ChunkCount, bytes)), DataExportDownloadOutcome.Served);
        }
        finally
        {
            if (!served) CryptographicOperations.ZeroMemory(bytes);
        }
    }

    private static bool CopyAndClear(DataExportPlaintextChunk? chunk, int index, int total, Span<byte> destination)
    {
        if (chunk is null) return false;
        try
        {
            if (chunk.Index != index || chunk.Count != total || chunk.Bytes.Length != destination.Length) return false;
            chunk.Bytes.Span.CopyTo(destination);
            return true;
        }
        finally
        {
            if (MemoryMarshal.TryGetArray(chunk.Bytes, out var segment)) CryptographicOperations.ZeroMemory(segment.AsSpan());
        }
    }
}
