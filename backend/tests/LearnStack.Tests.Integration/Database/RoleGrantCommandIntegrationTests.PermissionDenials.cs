using LearnStack.Application.Authorization;
using LearnStack.Modules.Customization.Application.Authorization;
using LearnStack.Modules.Identity.Application.Contracts.Memberships;
using LearnStack.Modules.Identity.Domain;
using LearnStack.SharedKernel.Identifiers;
using LearnStack.SharedKernel.Permissions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static LearnStack.Tests.Integration.Database.IdentityMembershipFixture;

namespace LearnStack.Tests.Integration.Database;

public sealed partial class RoleGrantCommandIntegrationTests
{
    public static TheoryData<PermissionScope, string> AssignablePermissions()
    {
        var cases = new TheoryData<PermissionScope, string>();
        foreach (var permission in IdentityRoleRelease.Current.Definitions.Where(definition => definition.IsActive))
            cases.Add(permission.Scope, permission.Key);
        Assert.NotEmpty(cases);
        return cases;
    }

    [Theory]
    [MemberData(nameof(AssignablePermissions))]
    public async Task Every_released_permission_refuses_a_covered_member_without_the_grant(PermissionScope scope, string key)
    {
        var organization = scope == PermissionScope.Organization ? SchemaFixture.OrgA1 : (Guid?)null;
        var member = await fixture.AddMemberAsync(organization,
            organization is null ? BuiltInRoleKey.Instructor : BuiltInRoleKey.OrgInstructor);
        var correlation = "capability-" + Guid.NewGuid().ToString("N");
        await using var harness = await RoleGrantPipelineHarness.CreateAsync(fixture.AppConnectionString,
            Authority, TenantId.From(SchemaFixture.TenantA), UserId.From(member.Actor), correlation,
            organization is null ? null : OrganizationId.From(organization.Value),
            services => services.AddSingleton<IOperationPolicySource, CustomizationOperationPolicySource>());

        var catalog = harness.Services.GetRequiredService<IOperationPolicyCatalog>();
        Assert.True(catalog.TryGetDefinition(scope, key, out var permission));
        Assert.True(permission.Assignable);
        // Pick a real single-permission alternative. Missing a second part of
        // a conjunction or the wrong organization must not explain the denial.
        var policy = catalog.All.First(candidate => candidate.Kind == OperationPolicyKind.Protected
            && (!candidate.RequiresOrganization || organization is not null)
            && (!candidate.RequiresOrglessWrite || organization is null)
            && candidate.Alternatives.Any(clause => clause.RequiredPermissions is [var required]
                && required == permission.Definition));

        // Exercise admission directly, including permissions without a public
        // route. Endpoint selection and bearer authentication have separate proofs.
        var coordinator = harness.Services.GetRequiredService<OperationAuthorizationCoordinator>();
        var covered = await coordinator.CheckHttpAsync(typeof(GetOwnMembershipProfileQuery), new object());
        Assert.True(covered.IsSuccess);
        var denied = await coordinator.CheckHttpAsync(policy.RequestType, new object());
        Assert.Equal("forbidden", denied.Error?.Code);
        Assert.False(harness.Unit.HasActiveTransaction);
    }
}
