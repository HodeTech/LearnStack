namespace LearnStack.SharedKernel.Domain;

/// <summary>
/// Guards a value against the length its column holds.
/// </summary>
/// <remarks>
/// The database rejects a longer value with <c>22001</c>, which names neither the
/// property nor the aggregate and arrives three layers from the call that produced
/// it. The numbers here are the ones the EF configurations map; asserting them at
/// the factory is what makes the failure say which field is wrong.
/// </remarks>
public static class MappedLength
{
    /// <summary>
    /// The width every schema in the repository maps for a human-facing display name.
    /// </summary>
    /// <remarks>
    /// Public for the same reason as <see cref="UrlSlug.MaxLength"/>: the validator
    /// refuses at this bound and the factories throw at it, and one number is what keeps
    /// the two answers the same.
    /// </remarks>
    public const int DisplayName = 200;

    public static void EnsureAtMost(string value, int maximum, string parameterName)
    {
        ArgumentNullException.ThrowIfNull(value, parameterName);
        if (value.Length > maximum)
        {
            throw new ArgumentException(
                $"The value is {value.Length} characters; the column holds {maximum}.",
                parameterName);
        }
    }
}
