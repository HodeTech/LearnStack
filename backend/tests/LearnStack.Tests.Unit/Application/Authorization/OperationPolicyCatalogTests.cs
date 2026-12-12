using LearnStack.Modules.Identity.Application.Contracts.DataRequests;
using LearnStack.Modules.Identity.Application.Contracts.CustomFields;
using LearnStack.Modules.Tenancy.Application.Contracts.FieldConsents;
using LearnStack.Modules.Tenancy.Application.Contracts.Settings;
using LearnStack.Modules.Identity.Application.Contracts.Invitations;
using LearnStack.Application.Authorization;
using LearnStack.Application.Jobs;
using LearnStack.Modules.Customization.Application.Authorization;
using LearnStack.Modules.Education.Application.Authorization;
using LearnStack.Modules.Identity.Application;
using LearnStack.Modules.Identity.Application.Invitations;
using LearnStack.Modules.Identity.Application.Contracts.Memberships;
using LearnStack.Modules.Identity.Application.Contracts.Entry;
using LearnStack.Modules.Tenancy.Application.Authorization;
using LearnStack.SharedKernel.Permissions;
using MediatR;
using Xunit;

namespace LearnStack.Tests.Unit.Application.Authorization;

public sealed class OperationPolicyCatalogTests
{
    [Fact]
    public void Real_sources_cover_every_actual_request_once_without_implicit_grants()
    {
        var catalog = ProductionCatalog();
        var assemblies = new[]
        {
            typeof(ReadBackgroundJobEnvelopeQuery).Assembly,
            typeof(LearnStack.Modules.Tenancy.Application.Contracts.Account.GetAccountSiteQuery).Assembly,
            typeof(LearnStack.Modules.Customization.Application.Contracts.Customization.InitializeTenantContentTypeDefaultCommand).Assembly,
            typeof(LearnStack.Modules.Education.Application.Contracts.PublicReads.GetPublicCoursesQuery).Assembly,
            typeof(ListMembershipsQuery).Assembly,
            typeof(PrepareTenantInvitationEmailCommand).Assembly,
        };
        var actual = assemblies.SelectMany(assembly => assembly.GetTypes()).Where(type => !type.IsAbstract
            && type.GetInterfaces().Any(contract => contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(IRequest<>)))
            .OrderBy(type => type.FullName, StringComparer.Ordinal).ToArray();
        Assert.Equal(actual, catalog.All.Select(policy => policy.RequestType));
        Assert.Equal(174, actual.Length);
        Assert.Equal(5, catalog.All.Count(policy => policy.Kind == OperationPolicyKind.PublicRead));
        Assert.Single(catalog.All, policy => policy.Kind == OperationPolicyKind.AccountRead);
        Assert.Equal(69, catalog.All.Count(policy => policy.Kind == OperationPolicyKind.Protected));
        // ADR-0106 § 4, ADR-0107 § 7: eleven own live-session data-request operations carry no key and no grant.
        Assert.All(catalog.All.Where(policy => policy.Kind == OperationPolicyKind.OwnDataRequest), policy =>
        {
            Assert.StartsWith("identity.data_request.", policy.Id, StringComparison.Ordinal);
            Assert.Null(policy.RequiredPermission);
            Assert.Empty(policy.Alternatives);
            Assert.Equal(OperationReadScope.Scoped, policy.ReadScope);
        });
        Assert.Equal(11, catalog.All.Count(policy => policy.Kind == OperationPolicyKind.OwnDataRequest));
        // ADR-0106 § 9, ADR-0107 § 7: the retained own-scope entry's eleven operations and its keyed receipt read, key-less and grant-less too.
        var retained = catalog.All.Where(policy => policy.Kind == OperationPolicyKind.OwnDataRequestEntry).ToArray();
        Assert.Equal(new[] { typeof(ListRetainedDataRequestScopesQuery), typeof(ListRetainedDataRequestsQuery), typeof(CreateRetainedDataExportCommand),
                typeof(CreateRetainedDataErasureCommand), typeof(CreateRetainedAccountClosureCommand), typeof(CancelRetainedDataRequestCommand),
                typeof(RevokeRetainedDataExportCommand),
                typeof(MintRetainedDataExportTicketCommand), typeof(ReadRetainedDataExportChunkCommand),
                typeof(ReadRetainedDataRequestScopeLabelQuery), typeof(ReadRetainedDataExportChunkBatchCommand),
                typeof(ReadRetainedDataRequestReceiptQuery) }.OrderBy(type => type.FullName, StringComparer.Ordinal),
            retained.Select(policy => policy.RequestType));
        Assert.All(retained, policy =>
        {
            Assert.StartsWith("identity.data_request.", policy.Id, StringComparison.Ordinal);
            Assert.Null(policy.RequiredPermission);
            Assert.Empty(policy.Alternatives);
            Assert.Equal(OperationReadScope.Scoped, policy.ReadScope);
        });
        var ownReads = catalog.All.Where(policy => policy.Kind == OperationPolicyKind.OwnMembershipRead).ToArray();
        Assert.Equal(new[] { typeof(GetOwnMembershipProfileQuery), typeof(ReadOwnMembershipProfileReceiptQuery), typeof(ReadOwnGrantedFieldConsentReceiptQuery),
            typeof(GetOwnMembershipContextsQuery), typeof(GetOwnCapabilitiesQuery), typeof(GetOwnMembershipCustomFieldsQuery), typeof(GetOwnMembershipFieldConsentQuery), typeof(GetTenantInvitationPolicyQuery), typeof(ReadInvitationPolicyReceiptQuery) }
            .OrderBy(type => type.FullName, StringComparer.Ordinal), ownReads.Select(policy => policy.RequestType));
        Assert.All(ownReads, policy =>
        {
            Assert.Null(policy.RequiredPermission);
            Assert.Empty(policy.Alternatives);
            Assert.Equal(OperationReadScope.Scoped, policy.ReadScope);
        });
        var entry = catalog.All.Where(policy => policy.Kind == OperationPolicyKind.InvitationEntry).ToArray();
        Assert.Equal(new[] { typeof(InspectInvitationQuery), typeof(AcceptInvitationCommand), typeof(GetOwnInvitationResultQuery) }
            .OrderBy(type => type.FullName, StringComparer.Ordinal), entry.Select(policy => policy.RequestType));
        Assert.All(entry, policy =>
        {
            Assert.Null(policy.RequiredPermission);
            Assert.Empty(policy.Alternatives);
            Assert.Equal(OperationReadScope.Scoped, policy.ReadScope);
        });
        Assert.Equal(typeof(GrantOwnMembershipFieldConsentCommand),
            Assert.Single(catalog.All, policy => policy.Kind == OperationPolicyKind.OwnFieldConsentGrant).RequestType);
        Assert.Equal(new[] { typeof(WithdrawOwnMembershipFieldConsentCommand), typeof(ReadOwnWithdrawnFieldConsentReceiptQuery), typeof(ListOwnFieldConsentScopesQuery), typeof(ListOwnMembershipFieldConsentsQuery) }
            .OrderBy(type => type.FullName, StringComparer.Ordinal),
            catalog.All.Where(policy => policy.Kind == OperationPolicyKind.OwnConsentEntry).Select(policy => policy.RequestType));
        Assert.Equal(58, catalog.All.Count(policy => policy.Kind == OperationPolicyKind.FiniteTrusted));
        var admission = Assert.Single(catalog.All, policy => policy.Kind == OperationPolicyKind.NativeSessionAdmission);
        Assert.Equal(typeof(AdmitNativeSessionScopeCommand), admission.RequestType);
        Assert.Null(admission.RequiredPermission);
        Assert.Equal(OperationReadScope.Scoped, admission.ReadScope);
        Assert.Equal(10, catalog.Definitions.Count(definition => definition.Assignable));
        Assert.Equal(4, catalog.Definitions.Count(definition => !definition.Assignable));
        Assert.DoesNotContain(catalog.Definitions, definition => definition.Definition.Scope == PermissionScope.Platform);
        foreach (var policy in catalog.All)
        {
            Assert.True(catalog.TryGet(policy.RequestType, out var frozen));
            Assert.Same(policy, frozen);
        }
        Assert.Equal(2, catalog.All.Count(policy => policy.TrustedEventHandlerType is not null));
    }

