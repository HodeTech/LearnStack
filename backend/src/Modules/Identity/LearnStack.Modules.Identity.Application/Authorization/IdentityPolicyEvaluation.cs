using System.Collections.Frozen;
using System.Collections.Immutable;
using LearnStack.Modules.Identity.Application.Contracts.Authorization;
using LearnStack.Modules.Identity.Application.Contracts.DataRequests;
using LearnStack.SharedKernel.Permissions;
using LearnStack.Modules.Tenancy.Application.Contracts.FieldConsents;

namespace LearnStack.Modules.Identity.Application.Authorization;

/// <summary>Pure scoped-pair assessment; only live, separately confined sources mint authority from its result.</summary>
internal static class IdentityPolicyEvaluation
{
    /// <summary>
    /// The closed set an <see cref="OperationPolicyKind.OwnDataRequest"/> policy may carry: the eleven live-session request
    /// types, each with its one operation id, as the consent-grant arm pins its single type. A policy of this kind on any
    /// other type, or under another id, is not covered, so registering one confers nothing.
    /// </summary>
    internal static readonly FrozenDictionary<Type, string> OwnDataRequestOperations = new Dictionary<Type, string>
    {
        [typeof(CreateOwnDataExportCommand)] = IdentityOperationPolicySource.OwnDataExportCreateOperation,
        [typeof(CreateOwnDataErasureCommand)] = IdentityOperationPolicySource.OwnDataErasureCreateOperation,
        [typeof(CreateOwnAccountClosureCommand)] = IdentityOperationPolicySource.OwnAccountClosureCreateOperation,
        [typeof(ListOwnDataRequestsQuery)] = IdentityOperationPolicySource.OwnDataRequestListOperation,
        [typeof(GetOwnDataRequestQuery)] = IdentityOperationPolicySource.OwnDataRequestReadOperation,
        [typeof(CancelOwnDataRequestCommand)] = IdentityOperationPolicySource.OwnDataRequestCancelOperation,
        [typeof(RevokeOwnDataExportCommand)] = IdentityOperationPolicySource.OwnDataExportRevokeOperation,
        [typeof(MintOwnDataExportTicketCommand)] = IdentityOperationPolicySource.OwnDataExportTicketOperation,
        [typeof(ReadOwnDataExportChunkCommand)] = IdentityOperationPolicySource.OwnDataExportChunkOperation,
        [typeof(ReadOwnDataExportChunkBatchCommand)] = IdentityOperationPolicySource.OwnDataExportChunkBatchOperation,
        [typeof(ReadOwnDataRequestReceiptQuery)] = IdentityOperationPolicySource.OwnDataRequestReceiptOperation,
    }.ToFrozenDictionary();

