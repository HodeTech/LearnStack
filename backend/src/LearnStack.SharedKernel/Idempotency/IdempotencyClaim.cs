namespace LearnStack.SharedKernel.Idempotency;

/// <summary>What a claim attempt found.</summary>
public enum IdempotencyClaim
{
    /// <summary>Nothing held this key; the caller owns it and must run the operation.</summary>
    Acquired,

    /// <summary>Another request holds it and has not finished. The caller must not run.</summary>
    InFlight,

    /// <summary>A previous attempt completed; its response is available to replay.</summary>
    Completed,

    /// <summary>
    /// The key is held, but by a <b>different request</b>. Replaying would
    /// answer a question the caller did not ask; running would defeat the key.
    /// Neither is safe, so the caller is told instead.
    /// </summary>
    Mismatched,

    /// <summary>
    /// A previous attempt completed and its response was <b>not retained</b>.
    /// The operation happened; the answer is gone. The caller must not be told
    /// to run it again.
    /// </summary>
    Unreplayable,

    /// <summary>
    /// The tenant's key space is full of records that have not expired, so no
    /// new key can be admitted. Refusing here costs the caller a retry;
    /// admitting would mean dropping a live guarantee to make room.
    /// </summary>
    CapacityExhausted,
}