    [Theory]
    [InlineData("duplicate-request")]
    [InlineData("duplicate-id")]
    [InlineData("duplicate-definition")]
    [InlineData("unknown-definition")]
    [InlineData("public-assignable")]
    [InlineData("protected-virtual")]
    [InlineData("platform")]
    public void Conflicting_or_unregistered_metadata_never_freezes_as_authority(string variant)
    {
        var pair = new PermissionDefinition(PermissionScope.Tenant, "identity.example.read");
        var registration = new PermissionRegistration(pair, Assignable: true);
        var source = new Source([registration], [OperationPolicy.ForProtected<Example>("identity.example.one", pair)]);
        switch (variant)
        {
            case "duplicate-request": source.Policies = [.. source.Policies, OperationPolicy.ForProtected<Example>("identity.example.two", pair)]; break;
            case "duplicate-id": source.Policies = [.. source.Policies, OperationPolicy.ForProtected<Other>("identity.example.one", pair)]; break;
            case "duplicate-definition": source.Definitions = [registration, registration]; break;
            case "unknown-definition": source.Definitions = []; break;
            case "public-assignable": source.Policies = [OperationPolicy.ForPublic<Example>("identity.example.public", pair)]; break;
            case "protected-virtual": source.Definitions = [registration with { Assignable = false }]; break;
            case "platform": source.Definitions = [new(new(PermissionScope.Platform, "platform.example.read"), true)]; break;
        }
        Assert.Throws<InvalidOperationException>(() => new OperationPolicyCatalog([source]));
    }

