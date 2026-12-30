using LearnStack.Modules.Customization.Application.Contracts.CustomFields;
using LearnStack.Modules.Identity.Application.Contracts.CustomFields;
using LearnStack.Modules.Tenancy.Application.Contracts.FieldConsents;
using FluentAssertions;
using LearnStack.Infrastructure.Audit;
using LearnStack.Modules.Education.Application.Contracts.PublicReads;
using LearnStack.Modules.Identity.Application.Contracts.Memberships;
using LearnStack.Modules.Identity.Application.Contracts.Entry;
using LearnStack.Modules.Identity.Application.Contracts.Invitations;
using LearnStack.Modules.Identity.Domain;
using LearnStack.Modules.Tenancy.Application.Contracts.Account;
using LearnStack.Modules.Tenancy.Application.Contracts.PublicReads;
using LearnStack.SharedKernel.Tenancy;
using LearnStack.SharedKernel.Audit;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Xunit;

namespace LearnStack.Tests.Architecture;

/// <summary>ADR-0064/0076/0078/0079's finite HTTP ceiling with live application authorization.</summary>
public sealed partial class AuthenticatedHttpSurfaceTests
{
    private const string PublicSite = "LearnStack.Api.PublicReads.PublicSiteController";
    private const string PublicEducation = "LearnStack.Api.PublicReads.PublicEducationController";
    private const string Account = "LearnStack.Api.Account.AccountController";
    private const string Directory = "LearnStack.Api.Identity.MembershipsController";
    private const string Admission = "LearnStack.Api.Identity.NativeSessionAdmissionController";
    private const string Versioning = "LearnStack.Api.Versioning.ApiVersioningExtensions";
    private const string Route = "Microsoft.AspNetCore.Mvc.RouteAttribute";
    private const string FederationController = "LearnStack.Api.Identity.FederationController";
    private const string FederationRunner = "LearnStack.Modules.Identity.Application.Federation.FederationOperationRunner";

    /// <summary>
    /// ADR-0099's sanctioned surface: the federation controller and its wire models hold only the runner and its
    /// nonpersistent input/output records. The runner's own boundary is FederationApplicationConventionTests.
    /// </summary>
    private static readonly string[] FederationSurface =
    [
        FederationRunner, "LearnStack.Modules.Identity.Application.Federation.FederationConfigureInput",
        "LearnStack.Modules.Identity.Application.Federation.FederationRun", "LearnStack.Modules.Identity.Application.Federation.FederationConnectionDetail",
        "LearnStack.Modules.Identity.Application.Federation.FederationProviderObservation",
        "LearnStack.Modules.Identity.Application.Federation.FederationCertificates",
    ];

    /// <summary>Each federation action calls exactly one runner operation and never ISender.</summary>
    private static bool FederationHandoff(TypeDefinition type, MethodDefinition action)
    {
        var body = Il.Methods(type).Where(method => (method.DeclaredAs == action.Name
                || method.Definition.Name.StartsWith("<" + action.Name + ">", StringComparison.Ordinal)) && method.Definition.HasBody)
            .SelectMany(method => method.Definition.Body.Instructions).ToArray();
        var runs = body.Count(instruction => instruction.Operand is MethodReference call && call.DeclaringType.FullName == FederationRunner);
        return runs == 1 && !body.Any(instruction => instruction.Operand is MethodReference call
            && call.DeclaringType.FullName == typeof(ISender).FullName);
    }

    private sealed record AuditDeclaration(OperationClass? Class = null, OperationType? Type = null,
        string? Operation = null, System.Type? Entity = null);

    private sealed record Endpoint(string Controller, string Action, string Verb, string Resource,
        string? Suffix, string Operation, Type Request, string? Policy, Type? Response,
        int Status, int? ProtectedOperation, AuditDeclaration Audit);

