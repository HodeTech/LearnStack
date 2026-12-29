using LearnStack.SharedKernel.Identifiers;

namespace LearnStack.SharedKernel.Domain;

/// <summary>
/// Guards a tenant-owned row's owning identifier.
/// </summary>
/// <remarks>
/// <para>
/// <c>IsInitialized()</c> alone is not enough: <c>TenantId.From(Guid.Empty)</c>
/// reports initialized, and a nil-uuid tenant then inserts and satisfies its own
/// policy whenever <c>app.tenant_id</c> holds the same nil.
/// </para>
/// <para>
/// <b>The platform sentinel is refused here too</b>, now that
/// <see href="../../../../docs/decisions/0044-audit-write-path.md">ADR-0044 § 1</see>
/// has fixed its value. It names the absence of a tenant, so it is not a tenant any
/// aggregate may be owned by — and every one of the eight factories that calls this
/// guard gets the refusal from one place rather than eight. <c>tenants</c> carries a
/// CHECK against it as well, and that is the backstop rather than the control: a
/// constraint cannot stop the value from being announced as <c>app.tenant_id</c>, which
/// is the half that would let a row be written under it.
/// </para>
/// </remarks>
public static class TenantOwnership
{
    public static void EnsureRealTenant(TenantId tenantId, string message, string parameterName)
    {
        if (!tenantId.IsInitialized()
            || tenantId.Value == Guid.Empty
            || tenantId == TenantId.PlatformSentinel)
        {
            throw new ArgumentException(message, parameterName);
        }
    }
}
