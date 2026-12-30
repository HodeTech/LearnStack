namespace LearnStack.SharedKernel.Domain;

/// <summary>
/// Guards a value on its way into a <c>jsonb</c> column.
/// </summary>
/// <remarks>
/// <para>
/// PostgreSQL rejects malformed JSON on the insert with <c>22P02</c>, three
/// layers from the call that produced it and naming neither the property nor the
/// aggregate. Parsing here is one pass over a value the caller already holds, and
/// it turns that into an <c>ArgumentException</c> at the call site — the same
/// reason <c>TenantDomain</c> runs the host through <c>EffectiveHost.Normalize</c>
/// rather than waiting for its CHECK.
/// </para>
/// <para>
/// <b>Well-formed is not the same as storable, and the gap is measured.</b>
/// <c>JsonDocument.Parse</c> accepts three documents this column rejects — see
/// <see cref="JsonStorageFault"/> for each and its SQLSTATE. A guard that stopped
/// at parsing therefore let exactly the failure it exists to prevent through: the
/// caller got a 500 from the insert instead of a refusal naming the field.
/// </para>
/// </remarks>
public static class JsonValue
{
    /// <summary>
    /// The serialised size of one customization row, in bytes of UTF-8.
    /// </summary>
    /// <remarks>
    /// <see href="../../../../docs/architecture/32-tenant-customization-model.md">§
    /// 8.4</see>'s declared limit, named here because more than one writer needs it
    /// and the schema gate is not the only one: a taxonomy band's <c>metadata</c> is
    /// a customization row too, and the HTTP body limit — which was the only thing
    /// bounding it — does not cover the seeder, the Hub adapter, or the bulk
    /// importer <see href="../../../../docs/roadmap/phase-04-cms-media-pages.md">Phase
    /// 04</see> brings.
    /// </remarks>
    public const int MaxRowBytes = 256 * 1024;

    /// <summary>Maximum object or array nesting for the recursive jsonb storage checks.</summary>
    public const int MaxDepth = 64;
    private static readonly System.Text.Json.JsonDocumentOptions ParseOptions = new() { MaxDepth = MaxDepth };

    /// <summary>Digits PostgreSQL <c>numeric</c> holds before the decimal point.</summary>
    private const int MaxWholeDigits = 131_072;

    /// <summary>Digits it holds after.</summary>
    private const int MaxFractionDigits = 16_383;