    [Fact]
    public void Operator_acts_accept_only_the_operator_source_and_seed_acts_never_accept_it()
    {
        // ADR-0102 § 1: neither source is sufficient for the other's request. The operator source is the
        // single allowed source of each operator command, and no other policy in the catalogue lists it.
        var catalog = ProductionCatalog();
        Type[] operatorActs =
        [
            typeof(LearnStack.Modules.Tenancy.Application.Contracts.Tenant.OperatorProvisionTenantCommand),
            typeof(LearnStack.Modules.Tenancy.Application.Contracts.Tenant.OperatorMapHostCommand),
            typeof(LearnStack.Modules.Identity.Application.Contracts.OperatorActs.OperatorInitializeRoleCommand),
            typeof(LearnStack.Modules.Identity.Application.Contracts.OperatorActs.OperatorCreateFirstAdminCommand),
            typeof(LearnStack.Modules.Identity.Application.Contracts.OperatorActs.OperatorRecoverAdminCommand),
            typeof(LearnStack.Modules.Identity.Application.Contracts.OperatorActs.FanOutClosureCommand),
        ];

        foreach (var act in operatorActs)
        {
            Assert.True(catalog.TryGet(act, out var policy), act.Name);
            Assert.Equal(OperationPolicyKind.FiniteTrusted, policy.Kind);
            Assert.Equal(AuthorizationSourceKind.PlatformOperator, Assert.Single(policy.AllowedSources));
        }

        var withOperatorSource = catalog.All
            .Where(policy => policy.AllowedSources.Contains(AuthorizationSourceKind.PlatformOperator))
            .Select(policy => policy.RequestType)
            .ToArray();
        Assert.Equal(operatorActs.OrderBy(type => type.FullName, StringComparer.Ordinal), withOperatorSource);

        Type[] seedCounterparts =
        [
            typeof(LearnStack.Modules.Tenancy.Application.Contracts.Tenant.ProvisionTenantCommand),
            typeof(LearnStack.Modules.Tenancy.Application.Contracts.Tenant.MapHostToTenantCommand),
            typeof(LearnStack.Modules.Identity.Application.Contracts.Seeding.InitializeSeedRoleCommand),
            typeof(LearnStack.Modules.Identity.Application.Contracts.Seeding.CreateFirstSeedAdminMembershipCommand),
        ];
        foreach (var seed in seedCounterparts)
        {
            Assert.True(catalog.TryGet(seed, out var policy), seed.Name);
            Assert.DoesNotContain(AuthorizationSourceKind.PlatformOperator, policy.AllowedSources);
        }
    }

    [Fact]
    public void Inactive_definitions_remain_registered_without_acquiring_grants()
    {
        var pair = new PermissionDefinition(PermissionScope.Tenant, "identity.example.read", isActive: false);
        var policy = OperationPolicy.ForProtected<Example>("identity.example.read", pair);
        var catalog = new OperationPolicyCatalog([new Source([new(pair, true)], [policy])]);
        Assert.True(catalog.TryGetDefinition(pair.Scope, pair.Key, out var definition));
        Assert.False(definition.Definition.IsActive);
        Assert.Same(policy, Assert.Single(catalog.All));
    }

    private static OperationPolicyCatalog ProductionCatalog() => new([
        new TenancyOperationPolicySource(), new CustomizationOperationPolicySource(),
        new EducationOperationPolicySource(), new IdentityOperationPolicySource(), new BackgroundJobOperationPolicySource()]);

    private sealed record Example : IRequest<LearnStack.SharedKernel.Results.Result<LearnStack.SharedKernel.Results.None>>;
    private sealed record Other : IRequest<LearnStack.SharedKernel.Results.Result<LearnStack.SharedKernel.Results.None>>;
    private sealed class Source(IEnumerable<PermissionRegistration> definitions, IEnumerable<OperationPolicy> policies) : IOperationPolicySource
    {
        public IEnumerable<PermissionRegistration> Definitions { get; set; } = definitions;
        public IEnumerable<OperationPolicy> Policies { get; set; } = policies;
    }
}