    // Independent literal contract, deliberately ordered like the separately validated
    // classifier. Never generate this expectation from production endpoint metadata.
    private static readonly Endpoint[] Endpoints =
    [
        new("LearnStack.Api.Customization.CustomFieldDefinitionsController", "List", "GET", "customization/custom-field-definitions", null,
            "ListCustomFieldDefinitions", typeof(ListCustomFieldDefinitionsQuery), "LearnStackOperation:customization.custom_field.list",
            typeof(LearnStack.Api.Customization.CustomFieldDefinitionPageResponse), 200, null, new()),
        new("LearnStack.Api.Customization.CustomFieldDefinitionsController", "Get", "GET", "customization/custom-field-definitions", "{id}",
            "GetCustomFieldDefinition", typeof(GetCustomFieldDefinitionQuery), "LearnStackOperation:customization.custom_field.read",
            typeof(LearnStack.Api.Customization.CustomFieldDefinitionResponse), 200, null, new()),
        new("LearnStack.Api.Customization.CustomFieldDefinitionsController", "Revisions", "GET", "customization/custom-field-definitions", "{id}/revisions",
            "ListCustomFieldDefinitionRevisions", typeof(ListCustomFieldDefinitionRevisionsQuery), "LearnStackOperation:customization.custom_field.list_revisions",
            typeof(LearnStack.Api.Customization.CustomFieldDefinitionPageResponse), 200, null, new()),
        new("LearnStack.Api.Customization.CustomFieldDefinitionsController", "Register", "POST", "customization/custom-field-definitions", null,
            "RegisterCustomFieldDefinition", typeof(RegisterCustomFieldDefinitionCommand), "LearnStackOperation:customization.custom_field.register",
            typeof(LearnStack.Api.Customization.CustomFieldReceiptResponse), 201, 15, new(OperationClass.Must, OperationType.Create, "customization.custom_field.register", typeof(LearnStack.Modules.Customization.Domain.TenantCustomFieldDef))),
        new("LearnStack.Api.Customization.CustomFieldDefinitionsController", "Revise", "PUT", "customization/custom-field-definitions", "{id}",
            "ReviseCustomFieldDefinitionDraft", typeof(ReviseCustomFieldDefinitionDraftCommand), "LearnStackOperation:customization.custom_field.revise",
            typeof(LearnStack.Api.Customization.CustomFieldReceiptResponse), 200, 16, new(OperationClass.Must, OperationType.Update, "customization.custom_field.revise", typeof(LearnStack.Modules.Customization.Domain.TenantCustomFieldDef))),
        new("LearnStack.Api.Customization.CustomFieldDefinitionsController", "Publish", "POST", "customization/custom-field-definitions", "{id}/publication",
            "PublishCustomFieldDefinition", typeof(PublishCustomFieldDefinitionCommand), "LearnStackOperation:customization.custom_field.publish",
            typeof(LearnStack.Api.Customization.CustomFieldReceiptResponse), 200, 17, new(OperationClass.Must, OperationType.Update, "customization.custom_field.publish", typeof(LearnStack.Modules.Customization.Domain.TenantCustomFieldDef))),
        new("LearnStack.Api.Customization.CustomFieldDefinitionsController", "Retire", "POST", "customization/custom-field-definitions", "{id}/retirement",
            "RetireCustomFieldDefinition", typeof(RetireCustomFieldDefinitionCommand), "LearnStackOperation:customization.custom_field.retire",
            typeof(LearnStack.Api.Customization.CustomFieldReceiptResponse), 200, 18, new(OperationClass.Must, OperationType.Update, "customization.custom_field.retire", typeof(LearnStack.Modules.Customization.Domain.TenantCustomFieldDef))),
        new("LearnStack.Api.Customization.CustomFieldDefinitionsController", "Discard", "POST", "customization/custom-field-definitions", "{id}/discard",
            "DiscardCustomFieldDefinitionDraft", typeof(DiscardCustomFieldDefinitionDraftCommand), "LearnStackOperation:customization.custom_field.discard",
            typeof(LearnStack.Api.Customization.CustomFieldReceiptResponse), 200, 19, new(OperationClass.Must, OperationType.Delete, "customization.custom_field.discard", typeof(LearnStack.Modules.Customization.Domain.TenantCustomFieldDef))),
        new("LearnStack.Api.Identity.MembershipCustomFieldsController", "Get", "GET", "identity", "memberships/{id}/custom-fields",
            "GetMembershipCustomFields", typeof(GetMembershipCustomFieldsQuery), "LearnStackOperation:identity.membership.custom_fields_read",
            typeof(LearnStack.Api.Customization.MembershipCustomFieldsResponse), 200, null, new(OperationClass.Must, OperationType.ReadSensitive, "identity.membership.custom_fields_read", typeof(LearnStack.Modules.Identity.Domain.Membership))),
        new("LearnStack.Api.Identity.MembershipCustomFieldsController", "GetOwn", "GET", "identity", "me/custom-fields",
            "GetOwnMembershipCustomFields", typeof(GetOwnMembershipCustomFieldsQuery), "LearnStackOperation:identity.membership.custom_fields_read_own",
            typeof(LearnStack.Api.Customization.MembershipCustomFieldsResponse), 200, null, new()),
        new("LearnStack.Api.Identity.MembershipCustomFieldsController", "Set", "PATCH", "identity", "memberships/{id}/custom-fields",
            "SetMembershipCustomFields", typeof(SetMembershipCustomFieldsCommand), "LearnStackOperation:identity.membership.custom_fields_write",
            typeof(LearnStack.Api.Customization.CustomFieldReceiptResponse), 200, 20, new(OperationClass.Must, OperationType.Update, "identity.membership.custom_fields_write", typeof(LearnStack.Modules.Identity.Domain.Membership))),
        new("LearnStack.Api.Identity.MembershipCustomFieldsController", "SetOwn", "PATCH", "identity", "me/custom-fields",
            "SetOwnMembershipCustomFields", typeof(SetOwnMembershipCustomFieldsCommand), "LearnStackOperation:identity.membership.custom_fields_write_own",
            typeof(LearnStack.Api.Customization.CustomFieldReceiptResponse), 200, 21, new(OperationClass.Must, OperationType.Update, "identity.membership.custom_fields_write", typeof(LearnStack.Modules.Identity.Domain.Membership))),
        new("LearnStack.Api.Tenancy.OwnFieldConsentController", "Current", "GET", "tenancy/membership-field-consents", "own",
            "GetOwnMembershipFieldConsent", typeof(GetOwnMembershipFieldConsentQuery), "LearnStackOperation:tenancy.membership_field_consent.get_own",
            typeof(LearnStack.Api.Tenancy.OwnFieldConsentCurrentResponse), 200, null, new()),
        new("LearnStack.Api.Tenancy.OwnFieldConsentController", "Grant", "POST", "tenancy/membership-field-consents", "grants",
            "GrantOwnMembershipFieldConsent", typeof(GrantOwnMembershipFieldConsentCommand), "LearnStackOperation:tenancy.membership_field_consent.grant",
            typeof(LearnStack.Api.Customization.FieldConsentReceiptResponse), 200, 22, new(OperationClass.Must, OperationType.Create, "tenancy.membership_field_consent.grant", typeof(LearnStack.Modules.Tenancy.Domain.MembershipFieldConsent))),
        new("LearnStack.Api.PublicReads.PublicSiteController", "Get", "GET", "public/site", null,
            "GetPublicSite", typeof(LearnStack.Modules.Tenancy.Application.Contracts.PublicReads.GetPublicSiteQuery), null,
            typeof(LearnStack.Modules.Tenancy.Application.Contracts.PublicReads.PublicSite), 200, null, new()),
        new("LearnStack.Api.PublicReads.PublicSiteController", "Head", "HEAD", "public/site", null,
            "HeadPublicSite", typeof(LearnStack.Modules.Tenancy.Application.Contracts.PublicReads.GetPublicSiteQuery), null,
            null, 200, null, new()),
        new("LearnStack.Api.PublicReads.PublicEducationController", "Catalog", "GET", "public/courses", null,
            "GetPublicCourses", typeof(LearnStack.Modules.Education.Application.Contracts.PublicReads.GetPublicCoursesQuery), null,
            typeof(LearnStack.Modules.Education.Application.Contracts.PublicReads.PublicCourseCatalog), 200, null, new()),
        new("LearnStack.Api.PublicReads.PublicEducationController", "HeadCatalog", "HEAD", "public/courses", null,
            "HeadPublicCourses", typeof(LearnStack.Modules.Education.Application.Contracts.PublicReads.GetPublicCoursesQuery), null,
            null, 200, null, new()),
        new("LearnStack.Api.PublicReads.PublicEducationController", "Course", "GET", "public/courses", "{slug}",
            "GetPublicCourse", typeof(LearnStack.Modules.Education.Application.Contracts.PublicReads.GetPublicCourseQuery), null,
            typeof(LearnStack.Modules.Education.Application.Contracts.PublicReads.PublicCourseDetail), 200, null, new()),
        new("LearnStack.Api.PublicReads.PublicEducationController", "HeadCourse", "HEAD", "public/courses", "{slug}",
            "HeadPublicCourse", typeof(LearnStack.Modules.Education.Application.Contracts.PublicReads.GetPublicCourseQuery), null,
            null, 200, null, new()),
        new("LearnStack.Api.PublicReads.PublicEducationController", "Lesson", "GET", "public/courses", "{slug}/lessons/{lessonSlug}",
            "GetPublicLesson", typeof(LearnStack.Modules.Education.Application.Contracts.PublicReads.GetPublicLessonQuery), null,
            typeof(LearnStack.Modules.Education.Application.Contracts.PublicReads.PublicLessonDetail), 200, null, new()),
        new("LearnStack.Api.PublicReads.PublicEducationController", "HeadLesson", "HEAD", "public/courses", "{slug}/lessons/{lessonSlug}",
            "HeadPublicLesson", typeof(LearnStack.Modules.Education.Application.Contracts.PublicReads.GetPublicLessonQuery), null,
            null, 200, null, new()),
        new("LearnStack.Api.PublicReads.PublicSignInController", "Get", "GET", "public/sign-in", null,
            "GetPublicSignIn", typeof(LearnStack.Modules.Identity.Application.Contracts.Federation.GetPublicSignInQuery), null,
            typeof(LearnStack.Modules.Identity.Application.Contracts.Federation.PublicSignIn), 200, null, new()),
        new("LearnStack.Api.PublicReads.PublicSignInController", "Head", "HEAD", "public/sign-in", null,
            "HeadPublicSignIn", typeof(LearnStack.Modules.Identity.Application.Contracts.Federation.GetPublicSignInQuery), null,
            null, 200, null, new()),
        new("LearnStack.Api.Account.AccountController", "GetSite", "GET", "account", "site",
            "GetAccountSite", typeof(LearnStack.Modules.Tenancy.Application.Contracts.Account.GetAccountSiteQuery), "LearnStackOperation:tenancy.account_site.read",
            typeof(LearnStack.Modules.Tenancy.Application.Contracts.Account.AccountSite), 200, null, new()),
        new("LearnStack.Api.Identity.MembershipsController", "List", "GET", "identity/memberships", null,
            "ListMemberships", typeof(LearnStack.Modules.Identity.Application.Contracts.Memberships.ListMembershipsQuery), "LearnStackOperation:identity.membership.list",
            typeof(LearnStack.SharedKernel.Pagination.Page<LearnStack.Modules.Identity.Application.Contracts.Memberships.MembershipDirectoryItem>), 200, null, new(OperationClass.Must, OperationType.ReadSensitive, "identity.membership.list", typeof(LearnStack.Modules.Identity.Domain.Membership))),
        new("LearnStack.Api.Identity.MembershipsController", "Get", "GET", "identity/memberships", "{id}",
            "GetMembershipDetail", typeof(LearnStack.Modules.Identity.Application.Contracts.Memberships.GetMembershipDetailQuery), "LearnStackOperation:identity.membership.read",
            typeof(LearnStack.Api.Identity.MembershipDetailResponse), 200, null, new(OperationClass.Must, OperationType.ReadSensitive, "identity.membership.read", typeof(LearnStack.Modules.Identity.Domain.Membership))),
        new("LearnStack.Api.Identity.MembershipsController", "ReadErasureTarget", "GET", "identity/memberships", "{id}/erasure-target",
            "ReadRevokedMembershipForErasure", typeof(LearnStack.Modules.Identity.Application.Contracts.Memberships.ReadRevokedMembershipForErasureQuery), "LearnStackOperation:identity.membership.read_erasure_target",
            typeof(LearnStack.Api.Identity.RevokedMembershipErasureTarget), 200, null, new(OperationClass.Must, OperationType.ReadSensitive, "identity.membership.read_erasure_target", typeof(LearnStack.Modules.Identity.Domain.Membership))),
        new("LearnStack.Api.Identity.MembershipsController", "SetProfile", "PUT", "identity/memberships", "{id}/profile",
            "SetMembershipProfile", typeof(LearnStack.Modules.Identity.Application.Contracts.Memberships.SetMembershipProfileCommand), "LearnStackOperation:identity.membership_profile.write",
            typeof(LearnStack.Api.Identity.AdministrationVersionReceipt), 200, 1, new(OperationClass.Must, OperationType.Update, "identity.membership_profile.write", typeof(LearnStack.Modules.Identity.Domain.Membership))),
        new("LearnStack.Api.Identity.MembershipsController", "ReplaceRoles", "PUT", "identity/memberships", "{id}/role-assignments",
            "ReplaceMembershipRoleAssignments", typeof(LearnStack.Modules.Identity.Application.Contracts.Memberships.ReplaceMembershipRoleAssignmentsCommand), "LearnStackOperation:identity.membership.replace_role_assignments",
            typeof(LearnStack.Api.Identity.AdministrationVersionReceipt), 200, 4, new(OperationClass.Must, OperationType.SecurityEvent, "identity.membership.replace_role_assignments", typeof(LearnStack.Modules.Identity.Domain.Membership))),
        new("LearnStack.Api.Identity.MembershipsController", "ChangeStatus", "PUT", "identity/memberships", "{id}/status",
            "ChangeMembershipStatus", typeof(LearnStack.Modules.Identity.Application.Contracts.Memberships.ChangeMembershipStatusCommand), "LearnStackOperation:identity.membership.change_status",
            typeof(LearnStack.Api.Identity.AdministrationVersionReceipt), 200, 3, new(OperationClass.Must, OperationType.SecurityEvent, "identity.membership.change_status", typeof(LearnStack.Modules.Identity.Domain.Membership))),
        new("LearnStack.Api.Identity.OrganizationMembershipsController", "List", "GET", "identity/organization-memberships", null,
            "ListOrganizationMemberships", typeof(LearnStack.Modules.Identity.Application.Contracts.Memberships.ListOrganizationMembershipsQuery), "LearnStackOperation:identity.membership.list_organization",
            typeof(LearnStack.SharedKernel.Pagination.Page<LearnStack.Modules.Identity.Application.Contracts.Memberships.MembershipDirectoryItem>), 200, null, new(OperationClass.Must, OperationType.ReadSensitive, "identity.membership.list_organization", typeof(LearnStack.Modules.Identity.Domain.Membership))),
        new("LearnStack.Api.Identity.OwnMembershipController", "GetProfile", "GET", "identity/me", "profile",
            "GetOwnMembershipProfile", typeof(LearnStack.Modules.Identity.Application.Contracts.Memberships.GetOwnMembershipProfileQuery), "LearnStackOperation:identity.membership_profile.read_own",
            typeof(LearnStack.Api.Identity.OwnMembershipProfileResponse), 200, null, new()),
        new("LearnStack.Api.Identity.OwnMembershipController", "SetProfile", "PUT", "identity/me", "profile",
            "SetOwnMembershipProfile", typeof(LearnStack.Modules.Identity.Application.Contracts.Memberships.SetOwnMembershipProfileCommand), "LearnStackOperation:identity.membership_profile.write_own",
            typeof(LearnStack.Api.Identity.AdministrationVersionReceipt), 200, 2, new(OperationClass.Must, OperationType.Update, "identity.membership_profile.write", typeof(LearnStack.Modules.Identity.Domain.Membership))),
        new("LearnStack.Api.Identity.OwnMembershipController", "Contexts", "GET", "identity/me", "contexts",
            "ListOwnMembershipContexts", typeof(LearnStack.Modules.Identity.Application.Contracts.Memberships.GetOwnMembershipContextsQuery), "LearnStackOperation:identity.membership.list_own_contexts",
            typeof(LearnStack.Api.Identity.OwnMembershipContextPage), 200, null, new()),
        new("LearnStack.Api.Identity.OwnMembershipController", "Capabilities", "GET", "identity/me", "capabilities",
            "GetOwnCapabilities", typeof(LearnStack.Modules.Identity.Application.Contracts.Memberships.GetOwnCapabilitiesQuery), "LearnStackOperation:identity.membership.read_own_capabilities",
            typeof(LearnStack.Modules.Identity.Application.Contracts.Memberships.OwnCapabilitiesDto), 200, null, new()),
        new("LearnStack.Api.Identity.RolesController", "List", "GET", "identity/roles", null,
            "ListRoles", typeof(LearnStack.Modules.Identity.Application.Contracts.Roles.ListRolesQuery), "LearnStackOperation:identity.role.list",
            typeof(LearnStack.Api.Identity.RoleDirectoryResponse), 200, null, new(OperationClass.Must, OperationType.ReadSensitive, "identity.role.list", typeof(LearnStack.Modules.Identity.Domain.Role))),
        new("LearnStack.Api.Identity.RolesController", "Get", "GET", "identity/roles", "{id}",
            "GetRoleDetail", typeof(LearnStack.Modules.Identity.Application.Contracts.Roles.GetRoleDetailQuery), "LearnStackOperation:identity.role.read",
            typeof(LearnStack.Api.Identity.RoleDetailResponse), 200, null, new(OperationClass.Must, OperationType.ReadSensitive, "identity.role.read", typeof(LearnStack.Modules.Identity.Domain.Role))),
        new("LearnStack.Api.Identity.RolesController", "ChangeGrants", "PUT", "identity/roles", "{id}/grants",
            "ChangeRoleGrants", typeof(LearnStack.Modules.Identity.Application.Contracts.Roles.ChangeRoleGrantsCommand), "LearnStackOperation:identity.role.change_grants",
            typeof(LearnStack.Api.Identity.AdministrationVersionReceipt), 200, 5, new(OperationClass.Must, OperationType.SecurityEvent, "identity.role.change_grants", typeof(LearnStack.Modules.Identity.Domain.Role))),
        new("LearnStack.Api.Identity.RolesController", "AdoptManifest", "POST", "identity/roles", "{id}/manifest-adoptions",
            "AdoptRoleGrantManifest", typeof(LearnStack.Modules.Identity.Application.Contracts.Roles.AdoptRoleGrantManifestCommand), "LearnStackOperation:identity.role.adopt_manifest",
            typeof(LearnStack.Api.Identity.AdministrationVersionReceipt), 200, 6, new(OperationClass.Must, OperationType.SecurityEvent, "identity.role.adopt_manifest", typeof(LearnStack.Modules.Identity.Domain.Role))),
        new("LearnStack.Api.Identity.PermissionsController", "List", "GET", "identity/permissions", null,
            "GetPermissionRegistry", typeof(LearnStack.Modules.Identity.Application.Contracts.Roles.GetPermissionRegistryQuery), "LearnStackOperation:identity.role.list_permissions",
            typeof(LearnStack.Api.Identity.PermissionRegistryResponse), 200, null, new(OperationClass.Must, OperationType.ReadSensitive, "identity.role.list_permissions", typeof(LearnStack.Modules.Identity.Domain.Role))),
        new("LearnStack.Api.Tenancy.OrganizationsController", "List", "GET", "tenancy/organizations", null,
            "ListOrganizations", typeof(LearnStack.Modules.Tenancy.Application.Contracts.Tenant.ListOrganizationsQuery), "LearnStackOperation:tenancy.organization.list",
            typeof(LearnStack.Api.Identity.OrganizationDirectoryResponse), 200, null, new(OperationClass.Must, OperationType.ReadSensitive, "tenancy.organization.list", typeof(LearnStack.Modules.Tenancy.Domain.Organization))),
        new("LearnStack.Api.Tenancy.OrganizationsController", "Get", "GET", "tenancy/organizations", "{id}",
            "GetOrganizationDetail", typeof(LearnStack.Modules.Tenancy.Application.Contracts.Tenant.GetOrganizationDetailQuery), "LearnStackOperation:tenancy.organization.read",
            typeof(LearnStack.Api.Identity.OrganizationResponse), 200, null, new(OperationClass.Must, OperationType.ReadSensitive, "tenancy.organization.read", typeof(LearnStack.Modules.Tenancy.Domain.Organization))),
        new("LearnStack.Api.Tenancy.OrganizationsController", "Create", "POST", "tenancy/organizations", null,
            "CreateManagedOrganization", typeof(LearnStack.Modules.Tenancy.Application.Contracts.Tenant.CreateManagedOrganizationCommand), "LearnStackOperation:tenancy.organization.create",
            typeof(LearnStack.Api.Identity.AdministrationVersionReceipt), 201, 7, new(OperationClass.Must, OperationType.Create, "tenancy.organization.create", typeof(LearnStack.Modules.Tenancy.Domain.Organization))),
        new("LearnStack.Api.Tenancy.OrganizationsController", "Rename", "PUT", "tenancy/organizations", "{id}",
            "RenameOrganization", typeof(LearnStack.Modules.Tenancy.Application.Contracts.Tenant.RenameOrganizationCommand), "LearnStackOperation:tenancy.organization.rename",
            typeof(LearnStack.Api.Identity.AdministrationVersionReceipt), 200, 8, new(OperationClass.Should, OperationType.Update, "tenancy.organization.rename", typeof(LearnStack.Modules.Tenancy.Domain.Organization))),
        new("LearnStack.Api.Tenancy.OrganizationsController", "Archive", "POST", "tenancy/organizations", "{id}/archive",
            "ArchiveOrganization", typeof(LearnStack.Modules.Tenancy.Application.Contracts.Tenant.ArchiveOrganizationCommand), "LearnStackOperation:tenancy.organization.archive",
            typeof(LearnStack.Api.Identity.AdministrationVersionReceipt), 200, 9, new(OperationClass.Must, OperationType.Update, "tenancy.organization.archive", typeof(LearnStack.Modules.Tenancy.Domain.Organization))),
        new("LearnStack.Api.Tenancy.DefaultOrganizationController", "Select", "PUT", "tenancy/default-organization", null,
            "SelectDefaultOrganization", typeof(LearnStack.Modules.Tenancy.Application.Contracts.Tenant.SelectDefaultOrganizationCommand), "LearnStackOperation:tenancy.organization.select_default",
            typeof(LearnStack.Api.Identity.AdministrationVersionReceipt), 200, 10, new(OperationClass.Must, OperationType.Update, "tenancy.organization.select_default", typeof(LearnStack.Modules.Tenancy.Domain.Tenant))),
        new("LearnStack.Api.Identity.NativeSessionAdmissionController", "Admit", "POST", "identity/session-scope/admissions", null,
            "AdmitNativeSessionScope", typeof(LearnStack.Modules.Identity.Application.Contracts.Entry.AdmitNativeSessionScopeCommand), "LearnStackOperation:identity.membership.admit_session_scope",
            typeof(LearnStack.Api.Identity.NativeSessionScopeAdmission), 200, null, new(OperationClass.Must, OperationType.SecurityEvent, "identity.membership.admit_session_scope", typeof(LearnStack.Modules.Identity.Domain.Membership))),
        new("LearnStack.Api.Tenancy.ConsentSubjectController", "Scopes", "GET", "tenancy/membership-field-consents", "own/scopes",
            "ListOwnFieldConsentScopes", typeof(ListOwnFieldConsentScopesQuery), "LearnStackOperation:tenancy.membership_field_consent.scopes",
            typeof(LearnStack.Api.Tenancy.ConsentScopePageResponse), 200, null, new()),
        new("LearnStack.Api.Tenancy.ConsentSubjectController", "History", "GET", "tenancy/membership-field-consents", "own/history",
            "ListOwnMembershipFieldConsents", typeof(ListOwnMembershipFieldConsentsQuery), "LearnStackOperation:tenancy.membership_field_consent.history",
            typeof(LearnStack.Api.Tenancy.ConsentHistoryPageResponse), 200, null, new()),
        new("LearnStack.Api.Tenancy.ConsentSubjectController", "Withdraw", "POST", "tenancy/membership-field-consents", "withdrawals",
            "WithdrawOwnMembershipFieldConsent", typeof(WithdrawOwnMembershipFieldConsentCommand), "LearnStackOperation:tenancy.membership_field_consent.withdraw",
            typeof(LearnStack.Api.Tenancy.ConsentWithdrawalResponse), 200, 23, new(OperationClass.Must, OperationType.Create, "tenancy.membership_field_consent.withdraw", typeof(LearnStack.Modules.Tenancy.Domain.MembershipFieldConsent))),
        new("LearnStack.Api.Identity.InvitationEntryController", "Inspect", "POST", "identity/invitation-entry", "inspections",
            "InspectInvitation", typeof(InspectInvitationQuery), "LearnStackOperation:identity.invitation.inspect",
            typeof(LearnStack.Api.Identity.InvitationInspectionResponse), 200, null, new()),
        new("LearnStack.Api.Identity.InvitationEntryController", "Accept", "POST", "identity/invitation-entry", "acceptances",
            "AcceptInvitation", typeof(AcceptInvitationCommand), "LearnStackOperation:identity.invitation.accept",
            typeof(LearnStack.Api.Identity.InvitationAcceptanceResponse), 200, null, new(OperationClass.Must, OperationType.SecurityEvent, "identity.invitation.accept", typeof(Invitation))),
        new("LearnStack.Api.Identity.InvitationEntryController", "Result", "POST", "identity/invitation-entry", "results",
            "GetOwnInvitationResult", typeof(GetOwnInvitationResultQuery), "LearnStackOperation:identity.invitation.read_own_result",
            typeof(LearnStack.Api.Identity.InvitationAcceptanceResponse), 200, null, new()),
        new("LearnStack.Api.Identity.InvitationsController", "List", "GET", "identity/invitations", null,
            "ListInvitations", typeof(LearnStack.Modules.Identity.Application.Contracts.Invitations.ListInvitationsQuery), "LearnStackOperation:identity.invitation.list",
            typeof(LearnStack.Api.Identity.InvitationPage), 200, null, new(OperationClass.Must, OperationType.ReadSensitive, "identity.invitation.list", typeof(LearnStack.Modules.Identity.Domain.Invitation))),
        new("LearnStack.Api.Identity.InvitationsController", "Get", "GET", "identity/invitations", "{id}",
            "GetInvitation", typeof(LearnStack.Modules.Identity.Application.Contracts.Invitations.GetInvitationQuery), "LearnStackOperation:identity.invitation.read",
            typeof(LearnStack.Api.Identity.InvitationResponse), 200, null, new(OperationClass.Must, OperationType.ReadSensitive, "identity.invitation.read", typeof(LearnStack.Modules.Identity.Domain.Invitation))),
        new("LearnStack.Api.Identity.InvitationsController", "Create", "POST", "identity/invitations", null,
            "CreateInvitation", typeof(LearnStack.Modules.Identity.Application.Contracts.Invitations.CreateInvitationCommand), "LearnStackOperation:identity.invitation.create",
            typeof(LearnStack.Api.Identity.AdministrationVersionReceipt), 201, 11, new(OperationClass.Must, OperationType.SecurityEvent, "identity.invitation.create", typeof(LearnStack.Modules.Identity.Domain.Invitation))),
        new("LearnStack.Api.Identity.InvitationsController", "Revoke", "POST", "identity/invitations", "{id}/revocations",
            "RevokeInvitation", typeof(LearnStack.Modules.Identity.Application.Contracts.Invitations.RevokeInvitationCommand), "LearnStackOperation:identity.invitation.revoke",
            typeof(LearnStack.Api.Identity.AdministrationVersionReceipt), 200, 12, new(OperationClass.Must, OperationType.SecurityEvent, "identity.invitation.revoke", typeof(LearnStack.Modules.Identity.Domain.Invitation))),
        new("LearnStack.Api.Identity.InvitationsController", "Reissue", "POST", "identity/invitations", "{id}/reissues",
            "ReissueInvitation", typeof(LearnStack.Modules.Identity.Application.Contracts.Invitations.ReissueInvitationCommand), "LearnStackOperation:identity.invitation.reissue",
            typeof(LearnStack.Api.Identity.AdministrationVersionReceipt), 200, 13, new(OperationClass.Must, OperationType.SecurityEvent, "identity.invitation.reissue", typeof(LearnStack.Modules.Identity.Domain.Invitation))),
        new("LearnStack.Api.Identity.InvitableRolesController", "List", "GET", "identity/invitable-roles", null,
            "ListInvitableRoles", typeof(LearnStack.Modules.Identity.Application.Contracts.Invitations.ListInvitableRolesQuery), "LearnStackOperation:identity.invitation.list_invitable_roles",
            typeof(LearnStack.Api.Identity.InvitableRoleDirectory), 200, null, new(OperationClass.Must, OperationType.ReadSensitive, "identity.invitation.list_invitable_roles", typeof(LearnStack.Modules.Identity.Domain.Invitation))),
        new("LearnStack.Api.Tenancy.InvitationPolicyController", "Get", "GET", "tenancy/settings/invitation-policy", null,
            "GetTenantInvitationPolicy", typeof(LearnStack.Modules.Tenancy.Application.Contracts.Settings.GetTenantInvitationPolicyQuery), "LearnStackOperation:tenancy.setting.read_invitation_policy",
            typeof(LearnStack.Api.Identity.InvitationPolicyResponse), 200, null, new()),
        new("LearnStack.Api.Tenancy.InvitationPolicyController", "Set", "PUT", "tenancy/settings/invitation-policy", null,
            "SetTenantInvitationLifetime", typeof(LearnStack.Modules.Tenancy.Application.Contracts.Settings.SetTenantInvitationLifetimeCommand), "LearnStackOperation:tenancy.setting.write_invitation_lifetime",
            typeof(LearnStack.Api.Identity.AdministrationVersionReceipt), 200, 14, new(OperationClass.Must, OperationType.Update, "tenancy.setting.write", typeof(LearnStack.Modules.Tenancy.Domain.TenantSetting))),
        // ADR-0106, ADR-0107 § 4: the subject's key-less own data requests and the administrator's status-only view.
        new("LearnStack.Api.Identity.OwnDataRequestsController", "Create", "POST", "identity/me/data-requests", "exports",
            "CreateOwnDataExport", typeof(LearnStack.Modules.Identity.Application.Contracts.DataRequests.CreateOwnDataExportCommand), "LearnStackOperation:identity.data_request.create_own_export",
            typeof(LearnStack.Api.Identity.DataRequestAcceptedResponse), 202, 24, new(OperationClass.Must, OperationType.Create, "identity.data_request.create_export", typeof(LearnStack.Modules.Identity.Domain.DataSubjectRequest))),
        new("LearnStack.Api.Identity.OwnDataRequestsController", "CreateErasure", "POST", "identity/me/data-requests", "erasures",
            "CreateOwnDataErasure", typeof(LearnStack.Modules.Identity.Application.Contracts.DataRequests.CreateOwnDataErasureCommand), "LearnStackOperation:identity.data_request.create_own_erasure",
            typeof(LearnStack.Api.Identity.DataErasureAcceptedResponse), 202, 32, new(OperationClass.Must, OperationType.Create, "identity.data_request.create_erasure", typeof(LearnStack.Modules.Identity.Domain.DataSubjectRequest))),
        new("LearnStack.Api.Identity.OwnDataRequestsController", "CreateClosure", "POST", "identity/me/data-requests", "closures",
            "CreateOwnAccountClosure", typeof(LearnStack.Modules.Identity.Application.Contracts.DataRequests.CreateOwnAccountClosureCommand), "LearnStackOperation:identity.data_request.create_own_closure",
            typeof(LearnStack.Api.Identity.AccountClosureAcceptedResponse), 202, 36, new(OperationClass.Must, OperationType.Create, "identity.data_request.create_closure", typeof(LearnStack.Modules.Identity.Domain.DataSubjectRequest))),
        new("LearnStack.Api.Identity.OwnDataRequestsController", "List", "GET", "identity/me/data-requests", null,
            "ListOwnDataRequests", typeof(LearnStack.Modules.Identity.Application.Contracts.DataRequests.ListOwnDataRequestsQuery), "LearnStackOperation:identity.data_request.list_own",
            typeof(LearnStack.Api.Identity.OwnDataRequestPage), 200, null, new()),
        new("LearnStack.Api.Identity.OwnDataRequestsController", "Get", "GET", "identity/me/data-requests", "{id}",
            "GetOwnDataRequest", typeof(LearnStack.Modules.Identity.Application.Contracts.DataRequests.GetOwnDataRequestQuery), "LearnStackOperation:identity.data_request.read_own",
            typeof(LearnStack.Api.Identity.OwnDataRequestResponse), 200, null, new()),
        new("LearnStack.Api.Identity.OwnDataRequestsController", "Cancel", "POST", "identity/me/data-requests", "{id}/cancellations",
            "CancelOwnDataRequest", typeof(LearnStack.Modules.Identity.Application.Contracts.DataRequests.CancelOwnDataRequestCommand), "LearnStackOperation:identity.data_request.cancel_own",
            typeof(LearnStack.Api.Identity.AdministrationVersionReceipt), 200, 26, new(OperationClass.Must, OperationType.Update, "identity.data_request.cancel", typeof(LearnStack.Modules.Identity.Domain.DataSubjectRequest))),
        new("LearnStack.Api.Identity.OwnDataRequestsController", "Revoke", "POST", "identity/me/data-requests", "{id}/artifact/revocations",
            "RevokeOwnDataExport", typeof(LearnStack.Modules.Identity.Application.Contracts.DataRequests.RevokeOwnDataExportCommand), "LearnStackOperation:identity.data_request.revoke_own_export",
            typeof(LearnStack.Api.Identity.AdministrationVersionReceipt), 200, 28, new(OperationClass.Must, OperationType.Delete, "identity.data_export.revoke", typeof(LearnStack.Modules.Identity.Domain.DataExportArtifact))),
        new("LearnStack.Api.Identity.OwnDataExportTicketsController", "MintTicket", "POST", "identity/me/data-requests", "{id}/artifact/tickets",
            "MintOwnDataExportTicket", typeof(LearnStack.Modules.Identity.Application.Contracts.DataRequests.MintOwnDataExportTicketCommand), "LearnStackOperation:identity.data_request.mint_export_ticket",
            typeof(LearnStack.Api.Identity.DataExportTicketResponse), 200, null, new(OperationClass.Must, OperationType.ReadSensitive, "identity.data_export.mint_ticket", typeof(LearnStack.Modules.Identity.Domain.DataExportTicket))),
        new("LearnStack.Api.Identity.OwnDataExportChunksController", "ReadChunk", "POST", "identity/me/data-requests", "{id}/artifact/chunks",
            "ReadOwnDataExportChunk", typeof(LearnStack.Modules.Identity.Application.Contracts.DataRequests.ReadOwnDataExportChunkCommand), "LearnStackOperation:identity.data_request.read_export_chunk",
            typeof(LearnStack.Api.Identity.DataExportChunkResponse), 200, null, new(OperationClass.Must, OperationType.ReadSensitive, "identity.data_export.read_chunk", typeof(LearnStack.Modules.Identity.Domain.DataExportTicket))),
        new("LearnStack.Api.Identity.OwnDataExportChunksController", "ReadChunkBatch", "POST", "identity/me/data-requests", "{id}/artifact/chunk-batches",
            "ReadOwnDataExportChunkBatch", typeof(LearnStack.Modules.Identity.Application.Contracts.DataRequests.ReadOwnDataExportChunkBatchCommand), "LearnStackOperation:identity.data_request.read_export_chunk_batch",
            typeof(LearnStack.Api.Identity.DataExportChunkBatchResponse), 200, null, new(OperationClass.Must, OperationType.ReadSensitive, "identity.data_export.read_chunk", typeof(LearnStack.Modules.Identity.Domain.DataExportTicket))),
        new("LearnStack.Api.Identity.DataRequestsController", "Create", "POST", "identity/data-requests", "exports",
            "CreateDataExportForSubject", typeof(LearnStack.Modules.Identity.Application.Contracts.DataRequests.CreateDataExportForSubjectCommand), "LearnStackOperation:identity.data_request.create_export",
            typeof(LearnStack.Api.Identity.DataRequestAcceptedResponse), 202, 25, new(OperationClass.Must, OperationType.Create, "identity.data_request.create_export", typeof(LearnStack.Modules.Identity.Domain.DataSubjectRequest))),
        new("LearnStack.Api.Identity.DataRequestsController", "CreateErasure", "POST", "identity/data-requests", "erasures",
            "CreateDataErasureForSubject", typeof(LearnStack.Modules.Identity.Application.Contracts.DataRequests.CreateDataErasureForSubjectCommand), "LearnStackOperation:identity.data_request.create_erasure",
            typeof(LearnStack.Api.Identity.DataErasureAcceptedResponse), 202, 33, new(OperationClass.Must, OperationType.Create, "identity.data_request.create_erasure", typeof(LearnStack.Modules.Identity.Domain.DataSubjectRequest))),
        new("LearnStack.Api.Identity.DataRequestsController", "List", "GET", "identity/data-requests", null,
            "ListDataRequests", typeof(LearnStack.Modules.Identity.Application.Contracts.DataRequests.ListDataRequestsQuery), "LearnStackOperation:identity.data_request.list",
            typeof(LearnStack.Api.Identity.DataRequestPage), 200, null, new(OperationClass.Must, OperationType.ReadSensitive, "identity.data_request.list", typeof(LearnStack.Modules.Identity.Domain.DataSubjectRequest))),
        new("LearnStack.Api.Identity.DataRequestsController", "Get", "GET", "identity/data-requests", "{id}",
            "GetDataRequest", typeof(LearnStack.Modules.Identity.Application.Contracts.DataRequests.GetDataRequestQuery), "LearnStackOperation:identity.data_request.read",
            typeof(LearnStack.Api.Identity.DataRequestResponse), 200, null, new(OperationClass.Must, OperationType.ReadSensitive, "identity.data_request.read", typeof(LearnStack.Modules.Identity.Domain.DataSubjectRequest))),
        new("LearnStack.Api.Identity.DataRequestsController", "Cancel", "POST", "identity/data-requests", "{id}/cancellations",
            "CancelDataRequest", typeof(LearnStack.Modules.Identity.Application.Contracts.DataRequests.CancelDataRequestCommand), "LearnStackOperation:identity.data_request.cancel",
            typeof(LearnStack.Api.Identity.AdministrationVersionReceipt), 200, 27, new(OperationClass.Must, OperationType.Update, "identity.data_request.cancel", typeof(LearnStack.Modules.Identity.Domain.DataSubjectRequest))),
        new("LearnStack.Api.Identity.DataRequestsController", "Revoke", "POST", "identity/data-requests", "{id}/artifact/revocations",
            "RevokeDataExport", typeof(LearnStack.Modules.Identity.Application.Contracts.DataRequests.RevokeDataExportCommand), "LearnStackOperation:identity.data_request.revoke_export",
            typeof(LearnStack.Api.Identity.AdministrationVersionReceipt), 200, 29, new(OperationClass.Must, OperationType.Delete, "identity.data_export.revoke", typeof(LearnStack.Modules.Identity.Domain.DataExportArtifact))),
        // ADR-0106 § 9: the retained own-scope native entry; every action sends the source's captured request.
        new("LearnStack.Api.Identity.DataRequestEntryController", "Scopes", "GET", "identity/data-request-entry", "scopes",
            "ListRetainedDataRequestScopes", typeof(LearnStack.Modules.Identity.Application.Contracts.DataRequests.ListRetainedDataRequestScopesQuery), "LearnStackOperation:identity.data_request.list_retained_scopes",
            typeof(LearnStack.Api.Identity.RetainedDataRequestScopePageResponse), 200, null, new()),
        new("LearnStack.Api.Identity.DataRequestEntryController", "ScopeLabel", "GET", "identity/data-request-entry", "scope-label",
            "ReadRetainedDataRequestScopeLabel", typeof(LearnStack.Modules.Identity.Application.Contracts.DataRequests.ReadRetainedDataRequestScopeLabelQuery), "LearnStackOperation:identity.data_request.read_retained_scope_label",
            typeof(LearnStack.Api.Identity.RetainedDataRequestScopeLabelResponse), 200, null, new(OperationClass.Must, OperationType.ReadSensitive, "identity.data_request.read_scope_label", typeof(LearnStack.Modules.Identity.Domain.DataSubjectRequest))),
        new("LearnStack.Api.Identity.DataRequestEntryController", "Requests", "GET", "identity/data-request-entry", "requests",
            "ListRetainedDataRequests", typeof(LearnStack.Modules.Identity.Application.Contracts.DataRequests.ListRetainedDataRequestsQuery), "LearnStackOperation:identity.data_request.list_retained",
            typeof(LearnStack.Api.Identity.OwnDataRequestPage), 200, null, new()),
        new("LearnStack.Api.Identity.DataRequestEntryController", "CreateExport", "POST", "identity/data-request-entry", "exports",
            "CreateRetainedDataExport", typeof(LearnStack.Modules.Identity.Application.Contracts.DataRequests.CreateRetainedDataExportCommand), "LearnStackOperation:identity.data_request.create_retained_export",
            typeof(LearnStack.Api.Identity.DataRequestAcceptedResponse), 202, 30, new(OperationClass.Must, OperationType.Create, "identity.data_request.create_export", typeof(LearnStack.Modules.Identity.Domain.DataSubjectRequest))),
        new("LearnStack.Api.Identity.DataRequestEntryController", "CreateErasure", "POST", "identity/data-request-entry", "erasures",
            "CreateRetainedDataErasure", typeof(LearnStack.Modules.Identity.Application.Contracts.DataRequests.CreateRetainedDataErasureCommand), "LearnStackOperation:identity.data_request.create_retained_erasure",
            typeof(LearnStack.Api.Identity.DataErasureAcceptedResponse), 202, 34, new(OperationClass.Must, OperationType.Create, "identity.data_request.create_erasure", typeof(LearnStack.Modules.Identity.Domain.DataSubjectRequest))),
        new("LearnStack.Api.Identity.DataRequestEntryController", "CreateClosure", "POST", "identity/data-request-entry", "closures",
            "CreateRetainedAccountClosure", typeof(LearnStack.Modules.Identity.Application.Contracts.DataRequests.CreateRetainedAccountClosureCommand), "LearnStackOperation:identity.data_request.create_retained_closure",
            typeof(LearnStack.Api.Identity.AccountClosureAcceptedResponse), 202, 37, new(OperationClass.Must, OperationType.Create, "identity.data_request.create_closure", typeof(LearnStack.Modules.Identity.Domain.DataSubjectRequest))),
        new("LearnStack.Api.Identity.DataRequestEntryController", "Cancel", "POST", "identity/data-request-entry", "cancellations",
            "CancelRetainedDataRequest", typeof(LearnStack.Modules.Identity.Application.Contracts.DataRequests.CancelRetainedDataRequestCommand), "LearnStackOperation:identity.data_request.cancel_retained",
            typeof(LearnStack.Api.Identity.AdministrationVersionReceipt), 200, 31, new(OperationClass.Must, OperationType.Update, "identity.data_request.cancel", typeof(LearnStack.Modules.Identity.Domain.DataSubjectRequest))),
        new("LearnStack.Api.Identity.DataRequestEntryController", "RevokeExport", "POST", "identity/data-request-entry", "revocations",
            "RevokeRetainedDataExport", typeof(LearnStack.Modules.Identity.Application.Contracts.DataRequests.RevokeRetainedDataExportCommand), "LearnStackOperation:identity.data_request.revoke_retained_export",
            typeof(LearnStack.Api.Identity.AdministrationVersionReceipt), 200, 35, new(OperationClass.Must, OperationType.Delete, "identity.data_export.revoke", typeof(LearnStack.Modules.Identity.Domain.DataExportArtifact))),
        new("LearnStack.Api.Identity.DataRequestEntryController", "MintTicket", "POST", "identity/data-request-entry", "tickets",
            "MintRetainedDataExportTicket", typeof(LearnStack.Modules.Identity.Application.Contracts.DataRequests.MintRetainedDataExportTicketCommand), "LearnStackOperation:identity.data_request.mint_retained_export_ticket",
            typeof(LearnStack.Api.Identity.DataExportTicketResponse), 200, null, new(OperationClass.Must, OperationType.ReadSensitive, "identity.data_export.mint_ticket", typeof(LearnStack.Modules.Identity.Domain.DataExportTicket))),
        new("LearnStack.Api.Identity.DataRequestEntryController", "ReadChunk", "POST", "identity/data-request-entry", "chunks",
            "ReadRetainedDataExportChunk", typeof(LearnStack.Modules.Identity.Application.Contracts.DataRequests.ReadRetainedDataExportChunkCommand), "LearnStackOperation:identity.data_request.read_retained_export_chunk",
            typeof(LearnStack.Api.Identity.DataExportChunkResponse), 200, null, new(OperationClass.Must, OperationType.ReadSensitive, "identity.data_export.read_chunk", typeof(LearnStack.Modules.Identity.Domain.DataExportTicket))),
        new("LearnStack.Api.Identity.DataRequestEntryController", "ReadChunkBatch", "POST", "identity/data-request-entry", "chunk-batches",
            "ReadRetainedDataExportChunkBatch", typeof(LearnStack.Modules.Identity.Application.Contracts.DataRequests.ReadRetainedDataExportChunkBatchCommand), "LearnStackOperation:identity.data_request.read_retained_export_chunk_batch",
            typeof(LearnStack.Api.Identity.DataExportChunkBatchResponse), 200, null, new(OperationClass.Must, OperationType.ReadSensitive, "identity.data_export.read_chunk", typeof(LearnStack.Modules.Identity.Domain.DataExportTicket))),
        // ADR-0099: the protected federation operations hand off to the one runner, without Idempotency-Key.
        new("LearnStack.Api.Identity.FederationController", "Get", "GET", "identity/federation", null,
            "GetFederationConnection", typeof(LearnStack.Modules.Identity.Application.Contracts.Federation.GetFederationConnectionQuery), "LearnStackOperation:identity.federation.read",
            typeof(LearnStack.Api.Identity.FederationConnectionResponse), 200, null, new()),
        new("LearnStack.Api.Identity.FederationController", "Configure", "PUT", "identity/federation", "configuration",
            "ConfigureFederation", typeof(LearnStack.Modules.Identity.Application.Contracts.Federation.BeginConfigureFederationCommand), "LearnStackOperation:identity.federation.configure",
            typeof(LearnStack.Api.Identity.FederationOperationResponse), 200, null, new(OperationClass.Must, OperationType.SecurityEvent, "identity.federation.configure", typeof(LearnStack.Modules.Identity.Domain.FederationConnection))),
        new("LearnStack.Api.Identity.FederationController", "RotateSecret", "POST", "identity/federation", "secret-rotations",
            "RotateFederationSecret", typeof(LearnStack.Modules.Identity.Application.Contracts.Federation.BeginRotateFederationSecretCommand), "LearnStackOperation:identity.federation.rotate_secret",
            typeof(LearnStack.Api.Identity.FederationOperationResponse), 200, null, new(OperationClass.Must, OperationType.SecurityEvent, "identity.federation.rotate_secret", typeof(LearnStack.Modules.Identity.Domain.FederationConnection))),
        new("LearnStack.Api.Identity.FederationController", "Rename", "PUT", "identity/federation", "display-name",
            "RenameFederation", typeof(LearnStack.Modules.Identity.Application.Contracts.Federation.BeginRenameFederationCommand), "LearnStackOperation:identity.federation.rename",
            typeof(LearnStack.Api.Identity.FederationOperationResponse), 200, null, new(OperationClass.Must, OperationType.SecurityEvent, "identity.federation.rename", typeof(LearnStack.Modules.Identity.Domain.FederationConnection))),
        new("LearnStack.Api.Identity.FederationController", "StartTest", "POST", "identity/federation", "test-starts",
            "StartFederationTest", typeof(LearnStack.Modules.Identity.Application.Contracts.Federation.BeginFederationTestStartCommand), "LearnStackOperation:identity.federation.test_start",
            typeof(LearnStack.Api.Identity.FederationOperationResponse), 200, null, new(OperationClass.Must, OperationType.SecurityEvent, "identity.federation.test_start", typeof(LearnStack.Modules.Identity.Domain.FederationConnection))),
        new("LearnStack.Api.Identity.FederationController", "RecordTestResult", "POST", "identity/federation", "test-results",
            "RecordFederationTestResult", typeof(LearnStack.Modules.Identity.Application.Contracts.Federation.RecordFederationTestResultCommand), "LearnStackOperation:identity.federation.test_record",
            typeof(LearnStack.Api.Identity.FederationOperationResponse), 200, null, new(OperationClass.Must, OperationType.SecurityEvent, "identity.federation.test_record", typeof(LearnStack.Modules.Identity.Domain.FederationConnection))),
        new("LearnStack.Api.Identity.FederationController", "Activate", "POST", "identity/federation", "activation",
            "ActivateFederation", typeof(LearnStack.Modules.Identity.Application.Contracts.Federation.ActivateFederationCommand), "LearnStackOperation:identity.federation.activate",
            typeof(LearnStack.Api.Identity.FederationOperationResponse), 200, null, new(OperationClass.Must, OperationType.SecurityEvent, "identity.federation.activate", typeof(LearnStack.Modules.Identity.Domain.FederationConnection))),
        new("LearnStack.Api.Identity.FederationController", "Disable", "POST", "identity/federation", "disablement",
            "DisableFederation", typeof(LearnStack.Modules.Identity.Application.Contracts.Federation.BeginDisableFederationCommand), "LearnStackOperation:identity.federation.disable",
            typeof(LearnStack.Api.Identity.FederationOperationResponse), 200, null, new(OperationClass.Must, OperationType.SecurityEvent, "identity.federation.disable", typeof(LearnStack.Modules.Identity.Domain.FederationConnection))),
        new("LearnStack.Api.Identity.FederationController", "Enable", "POST", "identity/federation", "enablement",
            "EnableFederation", typeof(LearnStack.Modules.Identity.Application.Contracts.Federation.EnableFederationCommand), "LearnStackOperation:identity.federation.enable",
            typeof(LearnStack.Api.Identity.FederationOperationResponse), 200, null, new(OperationClass.Must, OperationType.SecurityEvent, "identity.federation.enable", typeof(LearnStack.Modules.Identity.Domain.FederationConnection))),
        new("LearnStack.Api.Identity.FederationController", "Delete", "POST", "identity/federation", "deletion",
            "DeleteFederation", typeof(LearnStack.Modules.Identity.Application.Contracts.Federation.BeginDeleteFederationCommand), "LearnStackOperation:identity.federation.delete",
            typeof(LearnStack.Api.Identity.FederationOperationResponse), 200, null, new(OperationClass.Must, OperationType.SecurityEvent, "identity.federation.delete", typeof(LearnStack.Modules.Identity.Domain.FederationConnection))),
        new("LearnStack.Api.Identity.FederationController", "Resume", "POST", "identity/federation", "resumption",
            "ResumeFederationOperation", typeof(LearnStack.Modules.Identity.Application.Contracts.Federation.ResumeFederationOperationCommand), "LearnStackOperation:identity.federation.resume",
            typeof(LearnStack.Api.Identity.FederationOperationResponse), 200, null, new(OperationClass.Must, OperationType.SecurityEvent, "identity.federation.resume", typeof(LearnStack.Modules.Identity.Domain.FederationConnection))),
    ];

