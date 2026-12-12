using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using FluentAssertions;
using LearnStack.Application.Jobs;
using LearnStack.Infrastructure.Jobs;
using LearnStack.SharedKernel.Tenancy;
using LearnStack.Tests.Integration.Database;
using LearnStack.Tools.Seeder;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace LearnStack.Tests.Integration.TenancyIdentity;

public sealed partial class TenantBffSessionTests
{
    [Fact]
    public async Task One_learner_keeps_two_tenant_profiles_through_refresh_and_Yoga_access_after_English_erasure()
    {
        await using var provider = await KeycloakFixture.StartAsync();
        using var admin = await provider.CreateAdminClientAsync();
        await using var database = await KeycloakIdentityDatabase.CreateAsync(publicDatabase, provider);
        await SeedAdministrationOriginsAsync(database);
        var english = SeedData.IdentityMemberships.Single(row => row.Identity.Tenant == SeedData.English && !row.IsFirstAdmin);
        var learner = english.Identity;
        var yoga = SeedData.Yoga;
        const string YogaName = "Yoga studio learner";
        var yogaMember = await database.AddMembershipAsync(yoga, learner.UserId, displayName: YogaName);
        var secret = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));
        var nativeSecret = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        await using var api = StartApi(database, secret, nativeSecret, provider);
        await using var native = await BffNativeDriver.StartAsync(RepositoryRoot(),
            NativeConfiguration(provider, database, api, secret, nativeSecret));

        using var browser = provider.Browser();
        var englishCookies = new BffWireCookies();
        var yogaCookies = new BffWireCookies();
        var first = await LoginAsync(native, browser, learner, KeycloakFixture.DemoPassword, englishCookies,
            api.Observed, "/portal");
        var second = await LoginAsync(native, browser, learner, KeycloakFixture.DemoPassword, yogaCookies,
            api.Observed, "/portal", selectedScope: (yoga, null));
        browser.BffFormCallbacks.Should().Be(1);
        browser.BffSsoCallbacks.Should().Be(1);
        RequirePrivateDifferent(englishCookies.Header, yogaCookies.Header);
        await AnonymousAsync(native, yoga, englishCookies);
        await AnonymousAsync(native, learner.Tenant, yogaCookies);

        var user = await admin.UserAsync(learner.Username);
        async Task<int> RefreshCountAsync()
        {
            var events = await admin.GetAsync("events?max=100&type=REFRESH_TOKEN");
            return events.EnumerateArray().Count(row => row.GetProperty("type").GetString() == "REFRESH_TOKEN"
                && row.GetProperty("userId").GetString() == user.GetProperty("id").GetString());
        }

        var before = await AuditCountsAsync(database);
        var refreshes = await RefreshCountAsync();
        await ExtendAsync(native, learner.Tenant, englishCookies, first, api.Observed);
        (await RefreshCountAsync()).Should().Be(refreshes + 1);
        second = await ExtendAsync(native, yoga, yogaCookies, second, api.Observed);
        (await RefreshCountAsync()).Should().Be(refreshes + 2);
        (await AuditCountsAsync(database)).Should().Equal(before, "ordinary refresh creates no admission event");
        var a = learner.Tenant.TenantId.Value;
        var b = yoga.TenantId.Value;
        AssertScopes(a, b, a, b);

        // The same tenantless web credential is valid for both admitted scopes. Only the selected
        // membership supplies profile values and the subject of the live self-erasure request.
        using var requester = provider.Browser();
        var authorization = await requester.AuthorizeAsync(learner.Username, KeycloakFixture.DemoPassword,
            "https://" + Host(learner.Tenant) + "/api/auth/callback/keycloak");
        authorization.Authorized.Should().BeTrue();
        var credential = await requester.RedeemAsync(authorization);
        credential.StatusCode.Should().Be(HttpStatusCode.OK);
        await AssertProfileAsync(learner.Tenant, english.DisplayName);
        await AssertProfileAsync(yoga, YogaName);
        await AssertStoredProfilesAsync(erased: false);
        using var filed = await NativeTenantRequestAsync(api, learner.Tenant, credential.AccessToken, secret, nativeSecret,
            HttpMethod.Post, "/api/v1/identity/me/data-requests/erasures", new { });
        filed.StatusCode.Should().Be(HttpStatusCode.Accepted);
        using var receipt = await JsonDocument.ParseAsync(await filed.Content.ReadAsStreamAsync());
        receipt.RootElement.GetProperty("status").GetString().Should().Be("scheduled");
        await ExecuteTenantErasureAsync(database, api, a, receipt.RootElement.GetProperty("id").GetGuid());

        var responses = api.AccountResponses.Responses.Count;
        var refused = await native.RequestAsync(Host(learner.Tenant), "/portal", englishCookies.Header);
        refused.Status.Should().Be(303);
        refused.Rendered.Should().BeFalse();
        api.AccountResponses.Responses.Skip(responses).Select(row => row.Status).Should().Equal([404]);
        await AnonymousAsync(native, learner.Tenant, englishCookies);
        var beforeRenewal = await RefreshCountAsync();
        await ExtendAsync(native, yoga, yogaCookies, second, api.Observed);
        (await RefreshCountAsync()).Should().Be(beforeRenewal + 1, "the surviving session still renews after erasure");
        await AssertYogaPortalAsync(yogaCookies);

        using var returning = provider.Browser();
        var fresh = new BffWireCookies();
        await LoginAsync(native, returning, learner, KeycloakFixture.DemoPassword, fresh,
            api.Observed, "/portal", selectedScope: (yoga, null));
        returning.BffFormCallbacks.Should().Be(1, "a new browser signs in again after erasure");
        await AssertYogaPortalAsync(fresh);
        AssertScopes(a, b, a, b, b, b, b, b);
        await AssertProfileAsync(yoga, YogaName);
        await AssertStoredProfilesAsync(erased: true);
        await native.CompleteAsync();

        void AssertScopes(params Guid[] tenants)
        {
            var reads = api.Observed.Reads.Where(row => row.Actor is not null).ToArray();
            reads.Select(row => row.Tenant).Should().Equal(tenants);
            reads.Should().OnlyContain(row => row.Actor == learner.UserId.Value && row.Tenant == row.HostTenant
                && row.Organization == null && row.HostOrganization == null
                && row.Origin == TenantContextOrigin.HostAndNativeSessionScope);
        }

        async Task AssertYogaPortalAsync(BffWireCookies cookies)
        {
            var page = await native.RequestAsync(Host(yoga), "/portal/profile", cookies.Header);
            page.Status.Should().Be(200);
            page.PageReady.Should().BeTrue();
            page.PrivateFree.Should().BeTrue();
        }

        async Task AssertProfileAsync(SeedTenant tenant, string expected)
        {
            using var response = await NativeTenantRequestAsync(api, tenant, credential.AccessToken, secret, nativeSecret,
                HttpMethod.Get, "/api/v1/identity/me/profile");
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            using var profile = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
            RequirePrivateEqual(profile.RootElement.GetProperty("displayName").GetString(), expected);
        }

        async Task AssertStoredProfilesAsync(bool erased)
        {
            await using var app = await DataExportTestKit.OpenAppAsync(database.AppConnectionString);
            foreach (var tenant in new[] { a, b })
            {
                await using var transaction = await app.BeginTransactionAsync();
                await IdentityMembershipFixture.ScopeAsync(app, transaction, tenant);
                var expectedMember = tenant == a ? english.MembershipId : yogaMember;
                var status = await IdentityMembershipFixture.ScalarAsync<string>(app, transaction, """
                    SELECT status FROM public.memberships WHERE id=@member AND user_id=@actor
                    """, ("member", expectedMember), ("actor", learner.UserId.Value));
                status.Should().Be(tenant == a && erased ? "Revoked" : "Active");
                // Both real IDs in both directions. No tenant predicate or membership join can hide a profile leak.
                await using var query = new NpgsqlCommand("""
                    SELECT membership_id, display_name, preferred_locale
                    FROM public.membership_profiles WHERE membership_id IN (@english, @yoga)
                    """, app, transaction);
                query.Parameters.AddWithValue("english", english.MembershipId);
                query.Parameters.AddWithValue("yoga", yogaMember);
                await using var rows = await query.ExecuteReaderAsync();
                (await rows.ReadAsync()).Should().BeTrue();
                rows.GetGuid(0).Should().Be(expectedMember);
                if (tenant == a && erased)
                {
                    rows.IsDBNull(1).Should().BeTrue();
                    rows.IsDBNull(2).Should().BeTrue();
                }
                else
                {
                    RequirePrivateEqual(rows.GetString(1), tenant == a ? english.DisplayName : YogaName);
                    rows.GetString(2).Should().Be("en");
                }
                (await rows.ReadAsync()).Should().BeFalse("the other tenant's profile must be invisible");
            }
        }
    }

    private static async Task ExecuteTenantErasureAsync(IdentityPublicReadFixture database, ApiHost api,
        Guid tenant, Guid request)
    {
        // Use the erasure suite's clock seam and due job equivalent for the scheduled 24-hour window.
        await DataErasureTestKit.BackdateAsync(database.MigrationConnectionString, tenant, null, request);
        var job = await BackgroundJobRuntimeRows.InsertAsync(database.AppConnectionString,
            "identity.data_erasure_tenant.v1", tenant: tenant, parameters: DataErasureTestKit.Parameters(request));
        var executor = api.Factory.Services.GetRequiredService<JobExecutor>();
        var start = await executor.ExecuteAsync(await DataExportTestKit.RoutingClaim.ClaimAsync(
            database.OutboxConnectionString, job), BackgroundJobTestRun.Create());
        start.Outcome.Should().Be(JobStartExecutionOutcome.Started);
        var receipt = start.Receipt!;
        var result = await executor.ExecuteBusinessAsync(receipt, receipt.Run.OpenBoundary(BackgroundJobCheckpointKind.Transactional));
        result.CommitAcknowledged.Should().BeTrue("disposition {0}, code {1}", result.Decision.Disposition, result.Decision.ErrorCode);
    }
}