    internal static IdentityPolicyAssessment Evaluate(OperationPolicy policy, AuthorizationCandidate candidate,
        IdentityAuthorizationResult facts, IOperationPolicyCatalog catalog)
    {
        if (facts.Outcome == IdentityAuthorizationOutcome.Unavailable)
            return Refused(ProtectedOperationOutcome.Unavailable);
        if (!facts.Covers || facts.Actor != candidate.Actor || facts.TenantId != candidate.TenantId
            || facts.OrganizationId != candidate.OrganizationId || facts.Memberships.IsDefaultOrEmpty)
            return Refused(ProtectedOperationOutcome.NotCovered);
        var members = facts.Memberships.Where(member => member.OrganizationId is null || member.OrganizationId == candidate.OrganizationId).ToArray();
        if (members.Length != facts.Memberships.Length)
            return Refused(ProtectedOperationOutcome.Unavailable);
        if (policy.Kind == OperationPolicyKind.OwnFieldConsentGrant)
        {
            if (policy.RequestType != typeof(GrantOwnMembershipFieldConsentCommand)
                || policy.Id != "tenancy.membership_field_consent.grant" || candidate.SourceKind != AuthorizationSourceKind.Http)
                return Refused(ProtectedOperationOutcome.NotCovered);
            var own = members.Where(member => member.OrganizationId == candidate.OrganizationId).ToArray();
            return own.Length == 1
                ? new(ProtectedOperationOutcome.Allowed, [own[0].MembershipId],
                    [.. own[0].Roles.Select(role => role.RoleId).Distinct()], null)
                : Refused(ProtectedOperationOutcome.NotCovered);
        }
        if (policy.Kind == OperationPolicyKind.OwnDataRequest)
        {
            // ADR-0106 § 2 and § 4: the subject's own Active Membership in exactly the announced group, through a live
            // session. A tenant-wide Membership does not cover an organization's group, nor the reverse, and no grant
            // or role is consulted: the policy confers no administration authority.
            if (candidate.SourceKind != AuthorizationSourceKind.Http
                || !OwnDataRequestOperations.TryGetValue(policy.RequestType, out var operation)
                || !string.Equals(operation, policy.Id, StringComparison.Ordinal))
                return Refused(ProtectedOperationOutcome.NotCovered);
            var own = members.Where(member => member.OrganizationId == candidate.OrganizationId).ToArray();
            return own.Length == 1
                ? new(ProtectedOperationOutcome.Allowed, [own[0].MembershipId],
                    [.. own[0].Roles.Select(role => role.RoleId).Distinct()], null)
                : Refused(ProtectedOperationOutcome.NotCovered);
        }
        if (policy.Kind is OperationPolicyKind.AccountRead or OperationPolicyKind.NativeSessionAdmission or OperationPolicyKind.OwnMembershipRead)
            return new(ProtectedOperationOutcome.Allowed, [.. members.Select(member => member.MembershipId)],
                [.. members.SelectMany(member => member.Roles).Select(role => role.RoleId).Distinct()], null);
        if (policy.Kind != OperationPolicyKind.Protected)
            return Refused(ProtectedOperationOutcome.Unavailable);
        if (policy.RequiresOrglessWrite && candidate.OrganizationId is not null
            || policy.RequiresOrganization && candidate.OrganizationId is null)
            return Refused(ProtectedOperationOutcome.Forbidden);
        foreach (var clause in policy.Alternatives)
        {
            var contributors = new List<(Guid Member, Guid Role)>();
            var satisfied = true;
            foreach (var permission in clause.RequiredPermissions)
            {
                if (!IsRegistered(permission, catalog))
                {
                    satisfied = false;
                    break;
                }
                var contributing = members.SelectMany(member => member.Roles
                    .Where(role => role.Scope == permission.Scope
                        && (permission.Scope == PermissionScope.Tenant ? member.OrganizationId is null
                            : candidate.OrganizationId is not null && member.OrganizationId == candidate.OrganizationId)
                        && role.Grants.Any(grant => grant.IsActive && grant == permission))
                    .Select(role => (Member: member.MembershipId, Role: role.RoleId))).ToArray();
                if (contributing.Length == 0)
                {
                    satisfied = false;
                    break;
                }
                contributors.AddRange(contributing);
            }
            if (satisfied)
                return new(ProtectedOperationOutcome.Allowed, [.. contributors.Select(value => value.Member).Distinct()],
                    [.. contributors.Select(value => value.Role).Distinct()], clause);
        }
        return Refused(ProtectedOperationOutcome.Forbidden);
    }

    internal static bool IsRegistered(PermissionDefinition definition, IOperationPolicyCatalog catalog) =>
        definition is { IsActive: true } && catalog.TryGetDefinition(definition.Scope, definition.Key, out var registration)
        && registration.Assignable && registration.Definition.IsActive && registration.Definition == definition;

    private static IdentityPolicyAssessment Refused(ProtectedOperationOutcome outcome) => new(outcome, [], [], null);
}

internal sealed record IdentityPolicyAssessment(ProtectedOperationOutcome Outcome, ImmutableArray<Guid> MembershipIds,
    ImmutableArray<Guid> RoleIds, OperationPolicyClause? MatchedClause)
{
    public override string ToString() => nameof(IdentityPolicyAssessment);
}
