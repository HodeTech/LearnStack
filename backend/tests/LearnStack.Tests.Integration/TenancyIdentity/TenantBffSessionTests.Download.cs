using System.Security.Cryptography;
using FluentAssertions;
using LearnStack.SharedKernel.Identity;
using LearnStack.Tests.Integration.Database;
using LearnStack.Tools.Seeder;
using Microsoft.AspNetCore.WebUtilities;
using Xunit;

namespace LearnStack.Tests.Integration.TenancyIdentity;

public sealed partial class TenantBffSessionTests
{
    [Fact]
    public async Task Native_retained_download_rejects_an_interrupted_stream_and_restarts_all_64_MiB_in_one_entry()
    {
        await using var provider = await KeycloakFixture.StartAsync();
        using var admin = await provider.CreateAdminClientAsync();
        await using var database = await KeycloakIdentityDatabase.CreateAsync(publicDatabase, provider);
        await SeedAdministrationOriginsAsync(database);
        var membership = SeedData.IdentityMemberships.First(value => value.Identity.Tenant == SeedData.English
            && value.OrganizationId == null);
        var identity = membership.Identity;
        await SeedEntryPageMembershipsAsync(database, identity, [Guid.CreateVersion7()]);
        var bundle = await DataExportTestKit.StoreBundleAsync(database.AppConnectionString,
            identity.Tenant.TenantId.Value, null, identity.UserId.Value, membership.MembershipId, 64 * 1024 * 1024);
        var user = await admin.UserAsync(identity.Username);
        var subjectKey = IdentitySubjectKey.Compute(database.Registration.AuthorityId, user.GetProperty("id").GetString()!).Hex;
        var secret = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));
        var nativeSourceSecret = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        await using var api = StartApi(database, secret, nativeSourceSecret, provider);
        await using var native = await BffNativeDriver.StartAsync(RepositoryRoot(),
            NativeConfiguration(provider, database, api, secret, nativeSourceSecret));
        using var browser = provider.Browser();
        var cookies = new BffWireCookies();
        var host = Host(identity.Tenant);
        var csrf = await native.RequestAsync(host, "/api/auth/csrf");
        csrf.Status.Should().Be(200);
        cookies.Apply(csrf);
        var begin = await native.RequestAsync(host, "/api/auth/signin/keycloak", cookies.Header, "POST",
            Form("csrfToken", csrf.Data.GetProperty("csrfToken").GetString()!) + "&" + Form("returnTo", "/studio"));
        begin.Status.Should().Be(303);
        cookies.Apply(begin);
        var callback = await browser.CompleteBffLoginAsync(PrivateLocation(begin), identity.Username, KeycloakFixture.DemoPassword);
        var completed = await native.RequestAsync(host, callback.PathAndQuery, cookies.Header);
        completed.Status.Should().Be(303);
        cookies.Apply(completed);
        RequireCookieAbsent(completed.Cookies, value => value.StartsWith("__Host-ls-session=", StringComparison.Ordinal),
            "the download must use the retained entry");
        api.Faults.LoseSecondBatch();
        try
        {
            await native.DownloadBrowserAsync(host, cookies.Header, subjectKey, bundle.Sha256);
        }
        finally
        {
            output.WriteLine("Retained batch calls {0}, suppressed responses {1}", api.Faults.BatchCalls, api.Faults.Suppressed);
        }
        api.Faults.Suppressed.Should().Be(1, "the committed second response was lost");
        api.Faults.BatchCalls.Should().BeGreaterThanOrEqualTo(66, "two interrupted reads precede the 64 complete batches");
        api.AccountResponses.Responses.Should().BeEmpty("the browser never switched to a live session");
        await native.CompleteAsync();
    }
}
