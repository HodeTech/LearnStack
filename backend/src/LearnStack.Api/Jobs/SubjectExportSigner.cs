using System.Buffers.Binary;
using System.Security.Cryptography;
using LearnStack.Application.Jobs;
using LearnStack.Infrastructure.DataProtection;
using LearnStack.SharedKernel.Audit;
using LearnStack.SharedKernel.DataProtection;
using LearnStack.SharedKernel.Secrets;

namespace LearnStack.Api.Jobs;

/// <summary>Process-local custody. Only the admitted job witness may sign. Audit receives no key (ADR-0109).</summary>
internal sealed class SubjectExportSigner : IDisposable
{
    private readonly byte[] _key;
    private readonly Lock _gate = new();
    private bool _disposed;

    public SubjectExportSigner(ISecretProvider secrets, DataExportCipher cipher)
    {
        _key = AuditWitnessKey.Decode(secrets.GetSecret(AuditWitnessKey.Setting));
        try
        {
            cipher.RequireDistinctWitnessKey(_key);
        }
        catch
        {
            CryptographicOperations.ZeroMemory(_key);
            throw;
        }
    }

    internal SubjectExportProof Sign(SubjectExportAttempt attempt, UserDataSubject subject, int backendPid, ulong transactionId,
        Guid nonce, int ordinal, DateTime? afterTimestamp, AuditEntryId? afterId, long expiresMicroseconds, bool finish)
    {
        // PostgreSQL int4send, int8send and uuid_send all use network order. The domain has no terminator.
        ReadOnlySpan<byte> domain = "learnstack.audit.subject-export.v1"u8;
        Span<byte> input = stackalloc byte[domain.Length + 150];
        domain.CopyTo(input);
        var fields = input[domain.Length..];
        BinaryPrimitives.WriteInt32BigEndian(fields, AuditWitnessKey.Version);
        fields[4] = subject.Group.IsTenantWide ? (byte)1 : (byte)2;
        WriteUuid(fields[5..], attempt.JobId.Value);
        WriteUuid(fields[21..], attempt.AttemptId.Value);
        WriteUuid(fields[37..], subject.RequestId);
        WriteUuid(fields[53..], subject.Group.TenantId.Value);
        WriteUuid(fields[69..], subject.Group.OrganizationId?.Value ?? Guid.Empty);
        BinaryPrimitives.WriteInt32BigEndian(fields[85..], backendPid);
        BinaryPrimitives.WriteUInt64BigEndian(fields[89..], transactionId);
        WriteUuid(fields[97..], nonce);
        BinaryPrimitives.WriteInt32BigEndian(fields[113..], ordinal);
        BinaryPrimitives.WriteInt64BigEndian(fields[117..], afterTimestamp is { } timestamp ? UnixMicroseconds(timestamp) : 0);
        WriteUuid(fields[125..], afterId?.Value ?? Guid.Empty);
        BinaryPrimitives.WriteInt64BigEndian(fields[141..], expiresMicroseconds);
        fields[149] = finish ? (byte)1 : (byte)0;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return new(attempt.JobId, attempt.AttemptId, expiresMicroseconds, HMACSHA256.HashData(_key, input));
        }
    }

    internal static long UnixMicroseconds(DateTime utc) =>
        (utc.Ticks - DateTime.UnixEpoch.Ticks) / TimeSpan.TicksPerMicrosecond;

    private static void WriteUuid(Span<byte> destination, Guid value) =>
        value.TryWriteBytes(destination, bigEndian: true, out _);

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            CryptographicOperations.ZeroMemory(_key);
        }
    }
}
