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

    public static bool TryNormalize(string? value, out string normalized)
    {
        normalized = string.Empty;
        if (value is null || value.Length is 0 or > MaximumLength) return false;
        var line = new StringBuilder(value.Length);
        Span<char> encoded = stackalloc char[2];
        var gap = false;
        foreach (var character in value.EnumerateRunes())
        {
            // A run of controls becomes one space, and only where no space already separates the text.
            if (Rune.GetUnicodeCategory(character) is UnicodeCategory.Control or UnicodeCategory.Format
                or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
            {
                gap = true;
                continue;
            }
            if (gap && line.Length > 0 && line[^1] != ' ' && character.Value != ' ') line.Append(' ');
            gap = false;
            line.Append(encoded[..character.EncodeToUtf16(encoded)]);
        }
        normalized = line.ToString().Trim();
        return normalized.Length > 0;
    }
}
