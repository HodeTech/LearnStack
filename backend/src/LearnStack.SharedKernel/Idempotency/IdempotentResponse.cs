namespace LearnStack.SharedKernel.Idempotency;

/// <summary>
/// A replayable record of a completed idempotent request.
/// </summary>
/// <param name="StatusCode">The status the first attempt answered with.</param>
/// <param name="ContentType">Its media type, or <c>null</c> for an empty body.</param>
/// <param name="Headers">
/// The response headers worth reproducing. A replay that drops them is not the
/// same response: a created resource's <c>Location</c> is the only thing a
/// <c>201</c> says, and a client that retried through a timeout would get the
/// status without the answer.
/// </param>
/// <param name="Body">Its body, verbatim.</param>
/// <param name="ReplayTarget">The actual protected result's original target; absent for generic outcomes.</param>
public sealed record IdempotentResponse(
    int StatusCode,
    string? ContentType,
    IReadOnlyDictionary<string, IReadOnlyList<string>> Headers,
    byte[] Body,
    IdempotencyReplayTarget? ReplayTarget = null);