    // These are mapping call sites, not a path-wide exception. A second health
    // mapping, even with the identical literal or inside a helper, is extra surface.
    private static readonly string[] InfrastructureMappings =
    [
        "Program.<Main>$ -> Microsoft.AspNetCore.Builder.EndpointRouteBuilderExtensions.MapGet",
        "Program.<Main>$ -> Microsoft.AspNetCore.Builder.ControllerEndpointRouteBuilderExtensions.MapControllers",
        Versioning + ".MapLearnStackOpenApi -> Microsoft.AspNetCore.Builder.OpenApiEndpointRouteBuilderExtensions.MapOpenApi",
        Versioning + ".MapLearnStackOpenApi -> Scalar.AspNetCore.ScalarEndpointRouteBuilderExtensions.MapScalarApiReference"
    ];

    /// <summary><see href="../../../docs/decisions/0064-tenant-api-authentication-boundary.md">ADR-0064</see> § Closed authenticated read.</summary>
    [Fact]
    public void Authenticated_Http_Surface_Is_Enumerated_And_ReadOnly() => WithProduction((modules, facts) =>
    {
        var errors = Violations(modules, facts);
        errors.Should().BeEmpty(
            "Fix: retain the exact ADR-0064/0076 reads and ADR-0078/0079 finite entry/administration union; all findings: {0}", string.Join("\n", errors));
        // The totals Standard 21 publishes for this rule; Violations binds the production surface to this literal census.
        Endpoints.Should().HaveCount(100, "the census closes the surface at 100 MVC actions");
        Endpoints.Select(endpoint => endpoint.Request).Distinct().Should().HaveCount(95,
            "Standard 21 publishes 95 distinct IRequest roots for the 100 actions");
    });

