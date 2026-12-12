using FluentAssertions;
using LearnStack.Tools.Seeder;
using Microsoft.AspNetCore.WebUtilities;

namespace LearnStack.Tests.Integration.TenancyIdentity;

public sealed partial class TenantBffSessionTests
{
    // The entry journey has already authenticated this real Keycloak browser and published its first session.
    // A separate local browser binding on the same device proves SSO is available before forcing interaction.
    private async Task AssertRetainedContinuationAsync(BffNativeDriver native, KeycloakFixture provider,
        KeycloakBrowserFlow browser, SeedIdentity identity)
    {
        var host = Host(identity.Tenant);
        var cookies = new BffWireCookies();
        var csrf = await native.RequestAsync(host, "/api/auth/csrf");
        csrf.Status.Should().Be(200);
        cookies.Apply(csrf);
        var begin = await native.RequestAsync(host, "/api/auth/signin/keycloak", cookies.Header, "POST",
            Form("csrfToken", csrf.Data.GetProperty("csrfToken").GetString()!));
        begin.Status.Should().Be(303);
        cookies.Apply(begin);
        var formCallbacks = browser.BffFormCallbacks;
        var ssoCallbacks = browser.BffSsoCallbacks;
        var callback = await browser.CompleteBffLoginAsync(PrivateLocation(begin), identity.Username, KeycloakFixture.DemoPassword);
        browser.BffSsoCallbacks.Should().Be(ssoCallbacks + 1, "the ordinary control must actually reuse the provider session");
        browser.BffFormCallbacks.Should().Be(formCallbacks);
        var authorized = await native.RequestAsync(host, callback.PathAndQuery, cookies.Header);
        authorized.Status.Should().Be(303);
        cookies.Apply(authorized);
        var original = cookies.Header;
        var prior = await native.RequestAsync(host, "/api/auth/entry", original);
        prior.Status.Should().Be(200);
        var token = prior.Data.GetProperty("csrfToken").GetString()!;
        var form = Form("csrfToken", token) + "&activity=consents";
        var preparation = await native.RequestAsync(host, "/account/activity", original);
        preparation.Status.Should().Be(200);
        preparation.PrivateFree.Should().BeTrue();
        preparation.Cache.Should().Be("no-store");
        RequireCookiesEmpty(preparation.Cookies);

        // A real second visitor can authenticate successfully but cannot succeed the first person's entry.
        using var visitor = provider.Browser();
        var other = SeedData.IdentityUsers.First(person => person.Username != identity.Username);
        var wrong = await ChallengeAsync();
        var otherCallback = await visitor.CompleteBffLoginAsync(wrong, other.Username, KeycloakFixture.DemoPassword);
        var refused = await native.RequestAsync(host, otherCallback.PathAndQuery, cookies.Header);
        refused.Status.Should().Be(303);
        (refused.Location == "https://" + host + "/api/auth/signin").Should().BeTrue();
        RequireCookieAbsent(refused.Cookies, value => value.StartsWith("__Host-ls-entry=", StringComparison.Ordinal));
        refused.PrivateFree.Should().BeTrue();
        cookies.Apply(refused);
        (cookies.Header == original).Should().BeTrue();

        var interactive = await ChallengeAsync();
        var nextCallback = await browser.CompleteBffLoginAsync(interactive, identity.Username, KeycloakFixture.DemoPassword);
        browser.BffFormCallbacks.Should().Be(formCallbacks + 1, "the same SSO browser must complete an actual login form");
        browser.BffSsoCallbacks.Should().Be(ssoCallbacks + 1, "a provider session alone cannot renew the retained entry");
        var challengeCookies = cookies.Header;
        var completed = await native.RequestAsync(host, nextCallback.PathAndQuery, challengeCookies);
        completed.Status.Should().Be(303);
        (completed.Location == "https://" + host + "/account/consents").Should().BeTrue(
            "only fresh signed authentication with the same subject and distinct API-validated credential can reopen the fixed view");
        completed.PrivateFree.Should().BeTrue();
        RequireCookiePresent(completed.Cookies, value => value.StartsWith("__Host-ls-entry=", StringComparison.Ordinal));
        RequireCookieAbsent(completed.Cookies, value => value.StartsWith("__Host-ls-session=", StringComparison.Ordinal));
        cookies.Apply(completed);
        (cookies.Header != original).Should().BeTrue();
        var recovered = await native.RequestAsync(host, "/account/consents", cookies.Header);
        recovered.Status.Should().Be(200);
        recovered.Data.GetProperty("historyProtected").GetBoolean().Should().BeTrue();
        recovered.PrivateFree.Should().BeTrue();
        var replay = await native.RequestAsync(host, nextCallback.PathAndQuery, challengeCookies);
        replay.Status.Should().Be(400);
        RequireCookiesEmpty(replay.Cookies);
        var retired = await native.RequestAsync(host, "/api/auth/entry/continue", original, "POST", form);
        retired.Status.Should().Be(303);
        (retired.Location == "https://" + host + "/api/auth/signin").Should().BeTrue();
        RequireCookiesEmpty(retired.Cookies);
        var fresh = await native.RequestAsync(host, "/api/auth/entry", cookies.Header);
        fresh.Status.Should().Be(200);
        (fresh.Data.GetProperty("csrfToken").GetString() != token).Should().BeTrue();
        var elapsed = fresh.Data.GetProperty("expiresAt").GetInt64() - prior.Data.GetProperty("expiresAt").GetInt64();
        elapsed.Should().BeInRange(1, 300_000);
        output.WriteLine("Retained native HTTPS continuation: warm SSO control, required login form, second visitor refusal, fresh owner, prior retirement and one-use callback verified.");

        async Task<Uri> ChallengeAsync()
        {
            var start = await native.RequestAsync(host, "/api/auth/entry/continue", cookies.Header, "POST", form);
            start.Status.Should().Be(303);
            start.PrivateFree.Should().BeTrue();
            cookies.Apply(start);
            var authorization = PrivateLocation(start);
            var query = QueryHelpers.ParseQuery(authorization.Query);
            (query.GetValueOrDefault("prompt") == "login" && query.GetValueOrDefault("max_age") == "0")
                .Should().BeTrue("each challenge must request user interaction");
            // Keycloak signs whole seconds. A human would normally take longer than this to submit a form.
            await Task.Delay(TimeSpan.FromMilliseconds(1_100));
            return authorization;
        }
    }
}
