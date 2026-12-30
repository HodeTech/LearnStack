using System.Text;
using LearnStack.Api.Common;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace LearnStack.Tests.Unit.Api.Common;

public sealed class AdministrationHttpInputTests
{
    [Theory]
    [InlineData("{\"displayName\":null,\"preferredLocale\":null}", true)]
    [InlineData("{\"preferredLocale\":\"tr\",\"displayName\":\"Example\"}", true)]
    [InlineData("{\"displayName\":null}", false)]
    [InlineData("{\"DisplayName\":null,\"preferredLocale\":null}", false)]
    [InlineData("{\"displayName\":null,\"preferredLocale\":null,\"other\":0}", false)]
    [InlineData("{\"displayName\":null,\"displayName\":\"later\",\"preferredLocale\":null}", false)]
    [InlineData("{\"displayName\":null,\"preferredLocale\":null,}", false)]
    [InlineData("[{\"displayName\":null,\"preferredLocale\":null}]", false)]
    [InlineData("null", false)]
    public async Task Exact_object_shape_preserves_missing_unknown_and_duplicate_evidence(string json, bool valid)
    {
        var http = Http(json);
        using var parsed = await AdministrationHttpInput.ReadObjectAsync(http, "displayName", "preferredLocale");
        Assert.Equal(valid, parsed is not null);
        Assert.Equal(0, http.Request.Body.Position);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Inclusive_UTF8_body_bound_counts_actual_bytes_even_without_content_length(bool declared)
    {
        var http = Http("{}" + new string(' ', AdministrationHttpInput.MaxBodyBytes - 2));
        http.Request.ContentLength = declared ? AdministrationHttpInput.MaxBodyBytes : null;
        using var accepted = await AdministrationHttpInput.ReadObjectAsync(http);
        Assert.NotNull(accepted);
        http = Http("{}" + new string(' ', AdministrationHttpInput.MaxBodyBytes - 2) + "é");
        http.Request.ContentLength = declared ? AdministrationHttpInput.MaxBodyBytes + 2 : null;
        var failure = await Assert.ThrowsAsync<BadHttpRequestException>(() => AdministrationHttpInput.ReadObjectAsync(http));
        Assert.Equal(413, failure.StatusCode);
        Assert.DoesNotContain("é", failure.Message, StringComparison.Ordinal);
        Assert.Equal(0, http.Request.Body.Position);
    }

    [Theory]
    [InlineData("application/json; charset=utf-8", true)]
    [InlineData("application/json; charset=\"utf-8\"", true)]
    [InlineData("application/json; charset=utf-16", false)]
    [InlineData("text/plain", false)]
    [InlineData("application/merge-patch+json", false)]
    public async Task Body_media_type_is_exact_UTF8_JSON(string type, bool valid)
    {
        var http = Http("{}");
        http.Request.ContentType = type;
        using var parsed = await AdministrationHttpInput.ReadObjectAsync(http);
        Assert.Equal(valid, parsed is not null);
    }

    [Fact]
    public async Task Invalid_UTF8_and_unpaired_escaped_surrogates_never_enter_text_fields()
    {
        var http = Http("{}");
        http.Request.Body = new MemoryStream([0x7b, 0x22, 0xff, 0x22, 0x3a, 0x30, 0x7d]);
        using var invalid = await AdministrationHttpInput.ReadObjectAsync(http);
        Assert.Null(invalid);
        http = Http("{\"displayName\":\"\\uD800\",\"preferredLocale\":null}");
        using var parsed = await AdministrationHttpInput.ReadObjectAsync(http, "displayName", "preferredLocale");
        Assert.NotNull(parsed);
        Assert.False(AdministrationHttpInput.TryText(parsed.RootElement, "displayName", true, 128, out _));
    }

    [Theory]
    [InlineData("?limit=101", true, 100)]
    [InlineData("?limit=20", true, 20)]
    [InlineData("?limit=020", false, 0)]
    [InlineData("?limit=0", false, 0)]
    [InlineData("?limit=+1", false, 0)]
    [InlineData("?limit=2147483648", true, 100)]
    [InlineData("?limit=9999999999999999999999999", true, 100)]
    [InlineData("?limit=111111111111111x", false, 0)]
    [InlineData("?limit=1&limit=1", false, 0)]
    [InlineData("?cursor=", false, 0)]
    [InlineData("?cursor=abc&cursor=abc", false, 0)]
    [InlineData("?organizationId=foreign", false, 0)]
    [InlineData("?Limit=20", false, 0)]
    public void Pagination_accepts_only_single_canonical_bounded_fields(string query, bool valid, int expected)
    {
        var request = new DefaultHttpContext().Request;
        request.QueryString = new QueryString(query);
        Assert.Equal(valid, AdministrationHttpInput.TryPage(request, out _, out var limit, out var invalidField));
        if (!valid)
        {
            var expectedField = query.StartsWith("?limit=", StringComparison.Ordinal) ? "limit"
                : query.StartsWith("?cursor=", StringComparison.Ordinal) ? "cursor" : null;
            Assert.Equal(expectedField, invalidField);
            var refusal = AdministrationHttpInput.Invalid(invalidField);
            Assert.Equal(400, refusal.StatusCode);
            Assert.Equal("validation_failed", refusal.Error.Code);
            if (expectedField is null) Assert.Null(refusal.Error.Details);
            else
            {
                var detail = Assert.Single(refusal.Error.Details!);
                Assert.Equal(expectedField, detail.Key);
                Assert.Equal(ModelBindingProblemDetails.FieldMessageKey, Assert.Single(detail.Value).Key);
            }
        }
        if (valid) Assert.Null(invalidField);
        if (valid) Assert.Equal(expected, limit);
    }

    [Theory]
    [InlineData("018f4d40-0000-7000-8000-000000000011", true)]
    [InlineData("018F4D40-0000-7000-8000-000000000011", false)]
    [InlineData("018f4d40-0000-4000-8000-000000000011", false)]
    [InlineData("018f4d40-0000-7000-f000-000000000011", false)]
    [InlineData("00000000-0000-7000-8000-000000000001", false)]
    [InlineData("00000000-0000-7000-8000-000000000002", false)]
    [InlineData("{018f4d40-0000-7000-8000-000000000011}", false)]
    public void Identifiers_are_canonical_nonreserved_RFC_UUIDv7(string text, bool valid) =>
        Assert.Equal(valid, AdministrationHttpInput.TryId(text, out _));

    [Theory]
    [InlineData("{\"grants\":[]}", true)]
    [InlineData("{\"grants\":[{\"scope\":\"Tenant\",\"key\":\"identity.role.admin\"}]}", true)]
    [InlineData("{\"grants\":[{\"scope\":2,\"key\":\"identity.role.admin\"}]}", false)]
    [InlineData("{\"grants\":[{\"scope\":\"tenant\",\"key\":\"identity.role.admin\"}]}", false)]
    [InlineData("{\"grants\":[{\"scope\":\"Tenant\",\"key\":\"invalid\"}]}", false)]
    [InlineData("{\"grants\":[{\"scope\":\"Tenant\",\"key\":\"identity.role.admin\",\"isActive\":false}]}", false)]
    [InlineData("{\"grants\":[{\"scope\":\"Tenant\",\"scope\":\"Organization\",\"key\":\"identity.role.admin\"}]}", false)]
    [InlineData("{\"grants\":[{\"scope\":\"Tenant\",\"key\":\"identity.role.admin\"},{\"scope\":\"Tenant\",\"key\":\"identity.role.admin\"}]}", false)]
    public async Task Grant_pairs_have_exact_scope_and_unique_closed_object_shape(string json, bool valid)
    {
        using var parsed = await AdministrationHttpInput.ReadObjectAsync(Http(json), "grants");
        Assert.NotNull(parsed);
        Assert.Equal(valid, AdministrationHttpInput.TryGrants(parsed.RootElement, out _));
    }

    [Theory]
    [InlineData("{\"v\":\"plain\"}", true)]
    [InlineData("{\"v\":1}", false)]
    [InlineData("{\"v\":null}", false)]
    [InlineData("{\"v\":\"\\ud800\"}", false)]
    [InlineData("{\"v\":\"\\udc00x\"}", false)]
    public void A_string_with_an_unpaired_surrogate_escape_is_refused_not_thrown(string json, bool valid)
    {
        using var document = System.Text.Json.JsonDocument.Parse(json);
        Assert.Equal(valid, AdministrationHttpInput.TryGetString(document.RootElement.GetProperty("v"), out var value));
        if (valid) Assert.Equal("plain", value);
    }

    [Theory]
    [InlineData(10, true)]
    [InlineData(11, false)]
    public async Task A_grant_replacement_may_name_every_assignable_pair_and_no_more(int count, bool valid)
    {
        // The ten pairs of registry release v4: the bound follows the registry, as the contract's maxItems does.
        var pairs = Enumerable.Range(0, count).Select(index =>
            "{\"scope\":\"Tenant\",\"key\":\"identity.resource_" + index.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".read\"}");
        using var parsed = await AdministrationHttpInput.ReadObjectAsync(Http("{\"grants\":[" + string.Join(',', pairs) + "]}"), "grants");
        Assert.NotNull(parsed);
        Assert.Equal(valid, AdministrationHttpInput.TryGrants(parsed.RootElement, out var grants));
        if (valid) Assert.Equal(count, grants.Length);
    }

    [Fact]
    public async Task Role_arrays_and_cursors_have_nonvacuous_upper_bounds()
    {
        var ids = Enumerable.Range(0, 9).Select(_ => "\"" + Guid.CreateVersion7().ToString("D") + "\"").ToArray();
        using var eight = await AdministrationHttpInput.ReadObjectAsync(Http("{\"roleIds\":[" + string.Join(',', ids.Take(8)) + "]}"), "roleIds");
        Assert.True(AdministrationHttpInput.TryRoles(eight!.RootElement, out var roles));
        Assert.Equal(8, roles.Length);
        using var nine = await AdministrationHttpInput.ReadObjectAsync(Http("{\"roleIds\":[" + string.Join(',', ids) + "]}"), "roleIds");
        Assert.False(AdministrationHttpInput.TryRoles(nine!.RootElement, out _));
        using var repeated = await AdministrationHttpInput.ReadObjectAsync(Http("{\"roleIds\":[" + ids[0] + "," + ids[0] + "]}"), "roleIds");
        Assert.False(AdministrationHttpInput.TryRoles(repeated!.RootElement, out _));
        var http = Http(string.Empty);
        http.Request.QueryString = new QueryString("?cursor=" + new string('a', 1024));
        Assert.True(AdministrationHttpInput.TryPage(http.Request, out _, out _, out _));
        http.Request.QueryString = new QueryString("?cursor=" + new string('a', 1025));
        Assert.False(AdministrationHttpInput.TryPage(http.Request, out _, out _, out _));
    }

    /// <summary>
    /// The ticket and chunk routes read their body through a buffer that is overwritten once the body is disposed, and a
    /// refused shape clears it before returning; the document parses the buffer in place, so no other copy is made here.
    /// </summary>
    [Theory]
    [InlineData("{\"ticket\":\"secret-ticket-canary\",\"index\":0}", true)]
    [InlineData("{\"ticket\":\"secret-ticket-canary\",\"index\":0,\"extra\":1}", false)]
    public async Task A_sensitive_body_buffer_is_cleared_on_disposal_and_on_refusal(string json, bool valid)
    {
        var http = Http(json);
        var captured = new List<byte[]>();
        var reader = new CapturingStream(Encoding.UTF8.GetBytes(json), captured);
        http.Request.Body = reader;

        var body = await AdministrationHttpInput.ReadSensitiveObjectAsync(http, "ticket", "index");

        Assert.Equal(valid, body is not null);
        var buffer = Assert.Single(captured);
        if (body is not null)
        {
            Assert.True(System.Runtime.InteropServices.MemoryMarshal.TryGetArray(body.Buffer, out var segment));
            Assert.Same(buffer, segment.Array);
            Assert.Equal("secret-ticket-canary", body.RootElement.GetProperty("ticket").GetString());
            Assert.Contains("secret-ticket-canary", Encoding.UTF8.GetString(buffer), StringComparison.Ordinal);
            body.Dispose();
        }

        Assert.All(buffer, value => Assert.Equal(0, value));
        Assert.Equal(0, http.Request.Body.Position);
    }

    /// <summary>A body stream that records the destination array it was read into.</summary>
    private sealed class CapturingStream(byte[] content, List<byte[]> captured) : MemoryStream(content)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (System.Runtime.InteropServices.MemoryMarshal.TryGetArray<byte>(buffer, out var segment) && segment.Array is { } array
                && !captured.Contains(array))
                captured.Add(array);
            return await base.ReadAsync(buffer, cancellationToken);
        }
    }

    private static DefaultHttpContext Http(string body)
    {
        var http = new DefaultHttpContext();
        http.Request.ContentType = "application/json";
        http.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        return http;
    }
}