    /// <summary><see href="../../../docs/decisions/0064-tenant-api-authentication-boundary.md">ADR-0064</see>'s controls mutate the same production route census.</summary>
    [Fact]
    public void Authenticated_http_census_detects_extra_routes_mutations_and_missing_subjects() => WithProduction((modules, facts) =>
    {
        Violations(modules, facts).Should().BeEmpty("the unmodified production census is the clean control");
        Violations(modules.Where(module => module.Assembly.Name.Name != "LearnStack.Api").ToArray(), facts)
            .Should().Contain(error => error.StartsWith("Scan every production assembly", StringComparison.Ordinal),
                "removing the production HTTP assembly must not produce a vacuous pass");
        Violations(modules, facts, _ => false).Should().Contain(error => error.StartsWith("Missing production controller:", StringComparison.Ordinal),
            "a weakened controller classifier loses required real roots");
        Violations(modules, facts, mappingPredicate: _ => false).Should().Contain(error => error.StartsWith("Require exactly one infrastructure mapping:", StringComparison.Ordinal),
            "a weakened map classifier loses real infrastructure mappings");

        var api = modules.Single(module => module.Assembly.Name.Name == "LearnStack.Api");
        var map = Types(modules).ToDictionary(Key, StringComparer.Ordinal);
        AssertPublicAuthorizationControls(map);
        AssertProtectedPolicyControls(map);
        AssertAnonymousMetadataControls(map);
        AssertAttachedMetadataControls(map);
        AssertFiniteMetadataControls(modules, facts);
        AssertEndpointConventionControls(api);
        AssertGlobalFilterControls(map);
        AssertFilterProviderControls(map);
        var account = api.GetType(Account);
        var action = account.Methods.Single(method => method.Name == "GetSite");
        AuthenticationMetadata.WithCompiledRole(api, metadata =>
        {
            action.CustomAttributes.Add(metadata);
            try
            {
                Dirty("Unexpected authorization metadata:", "a derived role attribute changes the actual AccountSite authorization policy");
                Action blinded = () => Violations(modules, facts, authorizationPredicate: type => type.FullName == typeof(AuthorizeAttribute).FullName)
                    .Should().Contain(error => error.StartsWith("Unexpected authorization metadata:", StringComparison.Ordinal),
                        "concrete-only metadata matching must fail this same compiled control");
                blinded.Should().Throw<Xunit.Sdk.XunitException>();
            }
            finally { action.CustomAttributes.Remove(metadata); }
        });
        var route = account.CustomAttributes.Single(attribute => attribute.AttributeType.FullName == Route);
        var resource = route.ConstructorArguments[0];
        route.ConstructorArguments[0] = new CustomAttributeArgument(api.TypeSystem.String, "account-extra");
        Dirty("Unexpected method/route/operation:", "a changed resource route is outside the exact account/site contract");
        route.ConstructorArguments[0] = resource;

        var http = action.CustomAttributes.Single(attribute => attribute.AttributeType.FullName == typeof(HttpGetAttribute).FullName);
        action.CustomAttributes.Remove(http);
        action.CustomAttributes.Add(Attribute(api, typeof(HttpPostAttribute), "site"));
        Dirty("Unexpected method/route/operation:", "a mutation verb cannot inherit AccountSite's approval");
        action.CustomAttributes.RemoveAt(action.CustomAttributes.Count - 1);
        action.CustomAttributes.Add(http);

        var anonymous = Attribute(api, typeof(AllowAnonymousAttribute));
        action.CustomAttributes.Add(anonymous);
        Dirty("Unexpected authorization metadata:", "action metadata must not bypass AccountSite's explicit authorization");
        action.CustomAttributes.Remove(anonymous);

        account.Methods.Remove(action);
        Dirty("Missing production action:", "an approved action missing from the production census is a failure");
        account.Methods.Add(action);

        var extraAction = new MethodDefinition("UndeclaredRead", MethodAttributes.Public, api.TypeSystem.Void);
        account.Methods.Add(extraAction);
        Dirty("Unapproved or overloaded action:", "MVC treats an undecorated public instance method as an action too");
        account.Methods.Remove(extraAction);

        foreach (var owner in modules.Where(module => module.Assembly.Name.Name is
                     "LearnStack.Api" or "LearnStack.Modules.Education.Application.Contracts" or "LearnStack.Infrastructure"))
        {
            var extra = new TypeDefinition("SurfaceProbe", "ExtraController", TypeAttributes.Public | TypeAttributes.Sealed,
                owner.ImportReference(typeof(ControllerBase)));
            owner.Types.Add(extra);
            Dirty("Unapproved production controller:", "controller discovery must cover every production assembly: " + owner.Name);
            owner.Types.Remove(extra);
        }

        var sendBody = ActionBodies(account, "GetSite").Single(method => method.Body.Instructions.Any(instruction =>
            instruction.Operand is MethodReference target && target.DeclaringType.FullName == typeof(ISender).FullName && target.Name == "Send"));
        var construction = sendBody.Body.Instructions.Single(instruction => instruction.OpCode == OpCodes.Newobj
            && instruction.Operand is MethodReference target && target.DeclaringType.FullName == typeof(GetAccountSiteQuery).FullName);
        var originalConstructor = construction.Operand;
        construction.Operand = api.ImportReference(typeof(GetPublicSiteQuery).GetConstructors().Single());
        Dirty("Construct exactly ", "another approved public request cannot replace the exact authenticated request");
        var contracts = modules.Single(module => module.Assembly.Name.Name == typeof(GetAccountSiteQuery).Assembly.GetName().Name);
        var unregistered = new TypeDefinition("SurfaceProbe", "UnregisteredQuery", TypeAttributes.Public | TypeAttributes.Sealed,
            contracts.TypeSystem.Object);
        unregistered.Interfaces.Add(new InterfaceImplementation(contracts.ImportReference(typeof(IRequest<string>))));
        var constructor = new MethodDefinition(".ctor", MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName,
            contracts.TypeSystem.Void);
        unregistered.Methods.Add(constructor);
        contracts.Types.Add(unregistered);
        construction.Operand = api.ImportReference(constructor);
        Dirty("Construct exactly ", "a planted unregistered production request cannot enter the HTTP pipeline");
        construction.Operand = originalConstructor;
        contracts.Types.Remove(unregistered);

        var maps = MappingSites(modules).ToArray();
        EndpointCompositionControls.Plant(api, (prefix, because) => Dirty(prefix, because));
        EndpointCompositionControls.PlantMetadata(api, (owner, because) => Violations(modules, facts).Should().Contain(error =>
            error.StartsWith("Unapproved endpoint mapping:", StringComparison.Ordinal)
            && error.Contains(owner, StringComparison.Ordinal), because));
        var health = maps.Single(site => site.Target.Name == "MapGet");
        var duplicate = Instruction.Create(OpCodes.Call, health.Target);
        health.Owner.Body.Instructions.Add(duplicate);
        Dirty("Require exactly one infrastructure mapping:", "a second MapGet cannot borrow the same /healthz exception");
        health.Owner.Body.Instructions.Remove(duplicate);
        var helper = new MethodDefinition("HiddenHealthAlias", MethodAttributes.Private | MethodAttributes.Static, api.TypeSystem.Void);
        account.Methods.Add(helper);
        helper.Body.Instructions.Add(Instruction.Create(OpCodes.Ldstr, "/healthz"));
        helper.Body.Instructions.Add(duplicate);
        Dirty("Unapproved endpoint mapping:", "the infrastructure exclusion belongs to its exact production owner, not a path string");
        account.Methods.Remove(helper);

        var callback = health.Owner.Body.Instructions.TakeWhile(instruction => instruction != health.Instruction)
            .Where(instruction => instruction.OpCode == OpCodes.Ldftn).Select(instruction => (MethodReference)instruction.Operand).Last();
        var callbackBody = Types(modules).Single(type => Key(type) == Key(callback.DeclaringType)).Methods
            .Single(method => method.FullName == callback.FullName);
        foreach (var opcode in new[] { OpCodes.Ldsfld, OpCodes.Ldfld, OpCodes.Ldsflda, OpCodes.Ldflda })
        {
            var field = new FieldDefinition("HiddenHealthData", FieldAttributes.Private | FieldAttributes.Static, api.TypeSystem.String);
            callbackBody.DeclaringType.Fields.Add(field);
            var read = Instruction.Create(opcode, field);
            callbackBody.Body.Instructions.Add(read);
            Dirty("Unexpected infrastructure path/handler/signature:", "the data-free health callback cannot read hidden fields: " + opcode.Name);
            callbackBody.Body.Instructions.Remove(read);
            callbackBody.DeclaringType.Fields.Remove(field);
        }

        foreach (var mapping in maps.Where(site => site.Target.Name is "MapGet" or "MapOpenApi" or "MapScalarApiReference"))
        {
            var literal = mapping.Owner.Body.Instructions.TakeWhile(instruction => instruction != mapping.Instruction)
                .Last(instruction => instruction.OpCode == OpCodes.Ldstr);
            var original = literal.Operand;
            literal.Operand = "/extra-infrastructure";
            Dirty("Unexpected infrastructure path/handler/signature:", "an approved mapping cannot serve a different infrastructure path: " + mapping.Target.Name);
            literal.Operand = original;
        }

        Violations(modules, facts).Should().BeEmpty("restoring the actual production metadata restores the clean verdict");
        void Dirty(string prefix, string because) => Violations(modules, facts).Should()
            .Contain(error => error.StartsWith(prefix, StringComparison.Ordinal), because);
    });

