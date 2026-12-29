using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using LearnStack.Api.Authentication;
using LearnStack.Infrastructure.MultiTenancy;
using LearnStack.Infrastructure.PlatformOperator;
using LearnStack.SharedKernel.Hosting;
using LearnStack.Tests.Integration.Database;
using LearnStack.SharedKernel.Platform;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.JsonWebTokens;
using Npgsql;
using Xunit;

namespace LearnStack.Tests.Integration.TenancyIdentity;

/// <summary>
/// What the pinned <c>learnstack-hub</c> realm actually issues to an operator, judged by the
/// same token profile the scheme and the rebind tool use (ADR-0101 § 2, § 3).
/// </summary>
/// <remarks>
/// <para>
/// A controlled issuer isolates protocol refusals in <see cref="PlatformOperatorHttpTests"/>; this
/// is the other half: the realm export, as shipped, emits an audience, a client, an <c>acr</c>
/// that shows the second factor, an <c>auth_time</c> and a lifetime inside the cap. A realm that
/// stopped doing any of these would pass every controlled-token case and fail here. The inspection
/// case also follows a real login through the API to the platform scope's persisted entry.
/// </para>
/// <para>
/// The shipped demo user must set up OTP at its first login, which a headless fixture cannot do,
/// so this case imports the same realm with that one user holding a known OTP credential.
/// Everything else is the file under <c>infra/keycloak/realms</c>.
/// </para>
/// </remarks>
[Trait(RequiresDocker.Key, RequiresDocker.Value)]
public sealed class PlatformOperatorRealmTests : IAsyncLifetime
{
    private const string OtpSecret = "JBSWY3DPEHPK3PXP";
    private const string Redirect = "http://127.0.0.1:8765/callback";
    private const string OperatorClient = "learnstack-operator";

    private KeycloakFixture _keycloak = null!;

    public async Task InitializeAsync()
    {
        var realm = JsonNode.Parse(await File.ReadAllTextAsync(KeycloakFixture.RealmPath("learnstack-hub")))!.AsObject();
        var user = realm["users"]!.AsArray()[0]!.AsObject();
        user["requiredActions"] = new JsonArray();
        // An operator created in the realm's console receives the realm's default roles, which carry the
        // account console's `manage-account`. The shipped demo user omits them, so the fixture adds them
        // to make the account-console cases below represent a normal operator account.
        user["realmRoles"]!.AsArray().Add("default-roles-learnstack-hub");
        user["credentials"]!.AsArray().Add(new JsonObject
        {
            ["type"] = "otp",
            ["userLabel"] = "fixture",
            ["secretData"] = JsonSerializer.Serialize(new { value = OtpSecret }),
            ["credentialData"] = JsonSerializer.Serialize(new
            {
                subType = "totp",
                digits = 6,
                period = 30,
                algorithm = "HmacSHA1",
                secretEncoding = "BASE32",
            }),
        });
        _keycloak = await KeycloakFixture.StartAsync(hubRealmJson: realm.ToJsonString());
    }

    public async Task DisposeAsync() => await _keycloak.DisposeAsync();

    [Fact]
    public async Task The_Operator_Client_Issues_A_Token_That_Meets_The_Operator_Profile()
    {
        var token = await OperatorTokenAsync();

        token.Issuer.Should().Be(_keycloak.IssuerFor("learnstack-hub"));
        token.Audiences.Should().Contain("learnstack-platform");
        token.GetPayloadValue<string>("azp").Should().Be(OperatorClient);
        token.Subject.Should().Be(LearnStack.Infrastructure.PlatformOperator.PlatformOperatorGrantOptions.DemoOperatorSubject,
            "the export pins the demo operator's subject so a Development grant can name it");
        (new DateTimeOffset(token.ValidTo, TimeSpan.Zero) - DateTimeOffset.FromUnixTimeSeconds(token.GetPayloadValue<long>("iat")))
            .Should().BeLessThanOrEqualTo(TimeSpan.FromMinutes(15), "the realm caps the operator client's access token");

        var settings = Settings(token.GetPayloadValue<string>("acr"));
        PlatformOperatorTokenProfile.TryRead(token, settings, DateTimeOffset.UtcNow, PlatformOperatorSettings.Executor, null, out var witness, out _)
            .Should().BeTrue("the token the realm issues is the token the scheme accepts");
        witness!.SubjectDigest.Should().Be(PlatformOperatorSubject.Digest(_keycloak.IssuerFor("learnstack-hub"), token.Subject));
    }

