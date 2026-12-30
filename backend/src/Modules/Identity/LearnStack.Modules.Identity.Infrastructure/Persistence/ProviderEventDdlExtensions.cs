namespace LearnStack.Modules.Identity.Infrastructure.Persistence;

/// <summary>Every amendment to a provider-event function requires one exact predecessor match.</summary>
internal static class ProviderEventDdlExtensions
{
    internal static string ReplaceOnce(this string previous, string expected, string replacement)
    {
        var index = previous.IndexOf(expected, StringComparison.Ordinal);
        if (index < 0 || index != previous.LastIndexOf(expected, StringComparison.Ordinal))
            throw new InvalidOperationException("Provider event migration requires exactly one predecessor match.");
        return previous.Replace(expected, replacement, StringComparison.Ordinal);
    }
}
