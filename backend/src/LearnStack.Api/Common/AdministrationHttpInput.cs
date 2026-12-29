using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LearnStack.SharedKernel.Domain;
using LearnStack.SharedKernel.Identifiers;
using LearnStack.SharedKernel.Localization;
using LearnStack.SharedKernel.Pagination;
using LearnStack.SharedKernel.Permissions;
using LearnStack.SharedKernel.Results;
using Microsoft.Net.Http.Headers;

namespace LearnStack.Api.Common;

/// <summary>Closed wire parsing before JSON model binding can discard duplicate or missing fields.</summary>
internal static class AdministrationHttpInput
{
    internal const int MaxBodyBytes = 16 * 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    internal static ProblemDetailsActionResult Invalid(string? field = null) =>
        new(new Error(LocalizedMessage.Of("lockey_validation_failed"), field is null ? null
            : new Dictionary<string, IReadOnlyList<LocalizedMessage>>
            { [field] = [LocalizedMessage.Of(ModelBindingProblemDetails.FieldMessageKey)] }));

    internal static bool TryId(string? text, out Guid id) => Guid.TryParseExact(text, "D", out id)
        && UuidV7.IsValid(id) && id != UserId.SystemActor.Value && id != TenantId.PlatformSentinel.Value
        && string.Equals(text, id.ToString("D"), StringComparison.Ordinal);

    internal static async Task<byte[]> ReadBodyBytesAsync(HttpContext http)
    {
        var (buffer, count) = await ReadBodyAsync(http);
        try { return buffer[..count]; }
        finally { CryptographicOperations.ZeroMemory(buffer); }
    }

    /// <summary>
    /// The body into one fixed buffer the caller owns and clears: nothing is copied out of it, so clearing it is all the
    /// clearing this read owes. The request's own buffering stream is the host's and is not reachable from here.
    /// </summary>
    private static async Task<(byte[] Buffer, int Count)> ReadBodyAsync(HttpContext http)
    {
        if (http.Request.ContentLength > MaxBodyBytes) throw TooLarge();
        http.Request.EnableBuffering();
        http.Request.Body.Position = 0;
        var bytes = new byte[MaxBodyBytes + 1];
        var count = 0;
        try
        {
            while (count < bytes.Length)
            {
                var read = await http.Request.Body.ReadAsync(bytes.AsMemory(count), http.RequestAborted);
                if (read == 0) break;
                count += read;
            }
            if (count > MaxBodyBytes) throw TooLarge();
            return (bytes, count);
        }
        catch
        {
            CryptographicOperations.ZeroMemory(bytes);
            throw;
        }
        finally { http.Request.Body.Position = 0; }
    }