    [Fact]
    public async Task The_Realm_Operator_With_Delivery_Read_Inspects_The_Outbox_And_Is_Named_In_The_Scope_Entry()
    {
        await using var database = new PublicReadFixture();
        await database.InitializeAsync();
        var issuer = _keycloak.IssuerFor("learnstack-hub");
        using var client = database.ClientFor("localhost", services =>
        {
            // Trust the fixture CA for discovery and keys. The API owns validation, admission and inspection.
            services.Replace(ServiceDescriptor.Singleton(_ =>
                new PlatformOperatorBackchannel(KeycloakHttp.CreateHandler(_keycloak.RootCertificate))));
        }, builder =>
        {
            builder.UseSetting(TenantAuthenticationOptions.IssuerConfigurationKey, _keycloak.Issuer);
            builder.UseSetting("PlatformOperator:Issuer", issuer);
            builder.UseSetting("PlatformOperator:Grants:0:Subject", PlatformOperatorGrantOptions.DemoOperatorSubject);
            builder.UseSetting("PlatformOperator:Grants:0:Permissions:0", PlatformPermissions.DeliveryRead.Key);
        });

        var token = await OperatorTokenAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get,
            "/api/platform/v1/asynchronous-work/outbox-messages?limit=1&ticket=CHG-103");
        request.Headers.Authorization = new("Bearer", token.EncodedToken);
        using var response = await client.SendAsync(request);

        response.StatusCode.Should().Be(System.Net.HttpStatusCode.OK);
        var page = await response.Content.ReadFromJsonAsync<JsonElement>();
        page.GetProperty("items").GetArrayLength().Should().Be(0, "the seed has no dead letters");
        page.GetProperty("pageInfo").GetProperty("hasNext").GetBoolean().Should().BeFalse();

        // Same real operator and session. Delivery inspection does not admit personal-data inspection.
        using var other = new HttpRequestMessage(HttpMethod.Get, "/api/platform/v1/data-requests?limit=1&ticket=CHG-104");
        other.Headers.Authorization = new("Bearer", token.EncodedToken);
        using var refused = await client.SendAsync(other);
        refused.StatusCode.Should().Be(System.Net.HttpStatusCode.Forbidden);