    /// <summary><see href="../../../docs/decisions/0064-tenant-api-authentication-boundary.md">ADR-0064</see>'s controls plant capabilities in real production roots.</summary>
    [Fact]
    public void Authenticated_http_census_follows_production_helpers_and_nested_dispatch() => WithProduction((modules, facts) =>
    {
        var map = Types(modules).ToDictionary(Key, StringComparer.Ordinal);
        var account = map.Values.Single(type => type.FullName == Account);
        var handlers = HandlerRoots(map).ToArray();
        handlers.Should().HaveCount(74, "all finite HTTP requests have real production handlers; the seven invitation operations and three policy operations share two additional handler classes, the federation commands share one handler class beside its two query handlers, and each of the twenty-seven data-request operations (sixteen live, eleven retained-entry) has its own thin handler");
        Violations(modules, facts).Should().BeEmpty();
        AssertPolicyMetadataControls(modules, facts);
        AssertControllerMetadataControls(modules, facts);

        var consentController = map["LearnStack.Api:LearnStack.Api.Tenancy.ConsentSubjectController"];
        var statusMap = map["LearnStack.Api:LearnStack.Api.Common.HttpStatusMap"];
        var problemFactory = map["LearnStack.Api:LearnStack.Api.Common.ProblemDetailsFactory"];
        var exceptionType = map["LearnStack.SharedKernel:LearnStack.SharedKernel.Errors.LearnStackException"];
        foreach (var owner in new[] { statusMap, problemFactory })
        {
            var exceptionField = new FieldDefinition("ExceptionCollaboratorControl", FieldAttributes.Private, owner.Module.ImportReference(exceptionType));
            owner.Fields.Add(exceptionField);
            try { HttpBypasses(consentController, map).Should().NotBeEmpty("an acquired exception collaborator must still expand its implementations"); }
            finally { owner.Fields.Remove(exceptionField); }
            var instructions = Il.Methods(owner).Where(pair => pair.Definition.HasBody)
                .SelectMany(pair => pair.Definition.Body.Instructions).ToArray();
            var test = instructions.Single(instruction => instruction.OpCode == OpCodes.Isinst
                && instruction.Operand is TypeReference type && Key(type) == Key(exceptionType));
            var originalOpcode = test.OpCode;
            test.OpCode = OpCodes.Ldtoken;
            try { HttpBypasses(consentController, map).Should().NotBeEmpty("the bounded exception observation cannot become another executable reference"); }
            finally { test.OpCode = originalOpcode; }
            var getters = instructions.Where(instruction => instruction.Operand is MethodReference target
                && Key(target.DeclaringType) == Key(exceptionType) && target.Name == "get_Error").ToArray();
            getters.Should().HaveCount(owner == statusMap ? 1 : 4);
            foreach (var getter in getters)
            {
                var originalGetterOpcode = getter.OpCode;
                getter.OpCode = OpCodes.Ldvirtftn;
                try { HttpBypasses(consentController, map).Should().NotBeEmpty("the fixed Error read cannot become an executable alias"); }
                finally { getter.OpCode = originalGetterOpcode; }
            }
            var method = owner.Methods.Single(item => item.Name == "For" && item.Parameters.Count == (owner == statusMap ? 1 : 2)
                && item.Parameters[0].ParameterType.FullName == "System.Exception");
            var constructor = exceptionType.Methods.Single(item => item.IsConstructor && !item.IsStatic);
            var allocation = Instruction.Create(OpCodes.Newobj, owner.Module.ImportReference(constructor));
            method.Body.Instructions.Add(allocation);
            try { HttpBypasses(consentController, map).Should().NotBeEmpty("an exception constructor is not a read-only observation"); }
            finally { method.Body.Instructions.Remove(allocation); }
        }
        var selfCollaborator = new FieldDefinition("SelfCollaboratorControl", FieldAttributes.Private, exceptionType);
        exceptionType.Fields.Add(selfCollaborator);
        try { HttpBypasses(consentController, map).Should().NotBeEmpty("an explicit abstract self collaborator must expand its concrete implementations"); }
        finally { exceptionType.Fields.Remove(selfCollaborator); }

        var publicSite = map.Values.Single(type => type.FullName == PublicSite);
        PublicSurfaceTests.PersistenceOffenders([publicSite], map).Should().BeEmpty(
            "a shared abstract controller base does not acquire the sibling AccountController");
        var collaborator = new FieldDefinition("AbstractCollaborator", FieldAttributes.Private, publicSite.BaseType);
        publicSite.Fields.Add(collaborator);
        PublicSurfaceTests.PersistenceOffenders([publicSite], map).Should().NotBeEmpty(
            "explicit injection of that same abstract base must still discover its concrete capabilities");
        publicSite.Fields.Remove(collaborator);

        TypeDefinition activeRoot = account;
        foreach (var owner in new[] { account }.Concat(handlers))
        {
            activeRoot = owner;
            foreach (var helperModule in modules.Where(module => module.Assembly.Name.Name is
                         "LearnStack.Modules.Education.Application.Contracts" or "LearnStack.Infrastructure"))
            {
                var helper = new TypeDefinition("SurfaceProbe", "ReadHelper", TypeAttributes.Public | TypeAttributes.Sealed,
                    helperModule.TypeSystem.Object);
                helperModule.Types.Add(helper);
                map.Add(Key(helper), helper);
                var edge = new FieldDefinition("ReadHelper", FieldAttributes.Private, owner.Module.ImportReference(helper));
                owner.Fields.Add(edge);
                CurrentRootOffenders().Should().BeEmpty("a data-free production helper is a clean control");

                var dispatch = new FieldDefinition("Sender", FieldAttributes.Private, helperModule.ImportReference(typeof(ISender)));
                helper.Fields.Add(dispatch);
                Dirty(owner == account ? "HTTP persistence/handler/helper bypass:" : "Nested HTTP dispatch/helper handler:", "a hidden nested sender must be followed from " + owner.FullName + " into " + helperModule.Name);
                helper.Fields.Remove(dispatch);

                if (owner == account)
                {
                    PublicSurfaceTests.Dispatches(account, "GetSite", typeof(GetAccountSiteQuery).FullName).Should().BeTrue(
                        "the independent transitive guard checks helpers after a clean direct request construction");
                    helper.Fields.Add(new FieldDefinition("Database", FieldAttributes.Private,
                        helperModule.ImportReference(typeof(Npgsql.NpgsqlDataSource))));
                    Dirty("HTTP persistence/handler/helper bypass:", "controller helpers cannot acquire persistence before or after a sanctioned direct Send");
                    helper.Fields.Clear();
                }

                owner.Fields.Remove(edge);
                map.Remove(Key(helper));
                helperModule.Types.Remove(helper);
            }
        }

        var body = ActionBodies(account, "GetSite").Single(method => method.Body.Instructions.Any(instruction =>
            instruction.Operand is MethodReference target && target.DeclaringType.FullName == typeof(ISender).FullName && target.Name == "Send"));
        var send = body.Body.Instructions.Select(instruction => instruction.Operand).OfType<MethodReference>()
            .Single(target => target.DeclaringType.FullName == typeof(ISender).FullName && target.Name == "Send");
        foreach (var owner in handlers)
            foreach (var method in owner.Methods.Where(candidate => candidate.Name == "Handle" && candidate.HasBody))
            {
                activeRoot = owner;
                var planted = Instruction.Create(OpCodes.Callvirt, owner.Module.ImportReference(send));
                method.Body.Instructions.Add(planted);
                Dirty("Nested HTTP dispatch/helper handler:", "nested dispatch in each actual request handler is outside the exact HTTP request set: " + method.FullName);
                method.Body.Instructions.Remove(planted);
            }

        // Each approved handler is a root, not a collaborator another root may
        // call directly. Exercise interface and concrete signatures, locals and
        // actual Handle operands independently of the ISender controls above.
        foreach (var owner in handlers)
        {
            activeRoot = owner;
            var target = handlers.Single(candidate => Handles(candidate, typeof(GetAccountSiteQuery).FullName!));
            foreach (var capability in new TypeReference[]
                     { owner.Module.ImportReference(target.Interfaces.Single().InterfaceType), owner.Module.ImportReference(target) })
            {
                var field = new FieldDefinition("DirectHandler", FieldAttributes.Private, capability);
                owner.Fields.Add(field);
                Dirty("Nested HTTP dispatch/helper handler:", "direct handler injection must not bypass the pipeline: " + capability.FullName);
                owner.Fields.Remove(field);

                var constructor = owner.Methods.Single(method => method.IsConstructor && !method.IsStatic);
                var parameter = new ParameterDefinition("directHandler", ParameterAttributes.None, capability);
                constructor.Parameters.Add(parameter);
                Dirty("Nested HTTP dispatch/helper handler:", "constructor-only handler injection remains a dispatch capability");
                constructor.Parameters.Remove(parameter);

                foreach (var method in owner.Methods.Where(candidate => candidate.Name == "Handle" && candidate.HasBody))
                {
                    var local = new VariableDefinition(capability);
                    method.Body.Variables.Add(local);
                    Dirty("Nested HTTP dispatch/helper handler:", "each request handler's local must not evade the field/constructor census: " + method.FullName);
                    method.Body.Variables.Remove(local);

                    var handle = new MethodReference("Handle", target.Methods.Single(candidate => candidate.Name == "Handle"
                        && candidate.Parameters.Count == 2 && candidate.Parameters[0].ParameterType.FullName == typeof(GetAccountSiteQuery).FullName).ReturnType, capability)
                    { HasThis = true };
                    var direct = Instruction.Create(OpCodes.Callvirt, handle);
                    method.Body.Instructions.Add(direct);
                    Dirty("Nested HTTP dispatch/helper handler:", "direct interface/concrete Handle calls must be rejected in each request overload: " + method.FullName);
                    method.Body.Instructions.Remove(direct);
                }
            }
        }

        activeRoot = account;
        var nested = new TypeDefinition("", "NestedReadHelper", TypeAttributes.NestedPrivate | TypeAttributes.Sealed, account.Module.TypeSystem.Object);
        account.NestedTypes.Add(nested);
        map.Add(Key(nested), nested);
        var nestedEdge = new FieldDefinition("NestedHelper", FieldAttributes.Private, nested);
        account.Fields.Add(nestedEdge);
        CurrentRootOffenders().Should().BeEmpty("an ordinary nested data-free helper is legal");
        nested.Fields.Add(new FieldDefinition("Sender", FieldAttributes.Private, account.Module.ImportReference(typeof(ISender))));
        Dirty("HTTP persistence/handler/helper bypass:", "non-generated nested helpers must not fall outside the transitive scan");
        account.Fields.Remove(nestedEdge);
        map.Remove(Key(nested));
        account.NestedTypes.Remove(nested);
        AssertNestedDispatchQueueControls();
        AssertRootDispatchControls(map);
        AssertGeneratedHandlerFieldControls(handlers, map);
        AssertInheritedHandlerControls(handlers, map);
        AssertProtectedAdministrationControls(modules, facts);
        Violations(modules, facts).Should().BeEmpty("all planted production capabilities have been removed");

        // Each mutation targets this actual root; invoke the same production
        // predicate without rescanning all 32 independent handler classes for every probe.
        // Full union checks still bracket the complete mutation sequence.
        IEnumerable<string> CurrentRootOffenders() => activeRoot == account
            ? HttpBypasses(account, map) : NestedDispatchOffenders([activeRoot], map);
        void Dirty(string prefix, string because) => CurrentRootOffenders().Should()
            .Contain(error => error.StartsWith(prefix, StringComparison.Ordinal), because);
    });

