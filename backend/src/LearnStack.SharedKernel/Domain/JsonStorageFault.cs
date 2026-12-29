namespace LearnStack.SharedKernel.Domain;

/// <summary>
/// What a <c>jsonb</c> column refuses that <c>System.Text.Json</c> accepts.
/// </summary>
public enum JsonStorageFault
{
    /// <summary>
    /// Text carrying <c>U+0000</c> or an unpaired surrogate.
    /// </summary>
    /// <remarks>
    /// Measured on PostgreSQL 18.6: <c>{"a":"\u0000"}</c> is <c>22P05</c>
    /// ("unsupported Unicode escape sequence — cannot be converted to text"),
    /// because a PostgreSQL <c>text</c> cannot hold a NUL; an unpaired surrogate,
    /// high or low, in a value or in a member name, is <c>22P02</c> ("Unicode low
    /// surrogate must follow a high surrogate"). A correctly paired surrogate is
    /// accepted, and so is the six-character literal <c>\u0000</c> written with an
    /// escaped backslash — which is why this reads the parsed value rather than
    /// scanning the text.
    /// </remarks>
    Text,

    /// <summary>
    /// A number outside PostgreSQL <c>numeric</c>'s range.
    /// </summary>
    /// <remarks>
    /// Measured on the same server: <c>numeric</c> holds 131,072 digits before the
    /// decimal point and 16,383 after, and one more of either is <c>22003</c>
    /// ("value overflows numeric format"). <c>1e131071</c> stores and
    /// <c>1e131072</c> does not; <c>1e-16383</c> stores and <c>1e-16384</c> does
    /// not. Nine characters of JSON are enough to reach it.
    /// </remarks>
    Number,
}