        // The entry is the durable evidence of a read, even when the page is empty.
        await using var connection = await PostgresFixture.OpenAsync(database.PlatformConnectionString);
        await using var command = new NpgsqlCommand("""
            SELECT reason, correlation_id, metadata->'operator'
            FROM audit_log WHERE operation = @entry
            """, (NpgsqlConnection)connection);
        command.Parameters.AddWithValue("entry", PlatformAdminScope.EnterOperation);
        await using var row = await command.ExecuteReaderAsync();
        (await row.ReadAsync()).Should().BeTrue();
        row.GetString(0).Should().Be(PlatformOperations.DeliveryInspect.ReasonSlug);
        row.GetString(1).Should().NotBeNullOrWhiteSpace()
            .And.Be(TenantAuthenticationReconciliationTests.Correlation(response));
        using var metadata = JsonDocument.Parse(row.GetString(2));
        var actor = metadata.RootElement;
        actor.GetProperty("issuer").GetString().Should().Be(issuer);
        actor.GetProperty("subjectDigest").GetString().Should().Be(PlatformOperatorSubject.Digest(issuer, token.Subject));
        actor.GetProperty("kind").GetString().Should().Be("human");
        actor.GetProperty("acr").GetString().Should().Be("mfa");
        actor.GetProperty("executor").GetString().Should().Be(PlatformOperatorSettings.Executor);
        actor.GetProperty("ticket").GetString().Should().Be("CHG-103");
        (await row.ReadAsync()).Should().BeFalse("only the authorized inspection enters platform scope");
    }

    [Fact]
    public async Task The_Acr_Shows_The_Second_Factor_And_The_Shipped_Development_Config_Accepts_It()
    {
        var token = await OperatorTokenAsync();
        var acr = token.GetPayloadValue<string>("acr");

        var development = JsonDocument.Parse(await File.ReadAllTextAsync(
            Path.Combine(KeycloakFixture.RepositoryRoot(), "backend", "src", "LearnStack.Api", "appsettings.Development.json")));
        var accepted = development.RootElement.GetProperty("PlatformOperator").GetProperty("AcceptedAcr")
            .EnumerateArray().Select(value => value.GetString()).ToList();

        accepted.Should().Contain(acr, "Development configuration accepts exactly what the realm emits for MFA");
        token.TryGetPayloadValue<long>("auth_time", out _).Should().BeTrue();
    }

    [Fact]
    public async Task A_Token_From_The_Portal_Client_Does_Not_Meet_The_Operator_Profile()
    {
        // The Hub portal client shares the realm and the user, but not the audience, the
        // client allow-list or the step-up: it is not an operator credential for LearnStack.
        using var browser = _keycloak.Browser("learnstack-hub");
        var authorization = await browser.AuthorizeAsync(
            "demo-operator@learnstack.test", KeycloakFixture.OperatorPassword, "http://localhost:3100/callback",
            clientId: "learnstack-hub-web", otpCode: () => Task.FromResult(Totp()));
        authorization.Authorized.Should().BeTrue();
        var exchange = await browser.RedeemAsync(authorization, secret: null);
        exchange.StatusCode.Should().Be(System.Net.HttpStatusCode.OK);

        var token = new JsonWebToken(exchange.AccessToken);

        token.Audiences.Should().NotContain("learnstack-platform");
        PlatformOperatorTokenProfile.TryRead(token, Settings("mfa"), DateTimeOffset.UtcNow, PlatformOperatorSettings.Executor, null, out _, out _)
            .Should().BeFalse("a portal token carries neither the operator client nor the platform audience");
    }

    [Fact]
    public async Task A_Password_Only_Session_Cannot_Remove_The_Second_Factor_Through_The_Account_Console()
    {
        // The realm's browser flow asks for the second factor only when a level of two is requested, and
        // the account console asks for none, so a password alone opens a console session. If that session
        // could delete the authenticator, anyone holding the password could remove it and then enrol their
        // own at the next operator login. Pinned Keycloak refuses the removal; this keeps it that way.
        using var browser = _keycloak.Browser("learnstack-hub");
        var redirect = new Uri(_keycloak.BaseAddress, "realms/learnstack-hub/account/").AbsoluteUri;
        var authorization = await browser.AuthorizeAsync(
            "demo-operator@learnstack.test", KeycloakFixture.OperatorPassword, redirect,
            clientId: "account-console", scope: "openid", otpCode: null);
        authorization.Authorized.Should().BeTrue(
            "premise: the console accepts a password alone, so the removal below is what is being judged");

        var exchange = await browser.RedeemAsync(authorization, secret: null);
        exchange.StatusCode.Should().Be(System.Net.HttpStatusCode.OK);
        using var client = KeycloakHttp.Create(_keycloak.BaseAddress, _keycloak.RootCertificate);
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", exchange.AccessToken);
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        using var listing = await client.GetAsync("realms/learnstack-hub/account/credentials");
        listing.StatusCode.Should().Be(System.Net.HttpStatusCode.OK, "premise: the session can manage credentials at all");
        var otpIds = JsonNode.Parse(await listing.Content.ReadAsStringAsync())!.AsArray()
            .SelectMany(group => group!["userCredentialMetadatas"]!.AsArray())
            .Select(metadata => metadata!["credential"]!)
            .Where(credential => credential["type"]!.GetValue<string>() == "otp")
            .Select(credential => credential["id"]!.GetValue<string>())
            .ToList();
        otpIds.Should().NotBeEmpty("premise: the fixture user has an authenticator to try to remove");

        foreach (var id in otpIds)
        {
            using var removal = await client.DeleteAsync("realms/learnstack-hub/account/credentials/" + id);
            removal.StatusCode.Should().NotBe(System.Net.HttpStatusCode.NoContent,
                "a password-only console session must not remove the authenticator");
        }
    }

    [Fact]
    public async Task A_Password_Only_Login_Is_Asked_For_The_Existing_Factor_Before_A_New_Authenticator_Is_Offered()
    {
        // The other way round the second factor: an account-console login that asks, in the same request,
        // to set up an authenticator. For an operator who already has one, pinned Keycloak asks for the
        // existing code first. If the password alone reached the set-up form, whoever holds the password
        // could enrol a device of their own and obtain `mfa`.
        using var browser = _keycloak.Browser("learnstack-hub");
        var redirect = new Uri(_keycloak.BaseAddress, "realms/learnstack-hub/account/").AbsoluteUri;

        var authorization = await browser.AuthorizeAsync(
            "demo-operator@learnstack.test", KeycloakFixture.OperatorPassword, redirect,
            clientId: "account-console", scope: "openid", otpCode: null,
            extraQuery: new Dictionary<string, string> { ["kc_action"] = "CONFIGURE_TOTP" });

        authorization.Error.Should().NotBe("mfa_action_required", "the set-up form is not reachable with the password alone");
        authorization.Authorized.Should().BeFalse();
        authorization.MfaChallenged.Should().BeTrue("the existing authenticator is asked for first");
    }

    private async Task<JsonWebToken> OperatorTokenAsync()
    {
        using var browser = _keycloak.Browser("learnstack-hub");
        var authorization = await browser.AuthorizeAsync(
            "demo-operator@learnstack.test", KeycloakFixture.OperatorPassword, Redirect,
            clientId: OperatorClient, scope: "openid", otpCode: () => Task.FromResult(Totp()));
        authorization.Authorized.Should().BeTrue("password, then the one-time password, completes the step-up");
        authorization.MfaChallenged.Should().BeTrue("the operator flow asks for the second factor on every login");
        var exchange = await browser.RedeemAsync(authorization, secret: null);
        exchange.StatusCode.Should().Be(System.Net.HttpStatusCode.OK);
        return new JsonWebToken(exchange.AccessToken);
    }

    private PlatformOperatorSettings Settings(params string[] acr)
    {
        var values = new Dictionary<string, string?>
        {
            ["PlatformOperator:Issuer"] = _keycloak.IssuerFor("learnstack-hub"),
            ["PlatformOperator:AuthorizedParties:0"] = OperatorClient,
        };
        for (var index = 0; index < acr.Length; index++)
        {
            values[$"PlatformOperator:AcceptedAcr:{index}"] = acr[index];
        }

        return PlatformOperatorSettings.FromConfiguration(
            new ConfigurationBuilder().AddInMemoryCollection(values).Build(), DeploymentMode.Development)!;
    }

    /// <summary>RFC 6238, HMAC-SHA1, six digits, thirty seconds; the realm accepts one step either side.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA5350:Do Not Use Weak Cryptographic Algorithms",
        Justification = "RFC 6238 TOTP is defined over HMAC-SHA1; this generates the fixture user's one-time code.")]
    private static string Totp()
    {
        var key = Base32(OtpSecret);
        var counter = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30;
        var message = BitConverter.GetBytes(counter);
        if (BitConverter.IsLittleEndian)
        {
            Array.Reverse(message);
        }

        var hash = HMACSHA1.HashData(key, message);
        var offset = hash[^1] & 0x0F;
        var binary = ((hash[offset] & 0x7F) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        return (binary % 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
    }

    private static byte[] Base32(string value)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bytes = new List<byte>();
        var buffer = 0;
        var bits = 0;
        foreach (var character in value.TrimEnd('='))
        {
            buffer = (buffer << 5) | alphabet.IndexOf(character, StringComparison.Ordinal);
            bits += 5;
            if (bits >= 8)
            {
                bytes.Add((byte)(buffer >> (bits - 8)));
                bits -= 8;
            }
        }

        return [.. bytes];
    }
}
