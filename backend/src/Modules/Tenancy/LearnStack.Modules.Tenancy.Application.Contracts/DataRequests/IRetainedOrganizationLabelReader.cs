using LearnStack.SharedKernel.Identity;

namespace LearnStack.Modules.Tenancy.Application.Contracts.DataRequests;

/// <summary>Only the organization the subject's retained witness proves. No directory or caller-provided selector.</summary>
public interface IRetainedOrganizationLabelReader
{
    Task<string?> ReadAsync(OwnDataRequestScopeWitness witness, CancellationToken cancellationToken);
}
