using LearnStack.Api.Customization;
using LearnStack.Modules.Customization.Application.Contracts.CustomFields;
using LearnStack.Modules.Identity.Application.Contracts.CustomFields;
using LearnStack.Modules.Identity.Application.Contracts.Invitations;
using LearnStack.Modules.Tenancy.Application.Contracts.FieldConsents;
using LearnStack.Modules.Tenancy.Application.Contracts.Settings;
using LearnStack.Api.Account;
using LearnStack.Api.Identity;
using LearnStack.Api.Idempotency;
using LearnStack.Api.PublicReads;
using LearnStack.Api.Tenancy;
using LearnStack.Modules.Education.Application.Contracts.PublicReads;
using LearnStack.Modules.Identity.Application.Contracts.Memberships;
using LearnStack.Modules.Identity.Application.Contracts.Entry;
using LearnStack.Modules.Identity.Application.Contracts.Federation;
using LearnStack.Modules.Identity.Application.Contracts.Roles;
using LearnStack.Modules.Identity.Application.Contracts.DataRequests;
using LearnStack.Modules.Tenancy.Application.Contracts.Account;
using LearnStack.Modules.Tenancy.Application.Contracts.PublicReads;
using LearnStack.Modules.Tenancy.Application.Contracts.Tenant;
using LearnStack.SharedKernel.Permissions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing.Matching;

namespace LearnStack.Api.Authentication;

/// <summary>Exact application classification shared with the live runtime guard.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
internal sealed class OperationPolicyAttribute(Type requestType) : Attribute
{
    public Type RequestType { get; } = requestType;
}

/// <summary>A named ASP.NET requirement consumes the same canonical application policy.</summary>
internal sealed class OperationPolicyRequirement(OperationPolicy policy) : IAuthorizationRequirement
{
    internal const string Prefix = "LearnStackOperation:";
    internal OperationPolicy Policy { get; } = policy;
    internal string Name => Prefix + Policy.Id;
}

internal enum InfrastructureOperationKind { Health = 1, OpenApi = 2, Documentation = 3, PlatformOperator = 4 }

/// <summary>Only the four actual infrastructure mapping owners can attach these fixed declarations.</summary>
internal sealed class InfrastructureOperationMetadata
{
    private InfrastructureOperationMetadata(InfrastructureOperationKind kind) => Kind = kind;
    internal InfrastructureOperationKind Kind { get; }
    internal static InfrastructureOperationMetadata Health { get; } = new(InfrastructureOperationKind.Health);
    internal static InfrastructureOperationMetadata OpenApi { get; } = new(InfrastructureOperationKind.OpenApi);
    internal static InfrastructureOperationMetadata Documentation { get; } = new(InfrastructureOperationKind.Documentation);
    internal static InfrastructureOperationMetadata PlatformOperator { get; } = new(InfrastructureOperationKind.PlatformOperator);
}

internal enum HttpOperationClassification { Unmatched = 0, Refused = 1, Application = 2, Infrastructure = 3 }

