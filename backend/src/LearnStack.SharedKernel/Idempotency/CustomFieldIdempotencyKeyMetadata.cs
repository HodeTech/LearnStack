namespace LearnStack.SharedKernel.Idempotency;

/// <summary>Only presence and a nonsecret key ID; no response, fingerprint or retention reset.</summary>
public sealed record CustomFieldIdempotencyKeyMetadata(bool Exists, string? KeyId);