    internal static async Task<JsonDocument?> ReadObjectAsync(HttpContext http, params string[] fields)
    {
        if (http.Request.Query.Count != 0 || !SupportsJsonMedia(http.Request)) return null;
        var bytes = await ReadBodyBytesAsync(http);
        JsonDocument? document = null;
        try
        {
            _ = StrictUtf8.GetCharCount(bytes);
            document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 5 });
            if (HasFields(document.RootElement, fields)) return document;
        }
        catch (JsonException) { }
        catch (DecoderFallbackException) { }
        catch (InvalidOperationException) { }
        document?.Dispose();
        return null;
    }

    /// <summary>
    /// <see cref="ReadObjectAsync"/> for a body that carries a secret (a download ticket): the document parses the read
    /// buffer in place and disposing the result overwrites that buffer with zeros, on every path. Best effort: a string
    /// the caller takes from the document is a managed copy this cannot clear.
    /// </summary>
    internal static async Task<SensitiveJsonBody?> ReadSensitiveObjectAsync(HttpContext http, params string[] fields)
    {
        if (http.Request.Query.Count != 0 || !SupportsJsonMedia(http.Request)) return null;
        var (buffer, count) = await ReadBodyAsync(http);
        var body = buffer.AsMemory(0, count);
        JsonDocument? document = null;
        try
        {
            _ = StrictUtf8.GetCharCount(body.Span);
            document = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 5 });
            if (HasFields(document.RootElement, fields)) return new SensitiveJsonBody(document, buffer);
        }
        catch (JsonException) { }
        catch (DecoderFallbackException) { }
        catch (InvalidOperationException) { }
        document?.Dispose();
        CryptographicOperations.ZeroMemory(buffer);
        return null;
    }

    internal static bool SupportsJsonMedia(HttpRequest request) =>
        MediaTypeHeaderValue.TryParse(request.ContentType, out var contentType)
        && string.Equals(contentType.MediaType.Value, "application/json", StringComparison.OrdinalIgnoreCase)
        && (!contentType.Charset.HasValue || string.Equals(HeaderUtilities.RemoveQuotes(contentType.Charset).Value,
            "utf-8", StringComparison.OrdinalIgnoreCase));

    internal static bool HasFields(JsonElement value, params string[] fields)
    {
        if (value.ValueKind != JsonValueKind.Object) return false;
        var remaining = fields.ToHashSet(StringComparer.Ordinal);
        foreach (var property in value.EnumerateObject())
            if (!remaining.Remove(property.Name)) return false;
        return remaining.Count == 0;
    }

    internal static bool TryText(JsonElement value, string name, bool nullable, int maximum, out string? text)
    {
        text = null;
        if (!value.TryGetProperty(name, out var item)) return false;
        if (item.ValueKind == JsonValueKind.Null) return nullable;
        if (item.ValueKind != JsonValueKind.String) return false;
        return TryString(item, maximum, out text);
    }

    internal static bool TryRoles(JsonElement body, out ImmutableArray<Guid> roles)
    {
        roles = [];
        var value = body.GetProperty("roleIds");
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() > 8) return false;
        var builder = ImmutableArray.CreateBuilder<Guid>();
        foreach (var item in value.EnumerateArray())
        {
            if (!TryString(item, 36, out var text) || !TryId(text, out var id) || builder.Contains(id)) return false;
            builder.Add(id);
        }
        roles = builder.ToImmutable();
        return true;
    }

    /// <summary>The registry's assignable pairs (release v4 holds ten); OpenAPI `maxItems` and Standard 19 state the same bound.</summary>
    internal const int MaxGrants = 10;

    internal static bool TryGrants(JsonElement body, out ImmutableArray<PermissionDefinition> grants)
    {
        grants = [];
        var value = body.GetProperty("grants");
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() > MaxGrants) return false;
        var builder = ImmutableArray.CreateBuilder<PermissionDefinition>();
        foreach (var item in value.EnumerateArray())
        {
            if (!HasFields(item, "scope", "key") || !TryText(item, "scope", false, 12, out var scope)
                || !TryText(item, "key", false, 128, out var key) || scope is not ("Tenant" or "Organization")) return false;
            PermissionDefinition pair;
            try { pair = new PermissionDefinition(scope == "Tenant" ? PermissionScope.Tenant : PermissionScope.Organization, key!); }
            catch (ArgumentException) { return false; }
            if (builder.Contains(pair)) return false;
            builder.Add(pair);
        }
        grants = builder.ToImmutable();
        return true;
    }

    internal static async Task<bool> ReadHasNoBodyAsync(HttpContext http) =>
        (await ReadBodyBytesAsync(http)).Length == 0;

    internal static bool TryPage(HttpRequest request, out string? cursor, out int limit, out string? invalidField)
    {
        invalidField = null;
        cursor = null;
        limit = CursorPagination.DefaultLimit;
        foreach (var (name, values) in request.Query)
        {
            if (name is not ("cursor" or "limit")) return false;
            invalidField = name;
            if (values.Count != 1 || string.IsNullOrWhiteSpace(values[0])) return false;
            var text = values[0]!;
            if (name == "cursor")
            {
                if (text.Length > 1024) return false;
                cursor = text;
            }
            else
            {
                // Validate every digit even after the limit saturates. No
                // Int32 overflow or arbitrary-precision conversion is needed.
                if (text[0] == '0' || text.AsSpan().ContainsAnyExceptInRange('0', '9')) return false;
                limit = int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
                    ? Math.Min(parsed, CursorPagination.MaxLimit)
                    : CursorPagination.MaxLimit;
            }
            invalidField = null;
        }
        return true;
    }

    internal static string Version(long value) => value >= 0 ? value.ToString(CultureInfo.InvariantCulture)
        : throw new InvalidOperationException("The administration result version is invalid.");

    /// <summary>
    /// A JSON string, or false. <c>GetString()</c> throws on an unpaired-surrogate escape such as <c>"\ud800"</c>, which
    /// would otherwise surface as a 500 and a Sentry event for a hostile request body.
    /// </summary>
    internal static bool TryGetString(JsonElement item, out string? value)
    {
        value = null;
        if (item.ValueKind != JsonValueKind.String) return false;
        try { value = item.GetString(); }
        catch (InvalidOperationException) { return false; }
        return value is not null;
    }

    private static bool TryString(JsonElement item, int maximum, out string? value) =>
        TryGetString(item, out value) && value!.Length <= maximum && JsonValue.IsStorableText(value);

    private static BadHttpRequestException TooLarge() => new("Administration request body exceeds its limit.", StatusCodes.Status413PayloadTooLarge);
}

/// <summary>A parsed request body over a buffer that is overwritten with zeros when the body is disposed.</summary>
internal sealed class SensitiveJsonBody(JsonDocument document, byte[] buffer) : IDisposable
{
    private bool _disposed;

    public JsonElement RootElement => document.RootElement;

    /// <summary>The read buffer itself, exposed so a test can prove it is cleared.</summary>
    internal ReadOnlyMemory<byte> Buffer => buffer;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        document.Dispose();
        CryptographicOperations.ZeroMemory(buffer);
    }

    public override string ToString() => nameof(SensitiveJsonBody);
}
