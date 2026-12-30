using LearnStack.SharedKernel.Identifiers;

namespace LearnStack.SharedKernel.Caching;

/// <summary>
/// Builds and validates the one cache-key shape
/// <see href="../../../../docs/standards/20-infrastructure-stack.md">Standards 20
/// § Cache</see> admits: <c>{tenant_id}:{module}:{logical-name}</c>, or
/// <c>{tenant_id}:{organization_id}:{module}:{logical-name}</c> for a value scoped
/// to one organization.
/// </summary>
/// <remarks>
/// <para>
/// <b>The tenant segment is mandatory, and that is the whole point.</b> A cache is
/// a lookup keyed by a string, so a key that omits the tenant is a key two tenants
/// can both compute — and the second one reads the first one's value. There is no
/// query filter and no RLS policy in front of a dictionary; the key is the entire
/// isolation boundary, which is why it is validated here rather than left to each
/// call site to remember.
/// </para>
/// <para>
/// There are exactly two platform-wide families, and they are admitted by
/// <b>enumeration</b> rather than by a shape rule: the Hub host map, composed by
/// <see cref="ForHostMapping"/>, and the killswitch overlay, composed by
/// <see cref="ForKillswitchOverlay"/>. A generic platform factory — or a guard widened to
/// "any three-segment platform key" — would let an ordinary tenant-owned family such as
/// <c>tenancy:settings</c> collapse every tenant into one cache bucket. A third family is
/// a decision, not an edit.
/// </para>
/// </remarks>
public static class CacheKey
{
    /// <summary>The tenant segment a platform-wide value carries.</summary>
    public const string PlatformTenant = "platform";

    /// <summary>The killswitch overlay: <c>platform:tenancy:killswitch</c>.</summary>
    /// <remarks>
    /// <para>
    /// <b>One entry holds the WHOLE switch set</b>, which is why this family has no
    /// per-key fourth segment and why the four-segment spelling is refused rather than
    /// merely unused. A toggle then invalidates a single key — and it has to, because
    /// <see cref="ICacheService"/> deliberately has no <c>RemoveByPrefixAsync</c>
    /// (<see href="../../../../docs/decisions/0038-cross-cutting-port-and-event-contracts.md">ADR-0038</see>),
    /// so a per-key family would leave a set nothing could sweep.
    /// </para>
    /// <para>
    /// The second and last platform family
    /// (<see href="../../../../docs/decisions/0045-entitlement-and-feature-flag-socket.md">ADR-0045
    /// § 5</see>). Widening this guard is a decision rather than an edit, and the family is
    /// <b>enumerated</b>, not opened: relaxing the shape to admit any three-segment
    /// platform key would let <c>platform:tenancy:settings</c> — a tenant-owned family
    /// whose whole point is one entry per tenant — collapse every tenant into one bucket.
    /// </para>
    /// </remarks>
    public static string ForKillswitchOverlay() =>
        Compose([PlatformTenant, "tenancy", "killswitch"]);

    /// <summary>The separator between the three segments.</summary>
    public const char Separator = ':';

    /// <summary>Composes a key for a tenant-wide value.</summary>
    /// <remarks>
    /// Named <c>ForTenant</c> rather than <c>For</c> on purpose. The one mistake
    /// this class cannot catch is a caller reaching for the default-looking
    /// method when the value is actually scoped to one organization — and
    /// <see cref="EnsureValid"/> is powerless there, because an
    /// organization-scoped key and a tenant-wide one are indistinguishable as
    /// strings. With all three factories naming their scope, choosing one is a
    /// decision rather than a habit.
    /// </remarks>
    public static string ForTenant(TenantId tenantId, string module, params string[] logicalName) =>
        Compose(Canonical(tenantId.IsInitialized() ? tenantId.Value : Guid.Empty, nameof(tenantId)), module, logicalName);