/// <summary>Matched operations require an exact enumerated controller/action plus canonical metadata.</summary>
internal sealed class OperationHttpClassifier(IOperationPolicyCatalog catalog)
{
    internal HttpOperationClassification Classify(Endpoint? endpoint, out OperationPolicy? policy)
    {
        policy = null;
        if (endpoint is null || IsFrameworkMethodRejection(endpoint)) return HttpOperationClassification.Unmatched;
        var declarations = endpoint.Metadata.GetOrderedMetadata<OperationPolicyAttribute>();
        var infrastructure = endpoint.Metadata.GetOrderedMetadata<InfrastructureOperationMetadata>();
        if (infrastructure.Count != 0)
        {
            if (declarations.Count != 0 || infrastructure.Count != 1
                || endpoint.Metadata.GetMetadata<ControllerActionDescriptor>() is not null)
                return HttpOperationClassification.Refused;
            return ReferenceEquals(infrastructure[0], InfrastructureOperationMetadata.Health)
                || ReferenceEquals(infrastructure[0], InfrastructureOperationMetadata.OpenApi)
                || ReferenceEquals(infrastructure[0], InfrastructureOperationMetadata.Documentation)
                || (ReferenceEquals(infrastructure[0], InfrastructureOperationMetadata.PlatformOperator)
                    && IsOperatorEndpoint(endpoint))
                ? HttpOperationClassification.Infrastructure : HttpOperationClassification.Refused;
        }
        if (declarations.Count != 1 || endpoint.Metadata.GetMetadata<ControllerActionDescriptor>() is not { } action
            || endpoint.Metadata.GetMetadata<IEndpointNameMetadata>() is not { } name
            || endpoint.Metadata.GetMetadata<IHttpMethodMetadata>() is not { } methods
            || action.MethodInfo.DeclaringType != action.ControllerTypeInfo.AsType())
            return HttpOperationClassification.Refused;
        var expected = Expected(action.ControllerTypeInfo.AsType(), action.MethodInfo.Name);
        if (expected is null || declarations[0].RequestType != expected.Value.Request
            || name.EndpointName != expected.Value.Name || methods.HttpMethods.Count != 1
            || methods.HttpMethods[0] != expected.Value.Method || !catalog.TryGet(expected.Value.Request, out var found))
            return HttpOperationClassification.Refused;
        var authorization = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();
        var anonymous = endpoint.Metadata.GetOrderedMetadata<IAllowAnonymous>();
        if (found.Kind == OperationPolicyKind.PublicRead)
        {
            if (anonymous.Count != 1 || authorization.Count != 0) return HttpOperationClassification.Refused;
        }
        else if (found.Kind is OperationPolicyKind.AccountRead or OperationPolicyKind.Protected
            or OperationPolicyKind.NativeSessionAdmission or OperationPolicyKind.OwnMembershipRead or OperationPolicyKind.InvitationEntry or OperationPolicyKind.OwnConsentEntry or OperationPolicyKind.OwnFieldConsentGrant
            or OperationPolicyKind.OwnDataRequest or OperationPolicyKind.OwnDataRequestEntry)
        {
            if (anonymous.Count != 0 || authorization.Count != 1
                || authorization[0].AuthenticationSchemes != TenantAuthenticationRegistration.Scheme
                || authorization[0].Policy != OperationPolicyRequirement.Prefix + found.Id
                || !string.IsNullOrEmpty(authorization[0].Roles)) return HttpOperationClassification.Refused;
        }
        else return HttpOperationClassification.Refused;
        var protectedOperation = ProtectedAdministrationDescriptor.ForRequest(found.RequestType);
        if (!HasCanonicalKeyMetadata(endpoint, action, protectedOperation))
            return HttpOperationClassification.Refused;
        policy = found;
        return HttpOperationClassification.Application;
    }

    // The operator metadata is a declaration, not a proof: it classifies an endpoint as
    // infrastructure, which the tenant admission middlewares then leave alone. So it is honoured
    // only where the operator surface is: under the versioned operator prefix, behind exactly the
    // operator policy and never anonymous. Anything else carrying it is refused.
    private static bool IsOperatorEndpoint(Endpoint endpoint) =>
        endpoint is RouteEndpoint { RoutePattern.RawText: { } raw }
        && raw.TrimStart('/').StartsWith("api/platform/v1/", StringComparison.OrdinalIgnoreCase)
        && endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>() is [{ } authorize]
        && authorize.Policy == PlatformOperatorAuthentication.PolicyName
        && endpoint.Metadata.GetOrderedMetadata<IAllowAnonymous>().Count == 0;

    private static bool HasCanonicalKeyMetadata(Endpoint endpoint, ControllerActionDescriptor action,
        ProtectedAdministrationDescriptor? operation)
    {
        var keyed = endpoint.Metadata.GetOrderedMetadata<IdempotentAttribute>();
        var declarations = action.EndpointMetadata?.OfType<IdempotentAttribute>().ToArray() ?? [];
        var filters = action.FilterDescriptors?.Where(filter => filter.Filter is IdempotentAttribute).ToArray() ?? [];
        if (operation is null) return keyed.Count == 0 && declarations.Length == 0 && filters.Length == 0;
        // MVC projects the same action filter through action metadata and the
        // filter descriptor. Two independent declarations are not this projection.
        return declarations.Length == 1 && filters.Length == 1 && filters[0].Scope == 30 && filters[0].Order == 0
            && ReferenceEquals(declarations[0], filters[0].Filter)
            && declarations[0].ProtectedOperation == operation.Operation
            && keyed.Count == 2 && keyed.All(value => ReferenceEquals(value, declarations[0]));
    }

