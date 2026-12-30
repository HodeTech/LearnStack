using System.Globalization;
using System.Text;

namespace LearnStack.Modules.Identity.Domain;

/// <summary>
/// A tenant or branch name as an invitation shows it. Tenancy accepts any non-blank name up to its
/// length bound, control characters included, so a recipient-facing surface shows one clean line
/// rather than refusing the invitation. Escaping for the medium stays with the caller.
/// </summary>
public static class InvitationDisplayLabel
{
    // Match Tenancy’s UTF-16 input budget. Iterate runes below so supplementary characters stay intact.
    public const int MaximumLength = 200;

    // Both labels must be displayable when staging the email as well as when inspecting the offer.
    public static bool TryForOffer(string tenantName, string? organizationName, string entryHost,
        out string tenant, out string? organization)
    {
        organization = null;
        return TryForRecipient(tenantName, entryHost, out tenant)
            && (organizationName is null || TryForRecipient(organizationName, entryHost, out organization));
    }

    // An existing name may contain only formatting marks. Keep the already
    // admitted host intact as the recipient's identifier, never a truncated host.
    public static bool TryForRecipient(string? value, string entryHost, out string label) =>
        TryNormalize(value, out label) || value is { Length: > 0 and <= MaximumLength }
            && !string.IsNullOrWhiteSpace(value) && TryNormalize(entryHost, out label);

    public static bool TryNormalize(string? value, out string normalized)
    {
        normalized = string.Empty;
        if (value is null || value.Length is 0 or > MaximumLength) return false;
        var line = new StringBuilder(value.Length);
        Span<char> encoded = stackalloc char[2];
        var gap = false;
        var hasContent = false;
        foreach (var character in value.EnumerateRunes())
        {
            // Preserve joining behavior in scripts and emoji. Join controls alone
            // do not supply a label. Bidi controls and line breaks remain gaps.
            var joiner = character.Value is 0x200C or 0x200D;
            if (!joiner && IsWordBreak(character))
            {
                gap = true;
                continue;
            }
            if (gap && line.Length > 0 && line[^1] != ' ' && character.Value != ' ') line.Append(' ');
            gap = false;
            hasContent |= !joiner && !Rune.IsWhiteSpace(character);
            line.Append(encoded[..character.EncodeToUtf16(encoded)]);
        }
        if (!hasContent) return false;
        normalized = line.ToString().Trim();
        return normalized.Length > 0;
    }

    private static bool IsWordBreak(Rune character) => Rune.GetUnicodeCategory(character) is
        UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;
}
