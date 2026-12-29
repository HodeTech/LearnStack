using LearnStack.Modules.Identity.Application.Contracts.CustomFields;
using LearnStack.Modules.Tenancy.Application.Contracts.FieldConsents;
using System.Text.RegularExpressions;
using FluentAssertions;
using LearnStack.Application.Authorization;
using LearnStack.Modules.Customization.Application.Authorization;
using LearnStack.Modules.Customization.Application.Contracts.CustomFields;
using LearnStack.Modules.Education.Application.Authorization;
using LearnStack.Modules.Identity.Application;
using LearnStack.Modules.Identity.Application.Contracts.Memberships;
using LearnStack.Modules.Identity.Application.Contracts.DataRequests;
using LearnStack.Modules.Identity.Application.Contracts.Invitations;
using LearnStack.Modules.Identity.Application.Contracts.Roles;
using LearnStack.Modules.Identity.Application.Contracts.Federation;
using LearnStack.Modules.Identity.Domain;
using LearnStack.Modules.Tenancy.Application.Authorization;
using LearnStack.Modules.Tenancy.Application.Contracts.Branding;
using LearnStack.Modules.Tenancy.Application.Contracts.Locales;
using LearnStack.Modules.Tenancy.Application.Contracts.Settings;
using LearnStack.Modules.Tenancy.Application.Contracts.Tenant;
using LearnStack.SharedKernel.Permissions;
using LearnStack.SharedKernel.Platform;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Xunit;

namespace LearnStack.Tests.Architecture;

/// <summary>Actual module declarations are complete and finite; their registration grants no authority.</summary>
public sealed partial class OperationPermissionConventionTests
{
    [Fact]
    public void Permission_Definitions_DeclareScope()
    {
        var catalog = Catalog();
        catalog.Definitions.Should().HaveCount(14);
        catalog.Definitions.Should().OnlyContain(registration => Enum.IsDefined(registration.Definition.Scope)
            && registration.Definition.Scope != PermissionScope.Platform);
        catalog.Definitions.Where(registration => registration.Assignable).Select(registration => registration.Definition)
            .Should().BeEquivalentTo(IdentityRoleRelease.Version4.Definitions);
        catalog.Definitions.Where(registration => !registration.Assignable).Select(registration => registration.Definition.Key)
            .Should().BeEquivalentTo(["tenancy.public_site.read", "education.public_course.read", "education.public_lesson.read", "identity.public_sign_in.read"]);
        WithProduction(modules =>
        {
            RequestOffenders(modules, catalog).Should().BeEmpty("Fix: every actual production request needs one exact policy (ADR-0076)");
            var module = modules.Single(item => item.Assembly.Name.Name == "LearnStack.Modules.Identity.Application.Contracts");
            var actual = module.GetType(typeof(ListMembershipsQuery).FullName);
            var contract = actual.Interfaces.Single(item => item.InterfaceType is GenericInstanceType generic
                && generic.ElementType.FullName == "MediatR.IRequest`1");
            var planted = new TypeDefinition("PermissionControl", "UnclassifiedQuery", TypeAttributes.NotPublic | TypeAttributes.Sealed, module.TypeSystem.Object);
            planted.Interfaces.Add(new InterfaceImplementation(contract.InterfaceType));
            module.Types.Add(planted);
            try { RequestOffenders(modules, catalog).Should().Contain(planted.FullName); }
            finally { module.Types.Remove(planted); }
            actual.Interfaces.Remove(contract);
            try { RequestOffenders(modules, catalog).Should().Contain(actual.FullName, "a declaration whose actual request disappears must fail too"); }
            finally { actual.Interfaces.Add(contract); }
            var unexpectedSource = new TypeDefinition("PermissionControl", "UnregisteredSource", TypeAttributes.NotPublic | TypeAttributes.Sealed, module.TypeSystem.Object);
            unexpectedSource.Interfaces.Add(new InterfaceImplementation(module.ImportReference(typeof(IOperationPolicySource))));
            module.Types.Add(unexpectedSource);
            try { RequestOffenders(modules, catalog).Should().Contain(unexpectedSource.FullName); }
            finally { module.Types.Remove(unexpectedSource); }
            var alternateCatalog = new TypeDefinition("PermissionControl", "AlternateCatalog", TypeAttributes.NotPublic | TypeAttributes.Sealed, module.TypeSystem.Object);
            alternateCatalog.Interfaces.Add(new InterfaceImplementation(module.ImportReference(typeof(IOperationPolicyCatalog))));
            module.Types.Add(alternateCatalog);
            try { RequestOffenders(modules, catalog).Should().Contain(alternateCatalog.FullName); }
            finally { module.Types.Remove(alternateCatalog); }
            RequestOffenders(modules, catalog).Should().BeEmpty("both compiled subjects are restored");
            AssertOwnMembershipReadFactory(modules);
        });
    }