    private static SortedSet<string> Violations(ModuleDefinition[] modules, CensusFacts facts,
        Func<TypeDefinition, bool>? controllerPredicate = null, Func<MethodReference, bool>? mappingPredicate = null,
        Func<TypeReference, bool>? authorizationPredicate = null)
    {
        var errors = new SortedSet<string>(StringComparer.Ordinal);
        if (!modules.Select(module => module.Assembly.Name.Name).Order(StringComparer.Ordinal)
                .SequenceEqual(facts.AssemblyNames, StringComparer.Ordinal))
            errors.Add("Scan every production assembly from backend/src; do not filter the HTTP/helper census.");
        var map = Types(modules).ToDictionary(Key, StringComparer.Ordinal);
        var controllers = map.Values.Where(controllerPredicate ?? (type => IsController(type, map))).ToArray();
        var approved = Endpoints.Select(endpoint => endpoint.Controller).Distinct(StringComparer.Ordinal).ToArray();
        foreach (var name in approved.Except(controllers.Select(type => type.FullName), StringComparer.Ordinal))
            errors.Add("Missing production controller: " + name);
        foreach (var type in controllers)
        {
            var expected = Endpoints.Where(endpoint => endpoint.Controller == type.FullName).ToArray();
            if (expected.Length == 0) errors.Add("Unapproved production controller: " + type.FullName);
            var actions = ControllerMethods(type, map).Where(IsAction).ToArray();
            foreach (var name in expected.Select(endpoint => endpoint.Action).Except(actions.Select(method => method.Name), StringComparer.Ordinal))
                errors.Add("Missing production action: " + type.FullName + "." + name);
            foreach (var action in actions)
            {
                var entry = expected.SingleOrDefault(endpoint => endpoint.Action == action.Name);
                if (entry is null || actions.Count(candidate => candidate.Name == action.Name) != 1)
                {
                    errors.Add("Unapproved or overloaded action: " + type.FullName + "." + action.Name);
                    continue;
                }
                var resource = type.CustomAttributes.Where(attribute => attribute.AttributeType.FullName == Route).ToArray();
                var selectors = action.CustomAttributes.Where(attribute => IsRouteAttribute(attribute.AttributeType, map)).ToArray();
                if (resource.Length != 1 || StringArgument(resource[0]) != entry.Resource
                    || selectors.Length != 1
                    || selectors[0].AttributeType.FullName != "Microsoft.AspNetCore.Mvc.Http" + (entry.Verb switch
                    { "GET" => "Get", "HEAD" => "Head", "POST" => "Post", "PUT" => "Put", "PATCH" => "Patch", _ => "Unapproved" }) + "Attribute"
                    || StringArgument(selectors[0]) != entry.Suffix
                    || selectors[0].Properties.SingleOrDefault(property => property.Name == "Name").Argument.Value as string != entry.Operation)
                    errors.Add("Unexpected method/route/operation: " + type.FullName + "." + action.Name);
                if (Attributes(type, map).Concat(action.CustomAttributes).Any(attribute => attribute.AttributeType.FullName == "LearnStack.Api.Versioning.ApiVersionAttribute"
                        && attribute.ConstructorArguments[0].Value is not 1))
                    errors.Add("HTTP ceiling permits only the existing /api/v1 major: " + type.FullName);
                foreach (var offender in AuthorizationOffenders(type, action, map, authorizationPredicate)) errors.Add(offender);
                foreach (var offender in AttachedFilterOffenders(type, action, map)) errors.Add(offender);
                if (!(type.FullName == "LearnStack.Api.Tenancy.ConsentSubjectController"
                    ? ConsentSubjectHandoff(type, action, entry)
                    : type.FullName == DataRequestEntryController
                    ? DataRequestEntryHandoff(type, action, entry)
                    : type.FullName == "LearnStack.Api.Identity.InvitationEntryController"
                    ? InvitationEntryHandoff(type, action, entry)
                    : type.FullName == FederationController
                    ? FederationHandoff(type, action)
                    : entry.ProtectedOperation is null ? PublicSurfaceTests.Dispatches(type, action.Name, entry.Request.FullName,
                        Endpoints.Where(candidate => candidate.Controller == entry.Controller && candidate.ProtectedOperation is null)
                            .Select(candidate => candidate.Action))
                    : ProtectedHandoff(type, action, entry)))
                    errors.Add("Construct exactly " + entry.Request.FullName + " at its single validated pipeline dispatch: " + type.FullName + "." + action.Name);
            }
        }
        foreach (var offender in PublicSurfaceTests.PersistenceOffenders(controllers, map,
                     type => HttpReferences(type, map), type => Key(type) == "LearnStack.Api:" + ProtectedResult && ProtectedDispatcher(type, map)))
            errors.Add("HTTP persistence/handler/helper bypass: " + offender);

        var requests = Endpoints.Select(endpoint => endpoint.Request).Distinct().ToArray();
        var catalogue = facts.Catalogue;
        foreach (var request in requests)
        {
            var declaration = Endpoints.First(endpoint => endpoint.Request == request).Audit;
            var declarations = request == typeof(AcceptInvitationCommand)
                ? new[] { declaration, new AuditDeclaration(OperationClass.Must, OperationType.SecurityEvent, "identity.membership.admit_invitation", typeof(Membership)) }
                : [declaration];
            if (!catalogue.TryGet(request, out var registration)
                || (declaration.Class is null
                    ? !registration.WritesNoRow || registration.Entries.Count != 0
                    : registration.WritesNoRow || registration.Entries.Count != declarations.Length
                        || declarations.Any(expected => registration.Entries.Count(actual => actual.OperationClass == expected.Class
                            && actual.OperationType == expected.Type && actual.Operation == expected.Operation && actual.EntityType == expected.Entity) != 1)))
                errors.Add("HTTP request must retain its exact audit declaration: " + request.FullName);
            if (request.IsDefined(typeof(PublicSurfaceAttribute), false)
                != Endpoints.Any(endpoint => endpoint.Request == request && endpoint.Policy is null))
                errors.Add("Only the existing five public queries carry PublicSurface: " + request.FullName);
        }
        foreach (var offender in ProtectedAdministrationOffenders(modules, map)) errors.Add(offender);
        foreach (var offender in NativeScopeAdmissionTests.HttpEntryOffenders(modules)) errors.Add(offender);
        var handlers = HandlerRoots(map).ToArray();
        foreach (var request in requests)
            if (handlers.Count(type => Handles(type, request.FullName!)) != 1)
                errors.Add("Require exactly one production handler for " + request.FullName);
        foreach (var offender in NestedDispatchOffenders(handlers, map)) errors.Add(offender);
        foreach (var offender in GlobalFilterOffenders(map)) errors.Add(offender);

        var sites = MappingSites(modules, mappingPredicate).ToArray();
        var actualMappings = sites.Select(site => MappingName(site.Owner, site.Target)).ToArray();
        foreach (var mapping in InfrastructureMappings)
            if (actualMappings.Count(actual => actual == mapping) != 1) errors.Add("Require exactly one infrastructure mapping: " + mapping);
        foreach (var offender in UnapprovedMappingOffenders(sites)) errors.Add(offender);
        foreach (var site in sites)
            if (!InfrastructurePathIsApproved(site, map)) errors.Add("Unexpected infrastructure path/handler/signature: " + MappingName(site.Owner, site.Target));
        return errors;
    }

