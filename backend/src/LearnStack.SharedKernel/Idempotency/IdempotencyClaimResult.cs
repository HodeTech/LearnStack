namespace LearnStack.SharedKernel.Idempotency;

/// <summary>
/// The outcome of a claim attempt.
/// </summary>
/// <param name="Outcome">What the store found.</param>
/// <param name="Token">
/// The fencing token for this claim, or <see cref="System.Guid.Empty"/> when the
/// claim was not acquired. <see cref="IIdempotencyStore.CompleteAsync"/> and
/// <see cref="IIdempotencyStore.AbandonAsync"/> take it back and ignore a caller
/// that no longer owns the key — without it, an attempt that overran the claim
/// timeout can delete or overwrite the record of the attempt that replaced it.
/// </param>
/// <param name="Stored">The response to replay, set only for <see cref="IdempotencyClaim.Completed"/>.</param>
public sealed record IdempotencyClaimResult(
    IdempotencyClaim Outcome,
    Guid Token,
    IdempotentResponse? Stored)
{
    public IdempotencyClaim Outcome { get; } = Enum.IsDefined(Outcome)
        ? Outcome : throw new ArgumentOutOfRangeException(nameof(Outcome));
    public Guid Token { get; } = (Outcome == IdempotencyClaim.Acquired) == (Token != Guid.Empty)
        ? Token : throw new ArgumentException("Only an acquired claim requires a fencing token.", nameof(Token));
    public IdempotentResponse? Stored { get; } = (Outcome == IdempotencyClaim.Completed) == (Stored is not null)
        ? Stored : throw new ArgumentException("Only a completed claim requires a stored response.", nameof(Stored));
}