    [Fact]
    public void Permission_Keys_Match_Convention()
    {
        foreach (var (owner, source) in Sources())
            foreach (var registration in source.Definitions)
                ValidKey(registration.Definition.Key, owner).Should().BeTrue(
                    "each permission must name its declaring module {0}: {1}", owner, registration.Definition.Key);
        foreach (var permission in PlatformPermissions.All)
            ValidKey(permission.Key, "platform").Should().BeTrue();
        ValidKey("tenency.setting.write", "tenancy").Should().BeFalse();
        ValidKey("identity.setting.write", "tenancy").Should().BeFalse();
        foreach (var dirty in new[] { "identity.membership.*", "identity.membership.publish", "Identity.membership.read", "identity..read", "identity.membership.read.extra" })
            ValidKey(dirty).Should().BeFalse();
    }

    [Fact]
    public void Permission_Scope_Matches_Resource_Scope()
    {
        var catalog = Catalog();
        var membershipAdmin = new PermissionDefinition(PermissionScope.Tenant, IdentityFoundationManifest.MembershipAdmin);
        var organizationAdmin = new PermissionDefinition(PermissionScope.Organization, IdentityFoundationManifest.MembershipAdmin);
        var profileWrite = new PermissionDefinition(PermissionScope.Tenant, IdentityFoundationManifest.ProfileWrite);
        var organizationProfileWrite = new PermissionDefinition(PermissionScope.Organization, IdentityFoundationManifest.ProfileWrite);
        var roleAdmin = new PermissionDefinition(PermissionScope.Tenant, IdentityFoundationManifest.RoleAdmin);
        (Type Request, bool Orgless, OperationPolicyClause[] Clauses)[] expected =
        [
            (typeof(RegisterCustomFieldDefinitionCommand), true, [new([BoundedCustomFieldPermissions.Definition])]),
            (typeof(ReviseCustomFieldDefinitionDraftCommand), true, [new([BoundedCustomFieldPermissions.Definition])]),
            (typeof(PublishCustomFieldDefinitionCommand), true, [new([BoundedCustomFieldPermissions.Definition])]),
            (typeof(RetireCustomFieldDefinitionCommand), true, [new([BoundedCustomFieldPermissions.Definition])]),
            (typeof(DiscardCustomFieldDefinitionDraftCommand), true, [new([BoundedCustomFieldPermissions.Definition])]),
            (typeof(ReadCustomFieldDefinitionReceiptQuery), false, [new([BoundedCustomFieldPermissions.Definition])]),
            (typeof(GetCustomFieldDefinitionQuery), false, [new([BoundedCustomFieldPermissions.Definition])]),
            (typeof(ListCustomFieldDefinitionsQuery), false, [new([BoundedCustomFieldPermissions.Definition])]),
            (typeof(ListCustomFieldDefinitionRevisionsQuery), false, [new([BoundedCustomFieldPermissions.Definition])]),
            // ADR-0106 § 4: the administrator data-request operations reuse the invitation pair exactly.
            .. new[]
            {
                typeof(CreateDataExportForSubjectCommand), typeof(CreateDataErasureForSubjectCommand), typeof(ListDataRequestsQuery),
                typeof(GetDataRequestQuery), typeof(CancelDataRequestCommand), typeof(RevokeDataExportCommand), typeof(ReadDataRequestReceiptQuery),
            }.Select(request => (request, false, new OperationPolicyClause[] { new([membershipAdmin]), new([organizationAdmin]) })),
            (typeof(ListInvitationsQuery), false, [new([membershipAdmin]), new([organizationAdmin])]),
            (typeof(GetInvitationQuery), false, [new([membershipAdmin]), new([organizationAdmin])]),
            (typeof(ListInvitableRolesQuery), false, [new([membershipAdmin]), new([organizationAdmin])]),
            (typeof(CreateInvitationCommand), false, [new([membershipAdmin]), new([organizationAdmin])]),
            (typeof(RevokeInvitationCommand), false, [new([membershipAdmin]), new([organizationAdmin])]),
            (typeof(ReissueInvitationCommand), false, [new([membershipAdmin]), new([organizationAdmin])]),
            (typeof(ReadInvitationReceiptQuery), false, [new([membershipAdmin]), new([organizationAdmin])]),
            (typeof(SetTenantInvitationLifetimeCommand), true, [new([BoundedTenancyAdministrationPermissions.SettingWrite])]),
            (typeof(ListMembershipsQuery), false, [new([membershipAdmin], OperationReadScope.Tenant)]),
            (typeof(ListOrganizationMembershipsQuery), false, [new([membershipAdmin]), new([organizationAdmin])]),
            (typeof(ListRolesQuery), false, [new([roleAdmin])]),
            (typeof(GetRoleDetailQuery), false, [new([roleAdmin])]),
            (typeof(GetPermissionRegistryQuery), false, [new([roleAdmin])]),
            (typeof(ListOrganizationsQuery), false, [new([BoundedTenancyAdministrationPermissions.OrganizationAdministration])]),
            (typeof(GetOrganizationDetailQuery), false, [new([BoundedTenancyAdministrationPermissions.OrganizationAdministration])]),
            (typeof(ReadOrganizationReceiptQuery), false, [new([BoundedTenancyAdministrationPermissions.OrganizationAdministration])]),
            (typeof(ReadDefaultOrganizationReceiptQuery), false, [new([BoundedTenancyAdministrationPermissions.OrganizationAdministration])]),
            (typeof(CreateManagedOrganizationCommand), true, [new([BoundedTenancyAdministrationPermissions.OrganizationAdministration])]),
            (typeof(RenameOrganizationCommand), true, [new([BoundedTenancyAdministrationPermissions.OrganizationAdministration])]),
            (typeof(ArchiveOrganizationCommand), true, [new([BoundedTenancyAdministrationPermissions.OrganizationAdministration])]),
            (typeof(SelectDefaultOrganizationCommand), true, [new([BoundedTenancyAdministrationPermissions.OrganizationAdministration])]),
            (typeof(AddManagedTenantLocaleCommand), true, [new([BoundedTenancyAdministrationPermissions.LocaleWrite])]),
            (typeof(SetManagedDefaultTenantLocaleCommand), true, [new([BoundedTenancyAdministrationPermissions.LocaleWrite])]),
            (typeof(SetTenantLocaleEnabledCommand), true, [new([BoundedTenancyAdministrationPermissions.LocaleWrite])]),
            (typeof(RemoveTenantLocaleCommand), true, [new([BoundedTenancyAdministrationPermissions.LocaleWrite])]),
            (typeof(SetManagedTenantBrandingCommand), true, [new([BoundedTenancyAdministrationPermissions.SettingWrite])]),
            (typeof(ChangeRoleGrantsCommand), true, [new([roleAdmin])]),
            (typeof(AdoptRoleGrantManifestCommand), true, [new([roleAdmin])]),
            (typeof(ReadRoleReceiptQuery), false, [new([roleAdmin])]),
            (typeof(ReadMembershipReceiptQuery), false, [new([membershipAdmin]), new([organizationAdmin])]),
            (typeof(ReadMemberProfileReceiptQuery), false, [new([membershipAdmin]), new([organizationAdmin])]),
            (typeof(ReadRevokedMembershipForErasureQuery), false, [new([membershipAdmin]), new([organizationAdmin])]),
            (typeof(GetMembershipDetailQuery), false,
                [new([membershipAdmin], OperationReadScope.Tenant), new([organizationAdmin])]),
            (typeof(SetMembershipProfileCommand), false,
                [new([membershipAdmin, profileWrite]), new([membershipAdmin, organizationProfileWrite]),
                    new([organizationAdmin, profileWrite]), new([organizationAdmin, organizationProfileWrite])]),
            (typeof(SetOwnMembershipProfileCommand), false, [new([profileWrite]), new([organizationProfileWrite])]),
            (typeof(GetMembershipCustomFieldsQuery), false, [new([membershipAdmin], OperationReadScope.Tenant), new([organizationAdmin])]),
            (typeof(SetMembershipCustomFieldsCommand), false,
                [new([membershipAdmin, profileWrite]), new([membershipAdmin, organizationProfileWrite]),
                    new([organizationAdmin, profileWrite]), new([organizationAdmin, organizationProfileWrite])]),
            (typeof(SetOwnMembershipCustomFieldsCommand), false, [new([profileWrite]), new([organizationProfileWrite])]),
            (typeof(ChangeMembershipStatusCommand), false, [new([membershipAdmin]), new([organizationAdmin])]),
            (typeof(ReplaceMembershipRoleAssignmentsCommand), false, [new([membershipAdmin]), new([organizationAdmin])]),
            .. new[]
            {
                typeof(BeginConfigureFederationCommand), typeof(BeginRotateFederationSecretCommand), typeof(BeginRenameFederationCommand),
                typeof(BeginFederationTestStartCommand), typeof(BeginDisableFederationCommand), typeof(BeginDeleteFederationCommand),
                typeof(ResumeFederationOperationCommand), typeof(CompleteFederationOperationCommand), typeof(EnableFederationCommand),
                typeof(ActivateFederationCommand), typeof(RecordFederationTestResultCommand), typeof(ReconcileFederationConnectionCommand),
                typeof(GetFederationConnectionQuery),
            }.Select(request => (request, true, new OperationPolicyClause[] { new([FederationPermissions.Definition]) })),
        ];
        catalog.All.Where(policy => policy.Kind == OperationPolicyKind.Protected).Select(policy => policy.RequestType)
            .Should().BeEquivalentTo(expected.Select(item => item.Request));
        catalog.All.Where(policy => policy.Kind == OperationPolicyKind.OwnMembershipRead).Select(policy => policy.RequestType)
            .Should().BeEquivalentTo([typeof(GetOwnMembershipProfileQuery), typeof(ReadOwnMembershipProfileReceiptQuery),
                typeof(GetOwnMembershipContextsQuery), typeof(GetOwnCapabilitiesQuery),
                typeof(GetOwnMembershipCustomFieldsQuery), typeof(GetOwnMembershipFieldConsentQuery), typeof(ReadOwnGrantedFieldConsentReceiptQuery),
                typeof(GetTenantInvitationPolicyQuery), typeof(ReadInvitationPolicyReceiptQuery)],
                "exact own reads share coverage-only admission without sharing target lookup or audit mode");
        foreach (var policy in catalog.All)
        {
            if (policy.Kind == OperationPolicyKind.Protected)
            {
                var declaration = expected.Single(item => item.Request == policy.RequestType);
                policy.RequiresOrglessWrite.Should().Be(declaration.Orgless);
                policy.RequiresOrganization.Should().Be(declaration.Request == typeof(ListOrganizationMembershipsQuery));
                policy.AllowedSources.Should().BeEmpty();
                policy.TrustedEventHandlerType.Should().BeNull();
                policy.Alternatives.Should().HaveCount(declaration.Clauses.Length);
                for (var index = 0; index < declaration.Clauses.Length; index++)
                {
                    policy.Alternatives[index].RequiredPermissions.Should().BeEquivalentTo(declaration.Clauses[index].RequiredPermissions);
                    policy.Alternatives[index].ReadScope.Should().Be(declaration.Clauses[index].ReadScope,
                        "only the directory and member detail's exact Tenant clause mint tenant-wide read authority");
                }
                policy.ReadScope.Should().Be(declaration.Clauses.Length == 1
                    ? declaration.Clauses[0].ReadScope : OperationReadScope.Scoped);
                policy.RequiredPermission.Should().Be(declaration.Clauses is [{ RequiredPermissions.Length: 1 }]
                    ? declaration.Clauses[0].RequiredPermissions[0] : null);
            }
            else
            {
                policy.ReadScope.Should().Be(OperationReadScope.Scoped, "public, AccountSite, own Membership and finite owners cannot mint tenant-read authority");
                if (policy.Kind == OperationPolicyKind.PublicRead)
                {
                    policy.RequiredPermission!.Scope.Should().Be(PermissionScope.Tenant);
                    catalog.TryGetDefinition(policy.RequiredPermission.Scope, policy.RequiredPermission.Key, out var registration).Should().BeTrue();
                    registration.Assignable.Should().BeFalse();
                }
                else policy.RequiredPermission.Should().BeNull("finite source authority, AccountSite and own Membership coverage are not stored grants");
                if (policy.Kind == OperationPolicyKind.OwnMembershipRead)
                {
                    (Type Request, string Id)[] ownReads =
                    [
                        (typeof(GetOwnMembershipProfileQuery), "identity.membership_profile.read_own"),
                        (typeof(ReadOwnMembershipProfileReceiptQuery), "identity.membership_profile.read_own_receipt"),
                        (typeof(GetOwnMembershipContextsQuery), "identity.membership.list_own_contexts"),
                        (typeof(GetOwnCapabilitiesQuery), "identity.membership.read_own_capabilities"),
                        (typeof(GetOwnMembershipCustomFieldsQuery), "identity.membership.custom_fields_read_own"),
                        (typeof(GetOwnMembershipFieldConsentQuery), "tenancy.membership_field_consent.get_own"),
                        (typeof(ReadOwnGrantedFieldConsentReceiptQuery), "tenancy.membership_field_consent.read_grant_receipt"),
                        (typeof(GetTenantInvitationPolicyQuery), "tenancy.setting.read_invitation_policy"),
                        (typeof(ReadInvitationPolicyReceiptQuery), "tenancy.setting.read_invitation_receipt"),
                    ];
                    policy.Id.Should().Be(ownReads.Single(read => read.Request == policy.RequestType).Id);
                    policy.Alternatives.Should().BeEmpty();
                    policy.AllowedSources.Should().BeEmpty();
                    policy.RequiresOrglessWrite.Should().BeFalse();
                    policy.RequiresOrganization.Should().BeFalse();
                    policy.TrustedEventHandlerType.Should().BeNull();
                }
            }
        }
        Action dirty = () => OperationPolicy.ForProtected<ListMembershipsQuery>("identity.control.read",
            new(PermissionScope.Organization, "identity.membership.admin"), OperationReadScope.Tenant);
        dirty.Should().Throw<ArgumentException>("an Organization pair must never mint the Tenant read exception");
    }

