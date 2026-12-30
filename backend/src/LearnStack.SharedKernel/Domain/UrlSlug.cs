namespace LearnStack.SharedKernel.Domain;

/// <summary>
/// Guards a slug against the shape its column's consumers assume.
/// </summary>
/// <remarks>
/// <para>
/// Lowercase alphanumeric with single interior hyphens. The shape was adopted for
/// hostnames — a tenant slug appears in one and an organization slug is documented
/// as a DNS label — and neither factory looked at the characters, so a slug with a
/// slash or an uppercase letter reached a hostname unchallenged.
/// </para>
/// <para>
/// It now guards things that are not hostnames: a customization key and a taxonomy
/// item key reuse it because they reach a URL segment and a cache-key component,
/// and because they are part of a primary key where two spellings would be two
/// rows. Those carry their own width (<c>CustomizationKey.MaxLength</c>); this
/// class owns the character shape, not the length.
/// </para>
/// </remarks>
public static partial class UrlSlug
{
    /// <summary>
    /// The width every slug column in the Tenancy schema maps — a DNS label.
    /// A key that reuses this SHAPE without being a hostname declares its own
    /// width; see <c>CustomizationKey.MaxLength</c>.
    /// </summary>
    /// <remarks>
    /// Named rather than written at each call site because two layers read it: the
    /// factories below, which throw, and <c>ProvisionTenantCommandValidator</c>, which
    /// refuses. A number in both places is a number that drifts in one of them, and the
    /// drift is invisible until a caller sends a 64-character slug and gets whichever
    /// answer the two disagree on.
    /// </remarks>
    public const int MaxLength = 63;

    /// <summary>Whether <paramref name="value"/> is a URL-safe slug.</summary>
    /// <remarks>
    /// The predicate form exists so a validator can refuse the same shape this class
    /// throws on. Application code cannot use the throwing form: an
    /// <c>ArgumentException</c> escaping a handler has no entry in <c>HttpStatusMap</c>
    /// and becomes a 500, which is the wrong answer for a caller who mistyped a slug —
    /// and one that arrives only after the transaction was opened and the tenant
    /// announced.
    /// </remarks>
    public static bool IsUrlSafe(string? value) => value is not null && Pattern().IsMatch(value);

    public static void EnsureUrlSafe(string value, string parameterName)
    {
        if (!IsUrlSafe(value))
        {
            throw new ArgumentException(
                $"'{value}' is not a URL-safe slug: lowercase letters, digits and single "
                + "interior hyphens only.",
                parameterName);
        }
    }

    /// <remarks>
    /// Anchored with <c>\z</c> and not <c>$</c>. In .NET <c>$</c> matches at the end
    /// of the input <b>or immediately before a final newline</b>, so
    /// <c>"card\n"</c> was url-safe — measured — and that value reaches a URL
    /// segment, a cache-key component and an <c>x-taxonomy</c> reference.
    /// </remarks>
    [System.Text.RegularExpressions.GeneratedRegex(@"^[a-z0-9]+(-[a-z0-9]+)*\z")]
    private static partial System.Text.RegularExpressions.Regex Pattern();
}
