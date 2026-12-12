using LearnStack.SharedKernel.DataProtection;
using LearnStack.SharedKernel.Jobs;
using LearnStack.SharedKernel.Persistence;

namespace LearnStack.Application.Jobs;

public sealed partial class BackgroundJobExecutionAdmission
{
    /// <summary>
    /// The Identity publication check and the API's signed Audit witness supply the registered export root
    /// type and key for the group. Return only immutable attempt facts, never the receipt or a gate.
    /// </summary>
    public static SubjectExportAttempt RequireSubjectExport(IUnitOfWork unit, Type rootType, string definitionKey,
        DataRequestScopeGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        if (CurrentFrame.Value is not { Receipt: { } receipt, Completion: { } completion }
            || receipt.Stage != BackgroundJobExecutionStage.Transactional || receipt.LedgerStage != BackgroundJobLedgerStage.Normal
            || receipt.Envelope is not { Profile: "transactional", Queue: "transactional", CapacityGroup: null } job
            || job.DefinitionKey != definitionKey || job.TenantId != group.TenantId || job.OrganizationId != group.OrganizationId
            || completion.Gate.CommitStarted)
            throw Denied();

        var root = RequireRootParticipant(completion, unit);
        completion.RequireRoot(unit, rootType, root);
        return new(job.JobId, receipt.AttemptId, job.Parameters, receipt.Deadline);
    }
}

/// <summary>Identity of a live transactional export attempt, with its immutable admission parameters.</summary>
public sealed record SubjectExportAttempt(BackgroundJobId JobId, BackgroundJobAttemptId AttemptId,
    string Parameters, DateTimeOffset Deadline)
{
    public override string ToString() => nameof(SubjectExportAttempt);
}