    /// <summary>
    /// Whether <paramref name="value"/> is JSON a <c>jsonb</c> column will take.
    /// </summary>
    /// <remarks>
    /// The predicate half of the pair <see cref="UrlSlug"/> already has, and for the
    /// same reason: a validator owes the caller a refusal, and reaching
    /// <see cref="EnsureWellFormed"/> for that answer means catching an
    /// <see cref="ArgumentException"/> to decide whether to report one.
    /// </remarks>
    public static bool IsWellFormed(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(value, ParseOptions);
            return !Unstorable(document.RootElement).Any();
        }
        catch (System.Text.Json.JsonException)
        {
            return false;
        }
    }

    /// <summary>Whether a value fits the size § 8.4 caps a customization row at.</summary>
    /// <remarks>
    /// Separate from <see cref="IsWellFormed"/> so a caller can say <i>which</i>
    /// thing is wrong. "Not JSON" about a valid document that is merely too big
    /// sends the author to fix the one thing that is not broken — the same reason
    /// the uniqueness refusals name which index they hit.
    /// </remarks>
    public static bool IsWithinRowCap(string value) =>
        value is not null && System.Text.Encoding.UTF8.GetByteCount(value) <= MaxRowBytes;

    /// <summary>Whether a value is JSON a <c>jsonb</c> column takes, and small enough to store.</summary>
    /// <remarks>
    /// The pair of <see cref="IsWellFormed"/> for the columns § 8.4 caps. Kept
    /// separate because not every <c>jsonb</c> column is a customization row.
    /// </remarks>
    public static bool IsStorableRow(string value) =>
        IsWithinRowCap(value) && IsWellFormed(value);

    /// <summary>
    /// Refuses a customization row that is not storable JSON, or is too large.
    /// </summary>
    /// <remarks>
    /// A separate member rather than a cap inside <see cref="EnsureWellFormed"/>:
    /// that guard also runs on a tenant setting's value and on
    /// <c>LocalizedText.FromJson</c>, which reads a column back — capping there
    /// would refuse a stored value on the way out.
    /// </remarks>
    public static void EnsureStorableRow(string value, string parameterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameterName);

        var bytes = System.Text.Encoding.UTF8.GetByteCount(value);

        // The cap before the parse, not after: the parse is the expensive half and
        // the callers that reach a factory directly — the seeder, the Hub adapter,
        // Phase 04's bulk importer — are the ones no request-body limit bounds.
        if (bytes > MaxRowBytes)
        {
            throw new ArgumentException(
                $"The value is {bytes} bytes of UTF-8; a customization row holds {MaxRowBytes}.",
                parameterName);
        }

        EnsureWellFormed(value, parameterName);
    }

    public static void EnsureWellFormed(string value, string parameterName)
    {
        using var document = ParseWellFormed(value, parameterName);
    }

    internal static System.Text.Json.JsonDocument ParseWellFormed(string value, string parameterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameterName);

        System.Text.Json.JsonDocument document;

        // The exception carries the parser's own message, which names the offset —
        // so this parses rather than calling IsWellFormed and losing it.
        try
        {
            document = System.Text.Json.JsonDocument.Parse(value, ParseOptions);
        }
        catch (System.Text.Json.JsonException exception)
        {
            throw new ArgumentException(
                $"The jsonb value is not well-formed JSON within the {MaxDepth}-level parser limit: {exception.Message}",
                parameterName,
                exception);
        }

        try
        {
            foreach (var (location, fault) in Unstorable(document.RootElement))
            {
                throw new ArgumentException(
                    $"The value at '{location}' is well-formed JSON that a jsonb column "
                    + $"rejects ({fault}); see JsonStorageFault for the measurement.",
                    parameterName);
            }
            return document;
        }
        catch
        {
            document.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Every position in <paramref name="element"/> a <c>jsonb</c> column refuses.
    /// </summary>
    /// <remarks>
    /// Public because the tenant-authored write path needs all of them at once and
    /// as a <b>400 naming the JSON pointer</b> rather than as the
    /// <see cref="ArgumentException"/> the aggregate factories want — the schema
    /// gate reports every position, and this guard is the backstop behind it. One
    /// implementation, because two copies of "what jsonb takes" would answer
    /// differently and only one of them would be the database.
    /// </remarks>
    public static IEnumerable<(string Location, JsonStorageFault Fault)> Unstorable(
        System.Text.Json.JsonElement element) =>
        Unstorable(element, string.Empty);

    /// <summary>
    /// Appends one RFC 6901 § 4 token to a JSON pointer.
    /// </summary>
    /// <remarks>
    /// Named here rather than in each walker so the locations this guard reports
    /// and the ones the schema gate reports are the same grammar — a client renders
    /// both from one <c>Details</c> map.
    /// </remarks>
    public static string Locate(string parent, string token)
    {
        ArgumentNullException.ThrowIfNull(token);

        return parent + "/" + token.Replace("~", "~0", StringComparison.Ordinal)
            .Replace("/", "~1", StringComparison.Ordinal);
    }

    private static IEnumerable<(string Location, JsonStorageFault Fault)> Unstorable(
        System.Text.Json.JsonElement element, string location)
    {
        switch (element.ValueKind)
        {
            case System.Text.Json.JsonValueKind.Object:
                foreach (var fault in UnstorableProperties(element, location))
                {
                    yield return fault;
                }

                break;

            case System.Text.Json.JsonValueKind.Array:
                var index = 0;

                foreach (var item in element.EnumerateArray())
                {
                    var at = Locate(location, index.ToString(System.Globalization.CultureInfo.InvariantCulture));

                    foreach (var fault in Unstorable(item, at))
                    {
                        yield return fault;
                    }

                    index++;
                }

                break;

            case System.Text.Json.JsonValueKind.String:
                if (!IsStorableString(element))
                {
                    yield return (location, JsonStorageFault.Text);
                }

                break;

            case System.Text.Json.JsonValueKind.Number:
                if (!IsStorableNumber(element.GetRawText()))
                {
                    yield return (location, JsonStorageFault.Number);
                }

                break;

            default:
                break;
        }
    }

    private static IEnumerable<(string Location, JsonStorageFault Fault)> UnstorableProperties(
        System.Text.Json.JsonElement element, string location)
    {
        foreach (var property in element.EnumerateObject())
        {
            // The OBJECT's location for a bad member name, not the member's.
            // A pointer built from a name carrying a NUL would put that NUL
            // into a Problem Details key, an audit row and a log line — three
            // sinks, to say something the parent already says.
            if (!TryDecode(property, out var name))
            {
                yield return (location, JsonStorageFault.Text);

                // The member's own value is not walked: its pointer would
                // have to be built from the name that cannot be decoded, and
                // the document is refused either way.
                continue;
            }

            foreach (var fault in Unstorable(property.Value, Locate(location, name)))
            {
                yield return fault;
            }
        }
    }

    /// <summary>
    /// Whether a string value survives the trip into a PostgreSQL <c>text</c>.
    /// </summary>
    /// <remarks>
    /// <b>Reading it can throw, which is itself the answer.</b> Measured:
    /// <c>JsonElement.GetString()</c> raises <c>InvalidOperationException</c>
    /// ("Cannot read incomplete UTF-16 JSON text as string with missing low
    /// surrogate") for an unpaired escape rather than returning one — so the first
    /// version of this guard turned a document PostgreSQL refuses into an exception
    /// escaping a port whose contract says tenant input never throws. Catching it
    /// is precise: on a <c>String</c> element that is the only reason it raises.
    /// </remarks>
    private static bool IsStorableString(System.Text.Json.JsonElement element)
    {
        try
        {
            return IsStorableText(element.GetString() ?? string.Empty);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <inheritdoc cref="IsStorableString"/>
    private static bool TryDecode(System.Text.Json.JsonProperty property, out string name)
    {
        try
        {
            name = property.Name;
        }
        catch (InvalidOperationException)
        {
            name = string.Empty;
            return false;
        }

        return IsStorableText(name);
    }

    /// <summary>
    /// Whether every character survives the trip into a PostgreSQL <c>text</c>.
    /// </summary>
    /// <remarks>
    /// Reads the parsed string rather than the document text, which is what tells
    /// an escape from the six characters that spell one: <c>"\\u0000"</c> is a
    /// backslash followed by <c>u0000</c> and stores, measured.
    /// </remarks>
    /// <remarks>
    /// Shared by domain text-field validation, JSON storage gates and
    /// <see cref="Audit.AuditJson"/>. Rejects NUL and unpaired surrogates without
    /// normalizing Unicode or imposing a field-length limit.
    /// </remarks>
    public static bool IsStorableText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var remaining = text.AsSpan();
        while (!remaining.IsEmpty)
        {
            if (remaining[0] == '\0' || char.IsLowSurrogate(remaining[0]))
            {
                return false;
            }

            var pair = char.IsHighSurrogate(remaining[0]);
            if (pair && (remaining.Length < 2 || !char.IsLowSurrogate(remaining[1])))
            {
                return false;
            }
            remaining = remaining[(pair ? 2 : 1)..];
        }

        return true;
    }

    /// <summary>
    /// Whether a JSON number token fits PostgreSQL <c>numeric</c>.
    /// </summary>
    /// <remarks>
    /// Counted on the token rather than converted, because the values that overflow
    /// are the ones no CLR numeric type can hold either: <c>1e1000000</c> is nine
    /// characters and 1,000,001 digits. The exponent moves the decimal point, so
    /// the whole part is the integer digits plus it and the fraction is the
    /// fractional digits minus it — which is exactly where the measured boundary
    /// sits, at <c>1e131071</c> stored and <c>1e131072</c> refused.
    /// </remarks>
    internal static bool IsStorableNumber(ReadOnlySpan<char> token)
    {
        var at = 0;

        if (at < token.Length && (token[at] == '-' || token[at] == '+'))
        {
            at++;
        }

        var start = at;

        while (at < token.Length && char.IsAsciiDigit(token[at]))
        {
            at++;
        }

        var integer = token[start..at];
        var fraction = ReadOnlySpan<char>.Empty;

        if (at < token.Length && token[at] == '.')
        {
            at++;
            start = at;

            while (at < token.Length && char.IsAsciiDigit(token[at]))
            {
                at++;
            }

            fraction = token[start..at];
        }

        if (!TryReadExponent(token[at..], out var exponent))
        {
            return false;
        }

        var leading = 0;

        while (leading < integer.Length && integer[leading] == '0')
        {
            leading++;
        }

        // Trailing zeros in the fraction are NOT trimmed: `1.0` has scale 1 in
        // PostgreSQL, and the cap is on the stored scale rather than on the value.
        return integer.Length - leading + exponent <= MaxWholeDigits
            && fraction.Length - exponent <= MaxFractionDigits;
    }

    private static bool TryReadExponent(ReadOnlySpan<char> token, out long exponent)
    {
        exponent = 0;

        if (!token.IsEmpty && token[0] is 'e' or 'E')
        {
            var at = 1;
            var negative = at < token.Length && token[at] == '-';

            if (at < token.Length && (token[at] == '-' || token[at] == '+'))
            {
                at++;
            }

            // A token whose exponent does not fit a long is out of range in
            // whichever direction it points; there is no need to know which.
            if (!long.TryParse(token[at..], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var digits))
            {
                return false;
            }

            // And one that fits a long can still be far enough out to overflow the
            // arithmetic below rather than fail it: `1e9223372036854775807` wrapped
            // `1 + long.MaxValue` negative and was admitted — measured. An exponent
            // past both caps together cannot land inside either, whichever way it
            // points, so refusing it here is the same answer arrived at safely.
            if (digits > MaxWholeDigits + MaxFractionDigits)
            {
                return false;
            }

            exponent = negative ? -digits : digits;
        }

        return true;
    }
}
