using LearnStack.SharedKernel.Identifiers;
using LearnStack.SharedKernel.Identity;
using LearnStack.SharedKernel.Results;
using MediatR;

namespace LearnStack.Modules.Identity.Application.Contracts.Entry;

public sealed record AdmittedNativeSessionScope(UserId ActorId, TenantId TenantId, OrganizationId? OrganizationId,
    IdentityAuthorityId AuthorityId, IdentitySubjectKey SubjectKey)
{
    public override string ToString() => nameof(AdmittedNativeSessionScope);
}

/// <summary>Audits one explicit scope publication choice, never ordinary refresh or a cookie-delivery acknowledgement.</summary>
public sealed record AdmitNativeSessionScopeCommand : IRequest<Result<AdmittedNativeSessionScope>>;
