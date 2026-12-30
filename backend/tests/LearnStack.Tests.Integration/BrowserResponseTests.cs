using System.Net;
using System.Text.Json;
using FluentAssertions;
using LearnStack.Api.Common;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace LearnStack.Tests.Integration;

public sealed class BrowserResponseTests(ProductionHostFixture fixture) : IClassFixture<ProductionHostFixture>
{
    [Theory]
    [InlineData("/healthz")]
    [InlineData("/openapi/v1.json")]
    [InlineData("/missing")]
    [InlineData("/api/platform/v1/unknown")]
    public async Task Policy_Applies_To_Success_And_Early_Refusal(string path)
    {
        using var client = fixture.CreateClient();
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative));
        var headers = response.Headers;
        headers.Contains("Strict-Transport-Security").Should().BeFalse();
        headers.GetValues("X-Content-Type-Options").Should().Equal("nosniff");
        headers.GetValues("X-Frame-Options").Should().Equal("DENY");
        headers.GetValues("Referrer-Policy").Should().Equal("strict-origin-when-cross-origin");
        headers.GetValues("Cross-Origin-Opener-Policy").Should().Equal("same-origin");
        headers.GetValues("Cross-Origin-Resource-Policy").Should().Equal("same-site");
        headers.GetValues("Permissions-Policy").Single().Should().Contain("microphone=()").And.Contain("camera=()");
        headers.GetValues("Content-Security-Policy").Single().Should().Contain("default-src 'none'");
        if (path.StartsWith("/api/platform", StringComparison.Ordinal)) (headers.CacheControl?.NoStore).Should().BeTrue();
    }

    [Fact]
    public void Correlation_is_stable_without_a_request_activity()
    {
        var active = System.Diagnostics.Activity.Current;
        try
        {
            System.Diagnostics.Activity.Current = null;
            var context = new DefaultHttpContext { TraceIdentifier = "server-request" };
            var first = CorrelationHeaderMiddleware.Resolve(context);
            System.Diagnostics.ActivityContext.TryParse(first, null, out _).Should().BeTrue();
            using var child = new System.Diagnostics.Activity("nested").Start();
            ProblemDetailsFactory.ForStatus(400, context).Extensions["correlationId"].Should().Be(first);
            CorrelationHeaderMiddleware.Resolve(context).Should().Be(first);
        }
        finally { System.Diagnostics.Activity.Current = active; }
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, false)]
    public void Hsts_Requires_Both_Production_And_Https(bool production, bool https, bool expected)
    {
        var context = new DefaultHttpContext();
        context.Request.IsHttps = https;
        BrowserResponseHeaders.Apply(context, production);
        context.Response.Headers.StrictTransportSecurity.ToString().Should().Be(
            expected ? "max-age=31536000; includeSubDomains; preload" : "");
    }

    [Fact]
    public async Task Production_middleware_adds_hsts_to_direct_https_responses_only()
    {
        await using var production = fixture.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(Environments.Production);
            builder.UseSetting("Deployment:Mode", "SelfHostedOnline");
            builder.UseSetting("Tenancy:PlatformHosts:0", "localhost");
            builder.UseSetting("Authentication:Tenant:Issuer", "https://identity.example/realms/learnstack");
        });
        using var client = production.CreateClient();
        using var secure = await client.GetAsync(new Uri("https://localhost/healthz"));
        secure.EnsureSuccessStatusCode();
        secure.Headers.GetValues("Strict-Transport-Security").Should().Equal("max-age=31536000; includeSubDomains; preload");
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("http://localhost/healthz"));
        request.Headers.Add("X-Forwarded-Proto", "https");
        using var direct = await client.SendAsync(request);
        direct.EnsureSuccessStatusCode();
        direct.Headers.Contains("Strict-Transport-Security").Should().BeFalse();
    }

    [Fact]
    public async Task Console_Scripts_Use_A_Fresh_Nonce_For_Each_Document()
    {
        using var client = fixture.CreateClient();
        var first = await ReadAsync();
        (await ReadAsync()).Should().NotBe(first);

        async Task<string> ReadAsync()
        {
            using var response = await client.GetAsync(new Uri("/docs/", UriKind.Relative));
            response.EnsureSuccessStatusCode();
            (response.Headers.CacheControl?.NoStore).Should().BeTrue();
            var policy = response.Headers.GetValues("Content-Security-Policy").Single();
            var nonce = policy.Split("script-src 'nonce-", StringSplitOptions.None).Last().Split('\'')[0];
            nonce.Should().NotBeEmpty();
            var html = await response.Content.ReadAsStringAsync();
            html.Should().Contain("\"telemetry\":false")
                .And.Contain("\"agent\":{\"disabled\":true}")
                .And.Contain("\"mcp\":{\"disabled\":true}");
            var scripts = html.Split("<script", StringSplitOptions.None).Skip(1).ToArray();
            scripts.Should().NotBeEmpty();
            foreach (var script in scripts) script.Split('>')[0].Should().Contain($"nonce=\"{nonce}\"");
            return policy;
        }
    }

    [Fact]
    public async Task Data_Request_Routes_Include_Bodyless_Head_And_No_Store_On_Refusal()
    {
        const string entry = "/api/v1/identity/data-request-entry/";
        const string own = "/api/v1/identity/me/data-requests";
        // Retained entry constructs the request scope even for an early refusal.
        // No connection should open. A missing setting would turn the refusal into a 500.
        await using var host = fixture.WithWebHostBuilder(builder => builder.UseSetting(
            "ConnectionStrings:Default", "Host=127.0.0.1;Port=1;Database=unopened;Username=learnstack_app;Timeout=1"));
        using var client = host.CreateClient();
        using var schema = JsonDocument.Parse(await client.GetStringAsync(new Uri("/openapi/v1.json", UriKind.Relative)));
        var paths = schema.RootElement.GetProperty("paths").EnumerateObject().Select(p => p.Name)
            .Where(p => p.StartsWith(entry, StringComparison.Ordinal) || p == own
                || p.StartsWith(own + "/", StringComparison.Ordinal)).ToArray();
        paths.Should().Contain([own, own + "/{id}", entry + "scope-label"]);
        paths.Count(p => p.EndsWith("/chunk-batches", StringComparison.Ordinal)).Should().Be(2);
        foreach (var template in paths)
        {
            var path = template.Replace("{id}", Guid.CreateVersion7().ToString("D"), StringComparison.Ordinal);
            AdministrationHttpSurface.IsPath(path).Should().BeTrue(path);
            using var request = new HttpRequestMessage(HttpMethod.Head, new Uri(path, UriKind.Relative));
            using var response = await client.SendAsync(request);
            if (template.StartsWith(entry, StringComparison.Ordinal))
            {
                // Retained entry conceals the operation before method disclosure.
                response.StatusCode.Should().Be(HttpStatusCode.NotFound, path);
                response.Content.Headers.Allow.Should().BeEmpty(path);
            }
            else
            {
                response.StatusCode.Should().Be(HttpStatusCode.MethodNotAllowed, path);
                // The three literal creation paths also match the GET /{id} template.
                string[] allowed = template switch
                {
                    own or own + "/{id}" => ["GET"],
                    own + "/exports" or own + "/erasures" or own + "/closures" => ["GET", "POST"],
                    _ => ["POST"],
                };
                response.Content.Headers.Allow.Should().BeEquivalentTo(allowed, path);
            }
            (response.Headers.CacheControl?.NoStore).Should().BeTrue(path);
            (await response.Content.ReadAsByteArrayAsync()).Should().BeEmpty();
        }
    }
}