    /// <summary>
    /// Composes a key for a value scoped to one organization within a tenant:
    /// <c>{tenant_id}:{organization_id}:{module}:{logical-name}</c>.
    /// </summary>
    /// <remarks>
    /// The same argument as the tenant segment, one level down. Organizations are
    /// a scope in their own right
    /// (<see href="../../../../docs/decisions/0017-tenant-organization-hierarchy.md">ADR-0017</see>),
    /// so a roster cached as <c>{tenant}:education:roster</c> is a key two
    /// organizations of one tenant both compute. <see cref="EnsureValid"/> cannot
    /// catch that — an organization-scoped value and a tenant-wide one are
    /// indistinguishable as strings — which is exactly why the composition exists
    /// rather than being left to each call site to spell.
    /// </remarks>
    public static string ForOrganization(
        TenantId tenantId, OrganizationId organizationId, string module, params string[] logicalName) =>
        Compose(
            Canonical(tenantId.IsInitialized() ? tenantId.Value : Guid.Empty, nameof(tenantId)),
            Canonical(organizationId.IsInitialized() ? organizationId.Value : Guid.Empty, nameof(organizationId)),
            module,
            logicalName);

    /// <summary>
    /// Composes the host-map family: one normalized host to tenant mapping per key. One of
    /// the two families the platform sentinel admits, with <see cref="ForKillswitchOverlay"/>.
    /// </summary>
    /// <remarks>
    /// The host has already passed the trusted-input normalization described by
    /// ADR-0036. This second check prevents an unnormalized spelling from creating
    /// a parallel cache entry and keeps IP literals out of the custom-domain map.
    /// </remarks>
    public static string ForHostMapping(string normalizedHost)
    {
        EnsureNormalizedHost(normalizedHost, nameof(normalizedHost));
        return Compose([PlatformTenant, "hub", "host-map", normalizedHost]);
    }

    /// <summary>
    /// Throws when a key does not carry three non-empty segments.
    /// </summary>
    /// <remarks>
    /// Every <see cref="ICacheService"/> implementation calls this. It lives here
    /// rather than in one of them because the rule belongs to the contract: an
    /// adapter that forgot it would not fail its own tests, it would quietly widen
    /// the key space of a system whose isolation the key IS.
    /// </remarks>
    public static void EnsureValid(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        var segments = key.Split(Separator);
        var wellFormed = segments.Length >= 3
            && !segments.Any(string.IsNullOrWhiteSpace)
            && IsTenantSegment(segments[0])
            && segments.All(IsCanonicalIfIdentifier)
            && IsAllowedPlatformFamily(segments);

        if (!wellFormed)
        {
            throw new ArgumentException(
                $"'{key}' is not a cache key. Standards 20 fixes the shape as "
                + $"'{{tenant_id}}{Separator}{{module}}{Separator}{{logical-name}}', and the "
                + $"tenant segment is mandatory even for a platform-wide value — use the "
                + $"'{PlatformTenant}' sentinel rather than omitting it. The sentinel "
                + "admits exactly two enumerated families, "
                + "'platform:hub:host-map:{normalized-host}' and "
                + "'platform:tenancy:killswitch'; every other family must carry a real "
                + "tenant id.",
                nameof(key));
        }
    }

    /// <summary>
    /// Whether a key under the platform sentinel is one of the two enumerated families.
    /// </summary>
    /// <remarks>
    /// Dispatches on the FAMILY, never on the shape. A guard written as "three or four
    /// segments" would admit <c>platform:tenancy:settings</c> and every other tenant-owned
    /// family under the sentinel, which is the one collision this whole class exists to
    /// make impossible — and it would do it by widening the rule rather than by adding to
    /// the list, so nobody would have to decide anything.
    /// </remarks>
    private static bool IsAllowedPlatformFamily(string[] segments)
    {
        if (!segments[0].Equals(PlatformTenant, StringComparison.Ordinal))
        {
            return true;
        }

        return (segments.Length, segments[1], segments[2]) switch
        {
            // The normalized host map: one entry per host, so the host IS the fourth segment.
            (4, "hub", "host-map") => IsNormalizedHost(segments[3]),

            // The killswitch overlay: one entry for the whole set, so there is no fourth
            // segment and a four-segment spelling of it is refused here rather than left
            // to a caller's discretion.
            (3, "tenancy", "killswitch") => true,

            _ => false,
        };
    }

    private static void EnsureNormalizedHost(string normalizedHost, string parameterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(normalizedHost);

        if (!IsNormalizedHost(normalizedHost))
        {
            throw new ArgumentException(
                "A host-map cache key requires a lower-case, port-free normalized DNS host.",
                parameterName);
        }
    }

