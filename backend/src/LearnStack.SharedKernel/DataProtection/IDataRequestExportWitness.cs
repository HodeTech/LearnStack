using LearnStack.SharedKernel.Audit;
using LearnStack.SharedKernel.Jobs;

namespace LearnStack.SharedKernel.DataProtection;

/// <summary>
/// The transactional job owner's authority for one Audit self-export page or its final cleanup (ADR-0109).
/// A subject identifies the work to check. Only the admitted root and its actual transaction supply authority.
/// </summary>
public interface IDataRequestExportWitness
{
    Task<SubjectExportProof> SignAsync(UserDataSubject subject, Guid nonce, int ordinal, DateTime? afterTimestamp,
        AuditEntryId? afterId, bool finish, CancellationToken cancellationToken);
}

/// <summary>Single-use evidence for the database projection. Never log or persist it.</summary>
public sealed record SubjectExportProof(BackgroundJobId JobId, BackgroundJobAttemptId AttemptId, long ExpiresMicroseconds, byte[] Signature)
{
    public override string ToString() => nameof(SubjectExportProof);
}
