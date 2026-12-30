namespace LearnStack.SharedKernel.Identifiers;

/// <summary>Wire-level UUID shape independent of aggregate types and their reserved identifiers.</summary>
public static class UuidV7
{
    /// <summary>Version 7 with the RFC 9562 variant (the two high bits are 10).</summary>
    public static bool IsValid(Guid value) => value.Version == 7 && value.Variant is >= 8 and <= 11;

    /// <summary>A caller-selected resource identifier excludes both reserved platform identities.</summary>
    public static bool IsResourceId(Guid value) =>
        IsValid(value) && value != TenantId.PlatformSentinel.Value && value != UserId.SystemActor.Value;
}