    private static void AssertOwnMembershipReadFactory(ModuleDefinition[] modules)
    {
        OwnMembershipReadFactoryOffenders(modules).Should().BeEmpty();
        var owners = modules.SelectMany(module => module.Types.SelectMany(Flatten))
            .Where(type => type.FullName == typeof(IdentityOperationPolicySource).FullName
                || type.FullName == typeof(TenancyOperationPolicySource).FullName)
            .Select(type => type.Methods.Single(method => method.Name == "get_Policies")).ToArray();
        owners.Should().HaveCount(2);
        var sites = owners.SelectMany(owner => owner.Body.Instructions.Where(instruction => instruction.Operand is MethodReference target
            && target.DeclaringType.FullName == typeof(OperationPolicy).FullName && target.Name == "ForOwnMembershipRead")
            .Select(factory => (Owner: owner, Factory: factory))).ToArray();
        sites.Should().HaveCount(9);
        foreach (var (owner, factory) in sites)
        {
            var factoryTarget = (GenericInstanceMethod)factory.Operand;
            var original = factoryTarget.GenericArguments[0];
            foreach (var replacement in new[] { typeof(ListMembershipsQuery), typeof(GetOwnMembershipProfileQuery), typeof(ReadOwnMembershipProfileReceiptQuery),
                         typeof(GetOwnMembershipContextsQuery), typeof(GetOwnCapabilitiesQuery),
                         typeof(GetTenantInvitationPolicyQuery), typeof(ReadInvitationPolicyReceiptQuery) }
                         .Where(type => type.FullName != original.FullName))
            {
                factoryTarget.GenericArguments[0] = owner.Module.ImportReference(replacement);
                try { OwnMembershipReadFactoryOffenders(modules).Should().NotBeEmpty("a replacement request or duplicate exact type cannot inherit coverage"); }
                finally { factoryTarget.GenericArguments[0] = original; }
            }
            var index = owner.Body.Instructions.IndexOf(factory);
            owner.Body.Instructions.Remove(factory);
            try { OwnMembershipReadFactoryOffenders(modules).Should().NotBeEmpty("all exact own-read producers are required"); }
            finally { owner.Body.Instructions.Insert(index, factory); }
            foreach (var opcode in new[] { OpCodes.Call, OpCodes.Ldftn })
            {
                var duplicate = Instruction.Create(opcode, factoryTarget);
                owner.Body.Instructions.Add(duplicate);
                try { OwnMembershipReadFactoryOffenders(modules).Should().NotBeEmpty("duplicate factory calls and executable aliases do not broaden coverage"); }
                finally { owner.Body.Instructions.Remove(duplicate); }
            }
            var outsider = new MethodDefinition("OwnReadControl", MethodAttributes.Private | MethodAttributes.Static, owner.Module.TypeSystem.Void);
            owner.DeclaringType.Methods.Add(outsider);
            outsider.Body.Instructions.Add(Instruction.Create(OpCodes.Call, factoryTarget));
            owner.Body.Instructions.Remove(factory);
            try { OwnMembershipReadFactoryOffenders(modules).Should().NotBeEmpty("only the exact policy producer can call the factory, even within the owning type"); }
            finally
            {
                owner.Body.Instructions.Insert(index, factory);
                owner.DeclaringType.Methods.Remove(outsider);
            }
        }
        OwnMembershipReadFactoryOffenders(modules).Should().BeEmpty("restoring the exact producer restores the clean verdict");
    }

