using System.Security.Cryptography;

namespace LearnStack.Infrastructure.DataProtection;

/// <summary>The deployment owner and API accept the same canonical version-one key (ADR-0109).</summary>
public static class AuditWitnessKey
{
    public const string Setting = "DataExport:AuditWitnessKey";
    public const int Version = 1;

    /// <summary>The caller owns and clears the returned 32 bytes.</summary>
    public static byte[] Decode(string? value)
    {
        var key = new byte[32];
        Span<char> canonical = stackalloc char[44];
        if (value is { Length: 44 } && Convert.TryFromBase64String(value, key, out var decoded)
            && decoded == key.Length && Convert.TryToBase64Chars(key, canonical, out var written)
            && written == value.Length && canonical.SequenceEqual(value.AsSpan()))
        {
            return key;
        }

        CryptographicOperations.ZeroMemory(key);
        throw new InvalidOperationException("DataExport:AuditWitnessKey requires a canonical base64 key of exactly 32 bytes.");
    }
}