    private static bool Authorized(TypeDefinition controller, MethodDefinition action, Dictionary<string, TypeDefinition> map,
        Func<TypeReference, bool>? predicate)
    {
        var attributes = Attributes(controller, map).Concat(action.CustomAttributes).ToArray();
        if (attributes.Any(attribute => AuthenticationMetadata.IsRequirementData(attribute.AttributeType, map))) return false;
        var authorizations = attributes.Where(attribute => (predicate ?? (type => AuthenticationMetadata.IsData(type, map)))(attribute.AttributeType)).ToArray();
        var anonymous = attributes.Where(attribute => AuthenticationMetadata.IsAnonymous(attribute.AttributeType, map)).ToArray();
        var endpoint = Endpoints.SingleOrDefault(entry => entry.Controller == controller.FullName && entry.Action == action.Name);
        if (endpoint is null) return false;
        if (endpoint.Policy is null) return anonymous.Length == 1 && authorizations.Length == 0
            && anonymous[0].AttributeType.FullName == typeof(AllowAnonymousAttribute).FullName
            && anonymous[0].ConstructorArguments.Count == 0 && anonymous[0].Properties.Count == 0 && anonymous[0].Fields.Count == 0;
        return anonymous.Length == 0 && authorizations.Length == 1 && authorizations[0].ConstructorArguments.Count == 0
            && authorizations[0].AttributeType.FullName == typeof(AuthorizeAttribute).FullName
            && authorizations[0].Fields.Count == 0 && authorizations[0].Properties.Count == 2
            && authorizations[0].Properties.Count(property => property.Name == nameof(AuthorizeAttribute.AuthenticationSchemes)
                && property.Argument.Value as string == "TenantBearer") == 1
            && authorizations[0].Properties.Count(property => property.Name == nameof(AuthorizeAttribute.Policy)
                && property.Argument.Value as string == endpoint.Policy) == 1;
    }

    private static IEnumerable<string> AuthorizationOffenders(TypeDefinition controller, MethodDefinition action,
        Dictionary<string, TypeDefinition> map, Func<TypeReference, bool>? predicate = null)
    {
        if (!Authorized(controller, action, map, predicate))
            yield return "Unexpected authorization metadata: " + controller.FullName + "." + action.Name;
    }

    private static IEnumerable<string> UnapprovedMappingOffenders(IEnumerable<Mapping> sites) =>
        sites.Select(site => MappingName(site.Owner, site.Target)).Except(InfrastructureMappings, StringComparer.Ordinal)
            .Select(mapping => "Unapproved endpoint mapping: " + mapping);

    private readonly record struct DispatchEdge(TypeDefinition Helper, bool Expand, TypeDefinition? GeneratedUnder);

    private static IEnumerable<string> NestedDispatchOffenders(TypeDefinition[] roots, Dictionary<string, TypeDefinition> map)
    {
        // Only outgoing edges and local capability are root-independent. A new
        // invocation (including after mutation or restoration) rebuilds both.
        var rootKeys = roots.Select(Key).ToHashSet(StringComparer.Ordinal);
        var graph = new Dictionary<TypeDefinition, (bool Forbidden, DispatchEdge[] Edges)>();
        ILookup<string, TypeDefinition>? implementations = null;
        var visited = new HashSet<(TypeDefinition Root, TypeDefinition Type)>();
        var scheduled = roots.Select(root => (root, root, true)).ToHashSet();
        var queue = new Queue<(TypeDefinition Root, TypeDefinition Type, bool Expand, string Path)>(
            roots.Select(root => (root, root, true, root.FullName)));
        while (queue.TryDequeue(out var current))
        {
            var (root, type, expand, path) = current;
            if (type != root && rootKeys.Contains(Key(type)))
            {
                yield return "Nested HTTP dispatch/helper handler: " + path;
                continue;
            }
            // Scheduling distinguishes metadata from acquisition. An acquired
            // abstract helper expands exactly once, even after a metadata visit.
            if (expand && (type.IsInterface || type.IsAbstract))
                foreach (var implementation in (implementations ??= PublicSurfaceTests.Implementations(map))[Key(type)])
                    if (scheduled.Add((root, implementation, true)))
                        queue.Enqueue((root, implementation, true, path + " -> " + implementation.FullName));
            if (!visited.Add((root, type))) continue;
            if (!graph.TryGetValue(type, out var node))
            {
                var references = HandlerReferences(type, map);
                var forbidden = references.Any(reference => reference.FullName is "MediatR.ISender" or "MediatR.IMediator" or "MediatR.Mediator" or "MediatR.IPublisher")
                    || HasHandlerCapability(type, map)
                    || (!rootKeys.Contains(Key(type)) && type.Interfaces.Any(contract => contract.InterfaceType.GetElementType().FullName == "MediatR.IRequestHandler`2"));
                graph[type] = node = (forbidden, DispatchEdges(type, references, map).ToArray());
            }
            if (node.Forbidden) yield return "Nested HTTP dispatch/helper handler: " + path;
            foreach (var edge in node.Edges)
            {
                if (edge.GeneratedUnder is { } parent && visited.Contains((root, parent))) continue;
                if (scheduled.Add((root, edge.Helper, edge.Expand)))
                    queue.Enqueue((root, edge.Helper, edge.Expand, path + " -> " + edge.Helper.FullName));
            }
        }
    }