    private static SortedSet<string> OwnMembershipReadFactoryOffenders(ModuleDefinition[] modules)
    {
        var sites = modules.SelectMany(module => module.Types.SelectMany(Flatten)).SelectMany(type => type.Methods)
            .Where(method => method.HasBody).SelectMany(method => method.Body.Instructions.Select(instruction => (Method: method, Instruction: instruction)))
            .Where(site => site.Instruction.Operand is MethodReference target
                && target.DeclaringType.FullName == typeof(OperationPolicy).FullName && target.Name == "ForOwnMembershipRead").ToArray();
        var offenders = new SortedSet<string>(StringComparer.Ordinal);
        var producers = new[]
        {
            (Request: typeof(GetOwnMembershipProfileQuery), Owner: typeof(IdentityOperationPolicySource)),
            (Request: typeof(ReadOwnMembershipProfileReceiptQuery), Owner: typeof(IdentityOperationPolicySource)),
            (Request: typeof(GetOwnMembershipContextsQuery), Owner: typeof(IdentityOperationPolicySource)),
            (Request: typeof(GetOwnCapabilitiesQuery), Owner: typeof(IdentityOperationPolicySource)),
            (Request: typeof(GetOwnMembershipCustomFieldsQuery), Owner: typeof(IdentityOperationPolicySource)),
            (Request: typeof(GetOwnMembershipFieldConsentQuery), Owner: typeof(TenancyOperationPolicySource)),
            (Request: typeof(ReadOwnGrantedFieldConsentReceiptQuery), Owner: typeof(TenancyOperationPolicySource)),
            (Request: typeof(GetTenantInvitationPolicyQuery), Owner: typeof(TenancyOperationPolicySource)),
            (Request: typeof(ReadInvitationPolicyReceiptQuery), Owner: typeof(TenancyOperationPolicySource)),
        };
        var expected = producers.Select(producer => producer.Request.FullName!).ToArray();
        var actual = sites.Select(site => site.Instruction.Operand is GenericInstanceMethod factory && factory.GenericArguments.Count == 1
            ? factory.GenericArguments[0].FullName : string.Empty).Order(StringComparer.Ordinal);
        if (!actual.SequenceEqual(expected.Order(StringComparer.Ordinal), StringComparer.Ordinal))
            offenders.Add("Exactly the nine distinct own Membership read factory calls are admitted");
        foreach (var site in sites)
            if (site.Method.Name != "get_Policies"
                || site.Instruction.OpCode != OpCodes.Call || site.Instruction.Operand is not GenericInstanceMethod factory
                || factory.DeclaringType.Scope.Name != "LearnStack.SharedKernel" || factory.GenericArguments.Count != 1
                || !producers.Any(producer => producer.Request.FullName == factory.GenericArguments[0].FullName
                    && producer.Owner.FullName == site.Method.DeclaringType.FullName
                    && producer.Owner.Assembly.GetName().Name == site.Method.Module.Assembly.Name.Name
                    && producer.Request.Assembly.GetName().Name == factory.GenericArguments[0].Scope.Name))
                offenders.Add("Unexpected own Membership read factory: " + site.Method.FullName);
        return offenders;
    }