    internal static bool RequiresProtectedAdmission(Endpoint? endpoint) =>
        endpoint?.Metadata.GetMetadata<ControllerActionDescriptor>() is { } action
        && Expected(action.ControllerTypeInfo.AsType(), action.MethodInfo.Name) is { } expected
        && ProtectedAdministrationDescriptor.ForRequest(expected.Request) is not null;

    // ASP.NET's method matcher creates a non-route Endpoint with an empty metadata
    // collection and a private closure owned by this exact framework policy. Names
    // and lookalike application endpoints supply no such ownership proof.
    private static bool IsFrameworkMethodRejection(Endpoint endpoint) => endpoint.GetType() == typeof(Endpoint)
        && endpoint.Metadata.Count == 0
        && endpoint.RequestDelegate?.Method.DeclaringType?.DeclaringType == typeof(HttpMethodMatcherPolicy);

    private static (Type Request, string Name, string Method)? Expected(Type controller, string method) => (controller, method) switch
    {
        var pair when pair == (typeof(CustomFieldDefinitionsController), nameof(CustomFieldDefinitionsController.List)) => (typeof(ListCustomFieldDefinitionsQuery), "ListCustomFieldDefinitions", "GET"),
        var pair when pair == (typeof(CustomFieldDefinitionsController), nameof(CustomFieldDefinitionsController.Get)) => (typeof(GetCustomFieldDefinitionQuery), "GetCustomFieldDefinition", "GET"),
        var pair when pair == (typeof(CustomFieldDefinitionsController), nameof(CustomFieldDefinitionsController.Revisions)) => (typeof(ListCustomFieldDefinitionRevisionsQuery), "ListCustomFieldDefinitionRevisions", "GET"),
        var pair when pair == (typeof(CustomFieldDefinitionsController), nameof(CustomFieldDefinitionsController.Register)) => (typeof(RegisterCustomFieldDefinitionCommand), "RegisterCustomFieldDefinition", "POST"),
        var pair when pair == (typeof(CustomFieldDefinitionsController), nameof(CustomFieldDefinitionsController.Revise)) => (typeof(ReviseCustomFieldDefinitionDraftCommand), "ReviseCustomFieldDefinitionDraft", "PUT"),
        var pair when pair == (typeof(CustomFieldDefinitionsController), nameof(CustomFieldDefinitionsController.Publish)) => (typeof(PublishCustomFieldDefinitionCommand), "PublishCustomFieldDefinition", "POST"),
        var pair when pair == (typeof(CustomFieldDefinitionsController), nameof(CustomFieldDefinitionsController.Retire)) => (typeof(RetireCustomFieldDefinitionCommand), "RetireCustomFieldDefinition", "POST"),
        var pair when pair == (typeof(CustomFieldDefinitionsController), nameof(CustomFieldDefinitionsController.Discard)) => (typeof(DiscardCustomFieldDefinitionDraftCommand), "DiscardCustomFieldDefinitionDraft", "POST"),
        var pair when pair == (typeof(MembershipCustomFieldsController), nameof(MembershipCustomFieldsController.Get)) => (typeof(GetMembershipCustomFieldsQuery), "GetMembershipCustomFields", "GET"),
        var pair when pair == (typeof(MembershipCustomFieldsController), nameof(MembershipCustomFieldsController.GetOwn)) => (typeof(GetOwnMembershipCustomFieldsQuery), "GetOwnMembershipCustomFields", "GET"),
        var pair when pair == (typeof(MembershipCustomFieldsController), nameof(MembershipCustomFieldsController.Set)) => (typeof(SetMembershipCustomFieldsCommand), "SetMembershipCustomFields", "PATCH"),
        var pair when pair == (typeof(MembershipCustomFieldsController), nameof(MembershipCustomFieldsController.SetOwn)) => (typeof(SetOwnMembershipCustomFieldsCommand), "SetOwnMembershipCustomFields", "PATCH"),
        var pair when pair == (typeof(OwnFieldConsentController), nameof(OwnFieldConsentController.Current)) => (typeof(GetOwnMembershipFieldConsentQuery), "GetOwnMembershipFieldConsent", "GET"),
        var pair when pair == (typeof(OwnFieldConsentController), nameof(OwnFieldConsentController.Grant)) => (typeof(GrantOwnMembershipFieldConsentCommand), "GrantOwnMembershipFieldConsent", "POST"),
        var pair when pair == (typeof(PublicSiteController), nameof(PublicSiteController.Get)) => (typeof(GetPublicSiteQuery), "GetPublicSite", "GET"),
        var pair when pair == (typeof(PublicSiteController), nameof(PublicSiteController.Head)) => (typeof(GetPublicSiteQuery), "HeadPublicSite", "HEAD"),
        var pair when pair == (typeof(PublicEducationController), nameof(PublicEducationController.Catalog)) => (typeof(GetPublicCoursesQuery), "GetPublicCourses", "GET"),
        var pair when pair == (typeof(PublicEducationController), nameof(PublicEducationController.HeadCatalog)) => (typeof(GetPublicCoursesQuery), "HeadPublicCourses", "HEAD"),
        var pair when pair == (typeof(PublicEducationController), nameof(PublicEducationController.Course)) => (typeof(GetPublicCourseQuery), "GetPublicCourse", "GET"),
        var pair when pair == (typeof(PublicEducationController), nameof(PublicEducationController.HeadCourse)) => (typeof(GetPublicCourseQuery), "HeadPublicCourse", "HEAD"),
        var pair when pair == (typeof(PublicEducationController), nameof(PublicEducationController.Lesson)) => (typeof(GetPublicLessonQuery), "GetPublicLesson", "GET"),
        var pair when pair == (typeof(PublicEducationController), nameof(PublicEducationController.HeadLesson)) => (typeof(GetPublicLessonQuery), "HeadPublicLesson", "HEAD"),
        var pair when pair == (typeof(PublicSignInController), nameof(PublicSignInController.Get)) => (typeof(GetPublicSignInQuery), "GetPublicSignIn", "GET"),
        var pair when pair == (typeof(PublicSignInController), nameof(PublicSignInController.Head)) => (typeof(GetPublicSignInQuery), "HeadPublicSignIn", "HEAD"),
        var pair when pair == (typeof(AccountController), nameof(AccountController.GetSite)) => (typeof(GetAccountSiteQuery), "GetAccountSite", "GET"),
        var pair when pair == (typeof(MembershipsController), nameof(MembershipsController.List)) => (typeof(ListMembershipsQuery), "ListMemberships", "GET"),
        var pair when pair == (typeof(MembershipsController), nameof(MembershipsController.Get)) => (typeof(GetMembershipDetailQuery), "GetMembershipDetail", "GET"),
        var pair when pair == (typeof(MembershipsController), nameof(MembershipsController.ReadErasureTarget)) => (typeof(ReadRevokedMembershipForErasureQuery), "ReadRevokedMembershipForErasure", "GET"),
        var pair when pair == (typeof(MembershipsController), nameof(MembershipsController.SetProfile)) => (typeof(SetMembershipProfileCommand), "SetMembershipProfile", "PUT"),
        var pair when pair == (typeof(MembershipsController), nameof(MembershipsController.ReplaceRoles)) => (typeof(ReplaceMembershipRoleAssignmentsCommand), "ReplaceMembershipRoleAssignments", "PUT"),
        var pair when pair == (typeof(MembershipsController), nameof(MembershipsController.ChangeStatus)) => (typeof(ChangeMembershipStatusCommand), "ChangeMembershipStatus", "PUT"),
        var pair when pair == (typeof(OrganizationMembershipsController), nameof(OrganizationMembershipsController.List)) => (typeof(ListOrganizationMembershipsQuery), "ListOrganizationMemberships", "GET"),
        var pair when pair == (typeof(OwnMembershipController), nameof(OwnMembershipController.GetProfile)) => (typeof(GetOwnMembershipProfileQuery), "GetOwnMembershipProfile", "GET"),
        var pair when pair == (typeof(OwnMembershipController), nameof(OwnMembershipController.SetProfile)) => (typeof(SetOwnMembershipProfileCommand), "SetOwnMembershipProfile", "PUT"),
        var pair when pair == (typeof(OwnMembershipController), nameof(OwnMembershipController.Contexts)) => (typeof(GetOwnMembershipContextsQuery), "ListOwnMembershipContexts", "GET"),
        var pair when pair == (typeof(OwnMembershipController), nameof(OwnMembershipController.Capabilities)) => (typeof(GetOwnCapabilitiesQuery), "GetOwnCapabilities", "GET"),
        var pair when pair == (typeof(RolesController), nameof(RolesController.List)) => (typeof(ListRolesQuery), "ListRoles", "GET"),
        var pair when pair == (typeof(RolesController), nameof(RolesController.Get)) => (typeof(GetRoleDetailQuery), "GetRoleDetail", "GET"),
        var pair when pair == (typeof(RolesController), nameof(RolesController.ChangeGrants)) => (typeof(ChangeRoleGrantsCommand), "ChangeRoleGrants", "PUT"),
        var pair when pair == (typeof(RolesController), nameof(RolesController.AdoptManifest)) => (typeof(AdoptRoleGrantManifestCommand), "AdoptRoleGrantManifest", "POST"),
        var pair when pair == (typeof(PermissionsController), nameof(PermissionsController.List)) => (typeof(GetPermissionRegistryQuery), "GetPermissionRegistry", "GET"),
        var pair when pair == (typeof(OrganizationsController), nameof(OrganizationsController.List)) => (typeof(ListOrganizationsQuery), "ListOrganizations", "GET"),
        var pair when pair == (typeof(OrganizationsController), nameof(OrganizationsController.Get)) => (typeof(GetOrganizationDetailQuery), "GetOrganizationDetail", "GET"),
        var pair when pair == (typeof(OrganizationsController), nameof(OrganizationsController.Create)) => (typeof(CreateManagedOrganizationCommand), "CreateManagedOrganization", "POST"),
        var pair when pair == (typeof(OrganizationsController), nameof(OrganizationsController.Rename)) => (typeof(RenameOrganizationCommand), "RenameOrganization", "PUT"),
        var pair when pair == (typeof(OrganizationsController), nameof(OrganizationsController.Archive)) => (typeof(ArchiveOrganizationCommand), "ArchiveOrganization", "POST"),
        var pair when pair == (typeof(DefaultOrganizationController), nameof(DefaultOrganizationController.Select)) => (typeof(SelectDefaultOrganizationCommand), "SelectDefaultOrganization", "PUT"),
        var pair when pair == (typeof(NativeSessionAdmissionController), nameof(NativeSessionAdmissionController.Admit)) =>
            (typeof(AdmitNativeSessionScopeCommand), "AdmitNativeSessionScope", "POST"),
        var pair when pair == (typeof(ConsentSubjectController), nameof(ConsentSubjectController.Scopes)) => (typeof(ListOwnFieldConsentScopesQuery), "ListOwnFieldConsentScopes", "GET"),
        var pair when pair == (typeof(ConsentSubjectController), nameof(ConsentSubjectController.History)) => (typeof(ListOwnMembershipFieldConsentsQuery), "ListOwnMembershipFieldConsents", "GET"),
        var pair when pair == (typeof(ConsentSubjectController), nameof(ConsentSubjectController.Withdraw)) => (typeof(WithdrawOwnMembershipFieldConsentCommand), "WithdrawOwnMembershipFieldConsent", "POST"),
        var pair when pair == (typeof(InvitationEntryController), nameof(InvitationEntryController.Inspect)) => (typeof(InspectInvitationQuery), "InspectInvitation", "POST"),
        var pair when pair == (typeof(InvitationEntryController), nameof(InvitationEntryController.Accept)) => (typeof(AcceptInvitationCommand), "AcceptInvitation", "POST"),
        var pair when pair == (typeof(InvitationEntryController), nameof(InvitationEntryController.Result)) => (typeof(GetOwnInvitationResultQuery), "GetOwnInvitationResult", "POST"),
        var pair when pair == (typeof(InvitationsController), nameof(InvitationsController.List)) => (typeof(ListInvitationsQuery), "ListInvitations", "GET"),
        var pair when pair == (typeof(InvitationsController), nameof(InvitationsController.Get)) => (typeof(GetInvitationQuery), "GetInvitation", "GET"),
        var pair when pair == (typeof(InvitationsController), nameof(InvitationsController.Create)) => (typeof(CreateInvitationCommand), "CreateInvitation", "POST"),
        var pair when pair == (typeof(InvitationsController), nameof(InvitationsController.Revoke)) => (typeof(RevokeInvitationCommand), "RevokeInvitation", "POST"),
        var pair when pair == (typeof(InvitationsController), nameof(InvitationsController.Reissue)) => (typeof(ReissueInvitationCommand), "ReissueInvitation", "POST"),
        var pair when pair == (typeof(InvitableRolesController), nameof(InvitableRolesController.List)) => (typeof(ListInvitableRolesQuery), "ListInvitableRoles", "GET"),
        var pair when pair == (typeof(InvitationPolicyController), nameof(InvitationPolicyController.Get)) => (typeof(GetTenantInvitationPolicyQuery), "GetTenantInvitationPolicy", "GET"),
        var pair when pair == (typeof(InvitationPolicyController), nameof(InvitationPolicyController.Set)) => (typeof(SetTenantInvitationLifetimeCommand), "SetTenantInvitationLifetime", "PUT"),
        var pair when pair == (typeof(OwnDataRequestsController), nameof(OwnDataRequestsController.Create)) => (typeof(CreateOwnDataExportCommand), "CreateOwnDataExport", "POST"),
        var pair when pair == (typeof(OwnDataRequestsController), nameof(OwnDataRequestsController.CreateErasure)) => (typeof(CreateOwnDataErasureCommand), "CreateOwnDataErasure", "POST"),
        var pair when pair == (typeof(OwnDataRequestsController), nameof(OwnDataRequestsController.CreateClosure)) => (typeof(CreateOwnAccountClosureCommand), "CreateOwnAccountClosure", "POST"),
        var pair when pair == (typeof(OwnDataRequestsController), nameof(OwnDataRequestsController.List)) => (typeof(ListOwnDataRequestsQuery), "ListOwnDataRequests", "GET"),
        var pair when pair == (typeof(OwnDataRequestsController), nameof(OwnDataRequestsController.Get)) => (typeof(GetOwnDataRequestQuery), "GetOwnDataRequest", "GET"),
        var pair when pair == (typeof(OwnDataRequestsController), nameof(OwnDataRequestsController.Cancel)) => (typeof(CancelOwnDataRequestCommand), "CancelOwnDataRequest", "POST"),
        var pair when pair == (typeof(OwnDataRequestsController), nameof(OwnDataRequestsController.Revoke)) => (typeof(RevokeOwnDataExportCommand), "RevokeOwnDataExport", "POST"),
        var pair when pair == (typeof(OwnDataExportTicketsController), nameof(OwnDataExportTicketsController.MintTicket)) => (typeof(MintOwnDataExportTicketCommand), "MintOwnDataExportTicket", "POST"),
        var pair when pair == (typeof(OwnDataExportChunksController), nameof(OwnDataExportChunksController.ReadChunk)) => (typeof(ReadOwnDataExportChunkCommand), "ReadOwnDataExportChunk", "POST"),
        var pair when pair == (typeof(OwnDataExportChunksController), nameof(OwnDataExportChunksController.ReadChunkBatch)) => (typeof(ReadOwnDataExportChunkBatchCommand), "ReadOwnDataExportChunkBatch", "POST"),
        var pair when pair == (typeof(DataRequestsController), nameof(DataRequestsController.Create)) => (typeof(CreateDataExportForSubjectCommand), "CreateDataExportForSubject", "POST"),
        var pair when pair == (typeof(DataRequestsController), nameof(DataRequestsController.CreateErasure)) => (typeof(CreateDataErasureForSubjectCommand), "CreateDataErasureForSubject", "POST"),
        var pair when pair == (typeof(DataRequestsController), nameof(DataRequestsController.List)) => (typeof(ListDataRequestsQuery), "ListDataRequests", "GET"),
        var pair when pair == (typeof(DataRequestsController), nameof(DataRequestsController.Get)) => (typeof(GetDataRequestQuery), "GetDataRequest", "GET"),
        var pair when pair == (typeof(DataRequestsController), nameof(DataRequestsController.Cancel)) => (typeof(CancelDataRequestCommand), "CancelDataRequest", "POST"),
        var pair when pair == (typeof(DataRequestsController), nameof(DataRequestsController.Revoke)) => (typeof(RevokeDataExportCommand), "RevokeDataExport", "POST"),
        var pair when pair == (typeof(DataRequestEntryController), nameof(DataRequestEntryController.Scopes)) => (typeof(ListRetainedDataRequestScopesQuery), "ListRetainedDataRequestScopes", "GET"),
        var pair when pair == (typeof(DataRequestEntryController), nameof(DataRequestEntryController.ScopeLabel)) => (typeof(ReadRetainedDataRequestScopeLabelQuery), "ReadRetainedDataRequestScopeLabel", "GET"),
        var pair when pair == (typeof(DataRequestEntryController), nameof(DataRequestEntryController.Requests)) => (typeof(ListRetainedDataRequestsQuery), "ListRetainedDataRequests", "GET"),
        var pair when pair == (typeof(DataRequestEntryController), nameof(DataRequestEntryController.CreateExport)) => (typeof(CreateRetainedDataExportCommand), "CreateRetainedDataExport", "POST"),
        var pair when pair == (typeof(DataRequestEntryController), nameof(DataRequestEntryController.CreateErasure)) => (typeof(CreateRetainedDataErasureCommand), "CreateRetainedDataErasure", "POST"),
        var pair when pair == (typeof(DataRequestEntryController), nameof(DataRequestEntryController.CreateClosure)) => (typeof(CreateRetainedAccountClosureCommand), "CreateRetainedAccountClosure", "POST"),
        var pair when pair == (typeof(DataRequestEntryController), nameof(DataRequestEntryController.Cancel)) => (typeof(CancelRetainedDataRequestCommand), "CancelRetainedDataRequest", "POST"),
        var pair when pair == (typeof(DataRequestEntryController), nameof(DataRequestEntryController.RevokeExport)) => (typeof(RevokeRetainedDataExportCommand), "RevokeRetainedDataExport", "POST"),
        var pair when pair == (typeof(DataRequestEntryController), nameof(DataRequestEntryController.MintTicket)) => (typeof(MintRetainedDataExportTicketCommand), "MintRetainedDataExportTicket", "POST"),
        var pair when pair == (typeof(DataRequestEntryController), nameof(DataRequestEntryController.ReadChunk)) => (typeof(ReadRetainedDataExportChunkCommand), "ReadRetainedDataExportChunk", "POST"),
        var pair when pair == (typeof(DataRequestEntryController), nameof(DataRequestEntryController.ReadChunkBatch)) => (typeof(ReadRetainedDataExportChunkBatchCommand), "ReadRetainedDataExportChunkBatch", "POST"),
        var pair when pair == (typeof(FederationController), nameof(FederationController.Get)) => (typeof(GetFederationConnectionQuery), "GetFederationConnection", "GET"),
        var pair when pair == (typeof(FederationController), nameof(FederationController.Configure)) => (typeof(BeginConfigureFederationCommand), "ConfigureFederation", "PUT"),
        var pair when pair == (typeof(FederationController), nameof(FederationController.RotateSecret)) => (typeof(BeginRotateFederationSecretCommand), "RotateFederationSecret", "POST"),
        var pair when pair == (typeof(FederationController), nameof(FederationController.Rename)) => (typeof(BeginRenameFederationCommand), "RenameFederation", "PUT"),
        var pair when pair == (typeof(FederationController), nameof(FederationController.StartTest)) => (typeof(BeginFederationTestStartCommand), "StartFederationTest", "POST"),
        var pair when pair == (typeof(FederationController), nameof(FederationController.RecordTestResult)) => (typeof(RecordFederationTestResultCommand), "RecordFederationTestResult", "POST"),
        var pair when pair == (typeof(FederationController), nameof(FederationController.Activate)) => (typeof(ActivateFederationCommand), "ActivateFederation", "POST"),
        var pair when pair == (typeof(FederationController), nameof(FederationController.Disable)) => (typeof(BeginDisableFederationCommand), "DisableFederation", "POST"),
        var pair when pair == (typeof(FederationController), nameof(FederationController.Enable)) => (typeof(EnableFederationCommand), "EnableFederation", "POST"),
        var pair when pair == (typeof(FederationController), nameof(FederationController.Delete)) => (typeof(BeginDeleteFederationCommand), "DeleteFederation", "POST"),
        var pair when pair == (typeof(FederationController), nameof(FederationController.Resume)) => (typeof(ResumeFederationOperationCommand), "ResumeFederationOperation", "POST"),
        _ => null,
    };
}