    private static IEnumerable<DispatchEdge> DispatchEdges(TypeDefinition type, TypeReference[] references,
        Dictionary<string, TypeDefinition> map)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var reference in references)
        {
            var key = Key(reference);
            if (!map.TryGetValue(key, out var helper) || !seen.Add(key)) continue;
            var implemented = type.Interfaces.Any(contract => Key(contract.InterfaceType) == key);
            if (type.IsValueType && reference.GetElementType().FullName == "LearnStack.SharedKernel.Identifiers.IStronglyTypedId`1"
                && implemented) continue;
            // A declaration alone does not acquire all sibling implementations.
            var inherited = Key(type) == key || type.BaseType is { } parent && Key(parent) == key || implemented;
            var expand = !inherited || !(helper.IsInterface || helper.IsAbstract) || AcquiresHandlerCollaborator(type, key);
            var generated = helper.IsNested && helper.CustomAttributes.Any(attribute => attribute.AttributeType.Name == "CompilerGeneratedAttribute");
            yield return new(helper, expand, generated ? helper.DeclaringType : null);
        }
    }

    private static void AssertNestedDispatchQueueControls()
    {
        using var module = ModuleDefinition.CreateModule("NestedDispatchControls", ModuleKind.Dll);
        var map = new Dictionary<string, TypeDefinition>(StringComparer.Ordinal);
        TypeDefinition Type(string name, bool abstractType = false)
        {
            var type = new TypeDefinition("SurfaceProbe", name,
                TypeAttributes.Public | (abstractType ? TypeAttributes.Abstract : TypeAttributes.Sealed), module.TypeSystem.Object);
            module.Types.Add(type);
            map.Add(Key(type), type);
            return type;
        }
        static FieldDefinition Edge(TypeDefinition owner, TypeDefinition target)
        {
            var field = new FieldDefinition("Dependency" + owner.Fields.Count, FieldAttributes.Private, target);
            owner.Fields.Add(field);
            return field;
        }
        static string Finding(params TypeDefinition[] path) =>
            "Nested HTTP dispatch/helper handler: " + string.Join(" -> ", path.Select(type => type.FullName));

        foreach (var interfaceDeclaration in new[] { false, true })
            foreach (var acquiredFirst in new[] { false, true })
            {
                var suffix = interfaceDeclaration.ToString() + acquiredFirst;
                var root = Type("Root" + suffix);
                var otherRoot = Type("OtherRoot" + suffix);
                var parent = Type("Abstract" + suffix, abstractType: true);
                if (interfaceDeclaration) { parent.IsInterface = true; parent.BaseType = null; }
                var inherited = Type("Inherited" + suffix);
                var sibling = Type("Sibling" + suffix);
                if (interfaceDeclaration)
                {
                    inherited.Interfaces.Add(new InterfaceImplementation(parent));
                    sibling.Interfaces.Add(new InterfaceImplementation(parent));
                }
                else { inherited.BaseType = parent; sibling.BaseType = parent; }
                sibling.Fields.Add(new FieldDefinition("Sender", FieldAttributes.Private, module.ImportReference(typeof(ISender))));
                var bridge = Type("Bridge" + suffix);
                var later = Type("Later" + suffix);
                Edge(bridge, later);
                Edge(later, bridge); // A shared cyclic dependency must terminate for each root.
                foreach (var owner in new[] { root, otherRoot })
                {
                    Edge(owner, acquiredFirst ? bridge : inherited);
                    Edge(owner, acquiredFirst ? inherited : bridge);
                    Edge(owner, bridge); // Repeated paths preserve their first witness.
                }
                NestedDispatchOffenders([root, otherRoot], map).Should().BeEmpty(
                    "a base or own-interface declaration alone does not acquire a sibling's sender");
                var collaborator = Edge(acquiredFirst ? bridge : later, parent);
                try
                {
                    var expected = new[] { root, otherRoot }.Select(owner => acquiredFirst
                        ? Finding(owner, bridge, parent, sibling) : Finding(owner, bridge, later, parent, sibling));
                    NestedDispatchOffenders([root, otherRoot], map).Should().Equal(expected,
                        "both expansion orders must retain each root's first sender witness, including acquisition after a metadata-only visit");
                }
                finally { collaborator.DeclaringType.Fields.Remove(collaborator); }
                NestedDispatchOffenders([root, otherRoot], map).Should().BeEmpty(
                    "a fresh walk after restoration must not retain the acquired implementations");
                var ownSender = new FieldDefinition("OwnSender", FieldAttributes.Private, module.ImportReference(typeof(ISender)));
                inherited.Fields.Add(ownSender);
                try
                {
                    NestedDispatchOffenders([root, otherRoot], map).Should().Equal(
                        [Finding(root, inherited), Finding(otherRoot, inherited)],
                        "reaching the real implementation still inspects its own forbidden capabilities");
                }
                finally { inherited.Fields.Remove(ownSender); }
            }

        var cycle = Type("Cycle");
        var ancestor = Type("Ancestor", abstractType: true);
        var contract = Type("Contract", abstractType: true);
        contract.IsInterface = true;
        contract.BaseType = null;
        cycle.BaseType = ancestor;
        ancestor.BaseType = cycle;
        ancestor.Interfaces.Add(new InterfaceImplementation(contract));
        cycle.Interfaces.Add(new InterfaceImplementation(contract));
        var index = PublicSurfaceTests.Implementations(map);
        foreach (var key in map.Keys)
            index[key].Should().Equal(map.Values.Where(candidate => !candidate.IsInterface
                && PublicSurfaceTests.Implements(candidate, key, map, [])), "the reverse closure preserves order and duplicates no witnesses");

        var firstRoot = Type("FirstRoot");
        var secondRoot = Type("SecondRoot");
        var targetRoot = Type("TargetRoot");
        var first = Type("FirstPath");
        var second = Type("SecondPath");
        foreach (var root in new[] { firstRoot, secondRoot })
        {
            Edge(root, first);
            Edge(root, second);
        }
        Edge(first, second);
        Edge(second, first);
        var firstTarget = Edge(first, targetRoot);
        var secondTarget = Edge(second, targetRoot);
        NestedDispatchOffenders([firstRoot, secondRoot, targetRoot], map).Should().Equal(
            [Finding(firstRoot, first, targetRoot), Finding(secondRoot, first, targetRoot)],
            "repeated cross-root paths retain the first violation for each root even though the target is itself an initial root");
        first.Fields.Remove(firstTarget);
        second.Fields.Remove(secondTarget);
        NestedDispatchOffenders([firstRoot, secondRoot, targetRoot], map).Should().BeEmpty(
            "restoring both cross-root edges leaves the shared cycle clean in a fresh walk");
    }

    private static bool AcquiresHandlerCollaborator(TypeDefinition type, string dependency)
    {
        bool Names(TypeReference reference) => Il.ExpandedTypeReferences(reference).Any(item => Key(item) == dependency);
        bool CapturedOwner(FieldReference field) => field.Name == "<>4__this"
            && IsGeneratedUnder(field.DeclaringType, type) && Key(field.FieldType) == Key(type);
        return Flatten(type).SelectMany(owner => owner.Fields).Any(field => Names(field.FieldType) && !CapturedOwner(field))
            || Flatten(type).SelectMany(owner => owner.Properties).Any(property => Names(property.PropertyType))
            || Il.Methods(type).Any(pair => Names(pair.Definition.ReturnType)
                || pair.Definition.Parameters.Any(parameter => Names(parameter.ParameterType))
                || pair.Definition.HasBody && (pair.Definition.Body.Variables.Any(variable => Names(variable.VariableType)
                    && !(IsGeneratedUnder(pair.Definition.DeclaringType, type) && Key(variable.VariableType) == Key(type)))
                    || pair.Definition.Body.Instructions.Any(instruction => instruction.Operand switch
                    {
                        TypeReference reference => Names(reference),
                        FieldReference field => Names(field.FieldType) && !CapturedOwner(field),
                        MethodReference target => instruction.OpCode == OpCodes.Newobj && Names(target.DeclaringType)
                            || Names(target.ReturnType) || target.Parameters.Any(parameter => Names(parameter.ParameterType))
                            || target is GenericInstanceMethod generic && generic.GenericArguments.Any(Names),
                        _ => false
                    })));
    }

    private static bool HasHandlerCapability(TypeDefinition type, Dictionary<string, TypeDefinition> map)
    {
        bool Handler(TypeReference reference) => Il.ExpandedTypeReferences(reference).Any(candidate =>
            candidate.FullName is "MediatR.IRequestHandler`1" or "MediatR.IRequestHandler`2"
            || map.TryGetValue(Key(candidate), out var definition) && definition.Interfaces.Any(contract =>
                contract.InterfaceType.GetElementType().FullName is "MediatR.IRequestHandler`1" or "MediatR.IRequestHandler`2"));

        static bool Generated(TypeDefinition candidate) => candidate.Name.Contains('<', StringComparison.Ordinal)
            || candidate.CustomAttributes.Any(attribute => attribute.AttributeType.Name == "CompilerGeneratedAttribute");
        static IEnumerable<TypeDefinition> WithGeneratedFields(TypeDefinition owner) => new[] { owner }
            .Concat(owner.NestedTypes.Where(Generated).SelectMany(WithGeneratedFields));
        static bool CapturedOwner(TypeReference reference, TypeDefinition generated)
        {
            for (var current = generated; current is not null && Generated(current); current = current.DeclaringType)
                if (current.DeclaringType is { } owner && Key(reference) == Key(owner)) return true;
            return false;
        }
        bool CapturedThis(FieldReference field) => field.Name == "<>4__this"
            && map.TryGetValue(Key(field.DeclaringType), out var generated) && Generated(generated)
            && CapturedOwner(field.FieldType, generated);

        // Il folds generated methods into their owner, so fold their fields too.
        // Only the exact captured owner is descriptive; an unused handler field,
        // even one borrowing the compiler's capture name, remains a capability.
        return WithGeneratedFields(type).SelectMany(owner => owner.Fields).Any(field => Handler(field.FieldType) && !CapturedThis(field))
            || Il.Methods(type).Any(pair => Handler(pair.Definition.ReturnType)
                || pair.Definition.Parameters.Any(parameter => Handler(parameter.ParameterType))
                || pair.Definition.HasBody && (pair.Definition.Body.Variables.Any(variable => Handler(variable.VariableType) && !CapturedOwner(variable.VariableType, pair.Definition.DeclaringType))
                    || pair.Definition.Body.Instructions.Any(instruction => instruction.Operand switch
                    {
                        TypeReference reference => Handler(reference),
                        // Async state machines capture their own handler as this;
                        // that generated back-reference is not nested dispatch.
                        FieldReference field => Handler(field.FieldType) && !CapturedThis(field),
                        MethodReference target => (target.Name is "Handle" or ".ctor" && Handler(target.DeclaringType))
                            || Handler(target.ReturnType) || target.Parameters.Any(parameter => Handler(parameter.ParameterType))
                            || target is GenericInstanceMethod generic && generic.GenericArguments.Where((_, index) =>
                                !IsHandlerTypeMetadata(type, pair.Definition, instruction, index, map)).Any(Handler),
                        _ => false
                    })));
    }

    private static IEnumerable<TypeDefinition> HandlerRoots(Dictionary<string, TypeDefinition> map) => map.Values.Where(type =>
        !type.IsAbstract && !type.IsInterface && Endpoints.Any(endpoint => Handles(type, endpoint.Request.FullName!)));

    private static bool Handles(TypeDefinition type, string request) => type.Interfaces.Any(contract =>
        contract.InterfaceType is GenericInstanceType generic && generic.ElementType.FullName == "MediatR.IRequestHandler`2"
        && generic.GenericArguments[0].FullName == request);

    private static bool IsController(TypeDefinition type, Dictionary<string, TypeDefinition> map) =>
        !type.IsAbstract && !type.IsInterface && (type.IsPublic || type.IsNestedPublic) && !type.HasGenericParameters
        && !Attributes(type, map).Any(attribute => attribute.AttributeType.FullName == typeof(NonControllerAttribute).FullName)
        && (type.Name.EndsWith("Controller", StringComparison.OrdinalIgnoreCase)
            || Attributes(type, map).Any(attribute => attribute.AttributeType.FullName is
                "Microsoft.AspNetCore.Mvc.ControllerAttribute" or "Microsoft.AspNetCore.Mvc.ApiControllerAttribute")
            || Bases(type, map).Any(parent => parent.FullName == typeof(ControllerBase).FullName));

    private static bool IsAction(MethodDefinition method) => method.IsPublic && !method.IsStatic && !method.IsConstructor
        && !method.IsSpecialName && !method.CustomAttributes.Any(attribute => attribute.AttributeType.FullName == typeof(NonActionAttribute).FullName);

    private static IEnumerable<MethodDefinition> ControllerMethods(TypeDefinition type, Dictionary<string, TypeDefinition> map) =>
        new[] { type }.Concat(Bases(type, map).OfType<TypeDefinition>()).SelectMany(owner => owner.Methods);

    private static IEnumerable<CustomAttribute> Attributes(TypeDefinition type, Dictionary<string, TypeDefinition> map) =>
        new[] { type }.Concat(Bases(type, map).OfType<TypeDefinition>()).SelectMany(owner => owner.CustomAttributes);

    private static IEnumerable<TypeReference> Bases(TypeDefinition type, Dictionary<string, TypeDefinition> map)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        for (var reference = type.BaseType; reference is not null && visited.Add(Key(reference));)
        {
            if (!map.TryGetValue(Key(reference), out var parent)) { yield return reference; yield break; }
            yield return parent;
            reference = parent.BaseType;
        }
    }

    private static bool IsRouteAttribute(TypeReference attribute, Dictionary<string, TypeDefinition> map) =>
        attribute.FullName == Route || attribute.FullName == typeof(AcceptVerbsAttribute).FullName
        || (attribute.Namespace == "Microsoft.AspNetCore.Mvc" && attribute.Name.StartsWith("Http", StringComparison.Ordinal))
        || map.TryGetValue(Key(attribute), out var definition) && (Bases(definition, map).Any(parent => IsRouteAttribute(parent, map))
            || definition.Interfaces.Any(contract => contract.InterfaceType.FullName is
                "Microsoft.AspNetCore.Mvc.Routing.IRouteTemplateProvider" or "Microsoft.AspNetCore.Mvc.Routing.IActionHttpMethodProvider"));

    private static string? StringArgument(CustomAttribute attribute) => attribute.ConstructorArguments.Count == 0
        ? null : attribute.ConstructorArguments[0].Value as string;

    private sealed record Mapping(MethodDefinition Owner, Instruction Instruction, MethodReference Target);

    private static IEnumerable<Mapping> MappingSites(IEnumerable<ModuleDefinition> modules, Func<MethodReference, bool>? predicate = null) =>
        // The platform operator surface is a separate closed surface with its own scheme and its own exact
        // census (PlatformOperatorHttpTests: the endpoint set, methods and policy). It is not part of the
        // tenant surface this rule closes, and excluding it is by exact type, so a mapping added anywhere else
        // is still an offender.
        Types(modules).Where(type => type.FullName != "LearnStack.Api.Platform.PlatformOperatorEndpoints")
            .SelectMany(type => type.Methods).Where(method => method.HasBody)
            .SelectMany(method => method.Body.Instructions.Where(instruction => instruction.Operand is MethodReference target
                    && (predicate ?? IsEndpointMapping)(target) && !EndpointComposition.IsFixedInfrastructureMetadata(method, instruction))
                .Select(instruction => new Mapping(method, instruction, (MethodReference)instruction.Operand)));

    private static bool IsEndpointMapping(MethodReference target) => EndpointComposition.IsCapability(target);

    private static string MappingName(MethodDefinition owner, MethodReference target) =>
        owner.DeclaringType.FullName + "." + owner.Name + " -> " + target.DeclaringType.FullName + "." + target.Name;

    private static bool InfrastructurePathIsApproved(Mapping mapping, Dictionary<string, TypeDefinition> map)
    {
        var target = mapping.Target;
        if (mapping.Instruction.OpCode != OpCodes.Call || target.Parameters.Count == 0
            || target.Parameters[0].ParameterType.FullName != "Microsoft.AspNetCore.Routing.IEndpointRouteBuilder") return false;
        return target.Name switch
        {
            "MapControllers" => target.Parameters.Count == 1,
            "MapGet" => target.Parameters.Count == 3 && HealthIsDataFree(mapping.Owner, mapping.Instruction, map),
            "MapOpenApi" => target.Parameters.Count == 2
                && EndpointComposition.ArgumentProducer(mapping.Owner, mapping.Instruction, 1) is { } path
                && path.Operand is MethodReference { Name: "Concat", DeclaringType.FullName: "System.String", Parameters.Count: 3 }
                && EndpointComposition.HasLiteralArgument(mapping.Owner, path, 0, "/openapi/{documentName:regex(^(")
                && EndpointComposition.HasLiteralArgument(mapping.Owner, path, 2, ")$)}.json"),
            "MapScalarApiReference" => target.Parameters.Count == 3 && EndpointComposition.HasLiteralPath(mapping.Owner, mapping.Instruction, "/docs"),
            _ => false
        };
    }

    private static bool HealthIsDataFree(MethodDefinition owner, Instruction mapping, Dictionary<string, TypeDefinition> map)
    {
        if (!EndpointComposition.HasLiteralPath(owner, mapping, "/healthz")) return false;
        var before = owner.Body.Instructions.TakeWhile(instruction => instruction != mapping).ToArray();
        var path = Array.IndexOf(before, EndpointComposition.ArgumentProducer(owner, mapping, 1));
        var callbacks = before.Skip(path).Where(instruction => instruction.OpCode == OpCodes.Ldftn)
            .Select(instruction => instruction.Operand).OfType<MethodReference>().ToArray();
        if (callbacks.Length != 1 || !map.TryGetValue(Key(callbacks[0].DeclaringType), out var type)) return false;
        var callback = type.Methods.SingleOrDefault(method => method.FullName == callbacks[0].FullName);
        return callback is { HasBody: true } && callback.Parameters.Count == 0
            && !callback.Body.Instructions.Any(instruction => instruction.OpCode == OpCodes.Ldfld || instruction.OpCode == OpCodes.Ldsfld
                || instruction.OpCode == OpCodes.Ldflda || instruction.OpCode == OpCodes.Ldsflda)
            && callback.Body.Instructions.Any(instruction => instruction.Operand as string == "healthy")
            && callback.Body.Instructions.Select(instruction => instruction.Operand).OfType<MethodReference>().All(target =>
                target.Name == ".ctor" && target.DeclaringType.Name.StartsWith("<>f__AnonymousType", StringComparison.Ordinal)
                || target.DeclaringType.FullName == "Microsoft.AspNetCore.Http.Results" && target.Name == "Ok");
    }

    private static IEnumerable<MethodDefinition> ActionBodies(TypeDefinition type, string action) => Il.Methods(type)
        .Where(method => method.Definition.HasBody && (method.DeclaredAs == action
            || method.Definition.Name.StartsWith("<" + action + ">", StringComparison.Ordinal)))
        .Select(method => method.Definition);

    private static CustomAttribute Attribute(ModuleDefinition module, Type type, string? value = null)
    {
        var result = new CustomAttribute(module.ImportReference(type.GetConstructor(value is null ? Type.EmptyTypes : [typeof(string)])!));
        if (value is not null) result.ConstructorArguments.Add(new CustomAttributeArgument(module.TypeSystem.String, value));
        return result;
    }

    private static string Key(TypeReference type) =>
        type.GetElementType().Scope.Name.Replace(".dll", "", StringComparison.Ordinal) + ":" + type.GetElementType().FullName;

    private static IEnumerable<TypeDefinition> Types(IEnumerable<ModuleDefinition> modules) => modules.SelectMany(module =>
        module.Types.SelectMany(Flatten));

    private static IEnumerable<TypeDefinition> Flatten(TypeDefinition type) => new[] { type }.Concat(type.NestedTypes.SelectMany(Flatten));

    private sealed record CensusFacts(string[] AssemblyNames, AuditCatalog Catalogue);

    private static void WithProduction(Action<ModuleDefinition[], CensusFacts> assertion)
    {
        var modules = ProductionAssemblies.All().Select(assembly => ModuleDefinition.ReadModule(assembly.Location)).ToArray();
        try { assertion(modules, new CensusFacts(ProductionAssemblies.Names().ToArray(), AuditCatalogDiscovery.Catalogue())); }
        finally { foreach (var module in modules) module.Dispose(); }
    }

}