    private static bool ValidKey(string value, string owner = "identity") =>
        value.StartsWith(owner + ".", StringComparison.Ordinal)
        && Regex.IsMatch(value, @"\A[a-z][a-z0-9_]*\.[a-z][a-z0-9_]*\.(read|write|delete|admin)\z", RegexOptions.CultureInvariant);

    private static SortedSet<string> RequestOffenders(ModuleDefinition[] modules, OperationPolicyCatalog catalog)
    {
        var types = modules.SelectMany(module => module.Types.SelectMany(Flatten)).ToArray();
        var actual = types.Where(type => !type.IsAbstract
            && type.Interfaces.Any(contract => contract.InterfaceType is GenericInstanceType generic
                && generic.ElementType.FullName == "MediatR.IRequest`1"))
            .Select(type => type.FullName).ToHashSet(StringComparer.Ordinal);
        actual.SymmetricExceptWith(catalog.All.Select(policy => policy.RequestType.FullName!));
        var sources = types.Where(type => type.Interfaces.Any(contract => contract.InterfaceType.FullName == typeof(IOperationPolicySource).FullName))
            .Select(type => type.FullName).ToHashSet(StringComparer.Ordinal);
        sources.SymmetricExceptWith(new[] { typeof(TenancyOperationPolicySource), typeof(CustomizationOperationPolicySource),
            typeof(EducationOperationPolicySource), typeof(IdentityOperationPolicySource), typeof(BackgroundJobOperationPolicySource) }.Select(type => type.FullName!));
        actual.UnionWith(sources);
        var catalogs = types.Where(type => type.Interfaces.Any(contract => contract.InterfaceType.FullName == typeof(IOperationPolicyCatalog).FullName))
            .Select(type => type.FullName).ToHashSet(StringComparer.Ordinal);
        catalogs.SymmetricExceptWith([typeof(OperationPolicyCatalog).FullName!]);
        actual.UnionWith(catalogs);
        return new(actual, StringComparer.Ordinal);
    }

