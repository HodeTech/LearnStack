namespace LearnStack.SharedKernel.Idempotency;

public interface ICustomFieldIdempotencyMetadataReader
{
    Task<CustomFieldIdempotencyKeyMetadata> ReadKeyMetadataAsync(
        LearnStack.SharedKernel.Identifiers.TenantId tenantId, string key, CancellationToken cancellationToken);
}