    private static bool IsNormalizedHost(string host) =>
        host.Equals(host.Trim(), StringComparison.Ordinal)
        && host.Equals(host.ToLowerInvariant(), StringComparison.Ordinal)
        && !host.EndsWith('.')
        && Uri.CheckHostName(host) == UriHostNameType.Dns;

    /// <summary>
    /// Whether a segment that looks like an identifier is a well-formed one.
    /// </summary>
    /// <remarks>
    /// The tenant segment is not the only one that carries an id. An
    /// organization-scoped key puts one in position 1, and a logical name may
    /// carry a session or entity id anywhere after that — and only segment 0 used
    /// to be checked, so <see cref="Guid.Empty"/>, an uppercase rendering and a
    /// padded one all passed in the organization slot while the factory door
    /// rejected every one of them. A rule that holds at one of two doors is the
    /// asymmetry the all-zero-tenant test exists to forbid, one scope down.
    /// </remarks>
    private static bool IsCanonicalIfIdentifier(string segment) =>
        !Guid.TryParse(segment, out var id)
        || (id != Guid.Empty && segment.Equals(id.ToString(), StringComparison.Ordinal));

    /// <summary>
    /// Whether the first segment is a tenant identifier or the platform sentinel.
    /// </summary>
    /// <remarks>
    /// Counting segments is not enough, and the first version of this guard did
    /// only that: <c>hub:entitlement:{tenant_id}</c> has three segments and puts
    /// the module first, so it passed a check whose own error message says the
    /// tenant segment is mandatory. A guard that admits the shape it exists to
    /// reject is worse than none — it makes the rule look enforced.
    /// </remarks>
    private static bool IsTenantSegment(string segment) =>
        segment.Equals(PlatformTenant, StringComparison.Ordinal)
        || (Guid.TryParse(segment, out var id)
            && id != Guid.Empty
            && segment.Equals(id.ToString(), StringComparison.Ordinal));

    /// <summary>
    /// The canonical rendering of a tenant or organization identifier, refusing
    /// <see cref="Guid.Empty"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>Guid.Empty</c> is what <c>default(Guid)</c> renders as, so accepting it
    /// means two call sites that both failed to resolve their tenant share one
    /// cache bucket — the exact failure this class exists to make impossible,
    /// arrived at by a bug rather than by a collision. Nothing legitimately
    /// identifies a tenant as all zeroes.
    /// </para>
    /// <para>
    /// The equality check pins the <i>rendering</i>, not just the value.
    /// Measured: <c>Guid.TryParse</c> accepts the N, B, P and X formats and
    /// tolerates leading and trailing whitespace, and <c>TryParseExact</c> with
    /// "D" still tolerates the whitespace. None of those collide with a
    /// canonical key — the dictionaries compare ordinally, so they land in
    /// different slots — but that is the point: they are a silent miss rather
    /// than a hit, and a guard whose job is to police the shape our own
    /// factories emit should not admit five spellings of one tenant.
    /// </para>
    /// </remarks>
    private static string Canonical(Guid id, string parameterName)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException(
                "Guid.Empty does not identify a tenant or an organization, and is "
                + "what an unresolved context renders as. A cache key built from it "
                + "is a bucket every unresolved caller would share.",
                parameterName);
        }

        return id.ToString();
    }

    private static string Compose(string tenant, string module, string[] logicalName)
    {
        ArgumentNullException.ThrowIfNull(logicalName);

        if (logicalName.Length == 0)
        {
            throw new ArgumentException(
                "A cache key needs a logical name.", nameof(logicalName));
        }

        return Compose([tenant, module, .. logicalName]);
    }

    private static string Compose(string tenant, string org, string module, string[] logicalName)
    {
        ArgumentNullException.ThrowIfNull(logicalName);

        if (logicalName.Length == 0)
        {
            throw new ArgumentException(
                "A cache key needs a logical name.", nameof(logicalName));
        }

        return Compose([tenant, org, module, .. logicalName]);
    }

    private static string Compose(string[] segments)
    {
        foreach (var segment in segments)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(segment);
        }

        // A separator inside a segment would let two different segment tuples
        // produce the same key — the ambiguity a delimiter always has when a
        // component can contain it.
        foreach (var segment in segments)
        {
            if (segment.Contains(Separator, StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    $"A cache-key segment may not contain '{Separator}': '{segment}'.");
            }
        }

        return string.Join(Separator, segments);
    }
}