    private static IEnumerable<TypeDefinition> Flatten(TypeDefinition type) => new[] { type }.Concat(type.NestedTypes.SelectMany(Flatten));
    private static (string Owner, IOperationPolicySource Source)[] Sources() =>
    [
        ("tenancy", new TenancyOperationPolicySource()),
        ("customization", new CustomizationOperationPolicySource()),
        ("education", new EducationOperationPolicySource()),
        ("identity", new IdentityOperationPolicySource()),
        ("backgroundjobs", new BackgroundJobOperationPolicySource()),
    ];

    private static OperationPolicyCatalog Catalog() => new(Sources().Select(entry => entry.Source));

    [Fact]
    public void Custom_field_diagnostic_exclusions_match_the_actual_request_types()
    {
        // The Application layer cannot reference module contracts. Join its
        // string declarations against the registered requests in both directions.
        var census = typeof(OperationPolicyCatalog).Assembly.GetType(
            "LearnStack.Application.Persistence.CustomFieldDiagnosticOperations", throwOnError: true)!;
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        var declared = (Dictionary<string, string[]>)census.GetField("Requests", flags)!.GetValue(null)!;
        var contains = census.GetMethod("Contains", flags)!.CreateDelegate<Func<Type, bool>>();
        var actual = Catalog().All.Select(policy => policy.RequestType)
            .Where(type => type.Namespace?.EndsWith(".Contracts.CustomFields", StringComparison.Ordinal) == true
                || type.Namespace?.EndsWith(".Contracts.FieldConsents", StringComparison.Ordinal) == true)
            .ToArray();
        actual.Should().NotBeEmpty();
        declared.SelectMany(pair => pair.Value.Select(name => pair.Key + "." + name))
            .Should().BeEquivalentTo(actual.Select(type => type.FullName));
        foreach (var type in actual) contains(type).Should().BeTrue(type.FullName);
        contains(typeof(GetMembershipDetailQuery)).Should().BeFalse();
    }

    private static void WithProduction(Action<ModuleDefinition[]> action)
    {
        var modules = ProductionAssemblies.All().Select(assembly => ModuleDefinition.ReadModule(assembly.Location)).ToArray();
        try { action(modules); }
        finally { foreach (var module in modules) module.Dispose(); }
    }
}
