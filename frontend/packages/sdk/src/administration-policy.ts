import {
  isActorId,
  isPlatformId as identifier,
  isTenantId,
  ROLE_TEMPLATES,
  PERMISSION_PAIRS,
} from './identity-policy.js';

export { identifier };
/** Validation of the closed administration wire surface; no permission decision is cached here. */
export type AdministrationShape =
  | 'members'
  | 'member'
  | 'erasureTarget'
  | 'profile'
  | 'roles'
  | 'role'
  | 'permissions'
  | 'contexts'
  | 'capabilities'
  | 'organizations'
  | 'organization'
  | 'invitations'
  | 'invitation'
  | 'invitableRoles'
  | 'invitationPolicy'
  | 'version';

export function object(value: unknown): value is Record<string, unknown> {
  return value !== null && typeof value === 'object' && !Array.isArray(value);
}
export function fields(value: unknown, keys: readonly string[]): value is Record<string, unknown> {
  return (
    object(value) &&
    Object.keys(value).length === keys.length &&
    keys.every((key) => Object.hasOwn(value, key))
  );
}
export function version(value: unknown): value is string {
  return (
    typeof value === 'string' &&
    /^(0|[1-9][0-9]{0,18})$/.test(value) &&
    (value.length < 19 || value <= '9223372036854775807')
  );
}
export function text(
  value: unknown,
  maximum: number,
  empty = false,
  allowControls = false,
): value is string {
  if (typeof value !== 'string' || value.length > maximum || (!empty && value.trim().length === 0))
    return false;
  for (const character of value) {
    const code = character.codePointAt(0)!;
    if (
      code === 0 ||
      (!allowControls && (code < 32 || (code >= 127 && code <= 159))) ||
      (code >= 0xd800 && code <= 0xdfff)
    )
      return false;
  }
  return true;
}
export const displayName = (value: unknown): value is string => text(value, 200, false, true);
export const slug = (value: unknown): value is string =>
  text(value, 63) && /^[a-z0-9]+(?:-[a-z0-9]+)*$/.test(value);
const nullableText = (value: unknown, maximum: number) => value === null || text(value, maximum);
const nullableId = (value: unknown) => value === null || identifier(value);
const scopes = new Set(['Tenant', 'Organization']);
const states = new Set(['Active', 'Suspended', 'Revoked']);
const organizationStates = new Set(['Active', 'Suspended', 'Archived']);
export function grant(value: unknown): value is { scope: 'Tenant' | 'Organization'; key: string } {
  return (
    fields(value, ['scope', 'key']) &&
    typeof value.scope === 'string' &&
    scopes.has(value.scope) &&
    typeof value.key === 'string' &&
    PERMISSION_PAIRS.includes(value.scope + ':' + value.key)
  );
}
export function grants(
  value: unknown,
): value is { scope: 'Tenant' | 'Organization'; key: string }[] {
  return (
    Array.isArray(value) &&
    value.length <= PERMISSION_PAIRS.length &&
    value.every(grant) &&
    new Set(value.map((item) => item.scope + ':' + item.key)).size === value.length
  );
}
export function profileInput(value: unknown): boolean {
  return (
    fields(value, ['displayName', 'preferredLocale']) &&
    nullableText(value.displayName, 128) &&
    nullableText(value.preferredLocale, 35)
  );
}
/** The same bounded ASCII mailbox grammar as the invitation API; no alias folding. */
export function invitationEmail(value: unknown): value is string {
  if (
    typeof value !== 'string' ||
    value.length === 0 ||
    value.length > 254 ||
    Array.from(value).some((character) => character.charCodeAt(0) > 127)
  )
    return false;
  const parts = value.split('@');
  if (parts.length !== 2) return false;
  const [local, domain] = parts as [string, string];
  return (
    local.length > 0 &&
    local.length <= 64 &&
    !local.startsWith('.') &&
    !local.endsWith('.') &&
    !local.includes('..') &&
    /^[a-zA-Z0-9.!#$%&'*+\-/=?^_`{|}~]+$/.test(local) &&
    domain
      .split('.')
      .every(
        (label) =>
          label.length > 0 &&
          label.length <= 63 &&
          /^[a-zA-Z0-9](?:[a-zA-Z0-9-]*[a-zA-Z0-9])?$/.test(label),
      )
  );
}
export function lifetimeDays(value: unknown): value is number {
  return typeof value === 'number' && Number.isInteger(value) && value >= 1 && value <= 30;
}
export function utcInstant(value: unknown): value is string {
  if (
    typeof value !== 'string' ||
    !/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|\+00:00)$/.test(value)
  )
    return false;
  const timestamp = Date.parse(value);
  return (
    Number.isFinite(timestamp) &&
    new Date(timestamp).toISOString().slice(0, 19) === value.slice(0, 19)
  );
}
function invitation(value: unknown): boolean {
  return (
    fields(value, [
      'invitationId',
      'email',
      'organizationId',
      'roleId',
      'roleVersion',
      'status',
      'expiresAt',
      'version',
      'deliveryStatus',
      'acceptanceDisposition',
    ]) &&
    identifier(value.invitationId) &&
    invitationEmail(value.email) &&
    value.email === value.email.toLowerCase() &&
    nullableId(value.organizationId) &&
    identifier(value.roleId) &&
    version(value.roleVersion) &&
    typeof value.status === 'string' &&
    ['Pending', 'Accepted', 'Revoked', 'Expired'].includes(value.status) &&
    utcInstant(value.expiresAt) &&
    version(value.version) &&
    typeof value.deliveryStatus === 'string' &&
    ['Queued', 'SubmissionAccepted', 'Failed', 'Unresolved', 'Unavailable'].includes(
      value.deliveryStatus,
    ) &&
    (value.status === 'Accepted'
      ? value.acceptanceDisposition === 'created' ||
        value.acceptanceDisposition === 'already_member'
      : value.acceptanceDisposition === null)
  );
}
function pageInfo(value: unknown): boolean {
  return (
    fields(value, ['nextCursor', 'previousCursor', 'hasNext', 'hasPrevious']) &&
    (value.nextCursor === null || text(value.nextCursor, 1024)) &&
    value.previousCursor === null &&
    typeof value.hasNext === 'boolean' &&
    value.hasPrevious === false &&
    value.hasNext === (value.nextCursor !== null)
  );
}
function page(value: unknown, item: (entry: unknown) => boolean): boolean {
  return (
    fields(value, ['items', 'pageInfo']) &&
    Array.isArray(value.items) &&
    value.items.length <= 100 &&
    value.items.every(item) &&
    pageInfo(value.pageInfo)
  );
}
function member(value: unknown, detail: boolean): boolean {
  const keys = [
    'membershipId',
    'userId',
    'organizationId',
    'status',
    'displayName',
    'preferredLocale',
  ];
  if (detail) keys.push('roleIds', 'version');
  return (
    fields(value, keys) &&
    identifier(value.membershipId) &&
    isActorId(value.userId) &&
    nullableId(value.organizationId) &&
    typeof value.status === 'string' &&
    states.has(value.status) &&
    (detail || value.status !== 'Revoked') &&
    nullableText(value.displayName, 128) &&
    nullableText(value.preferredLocale, 35) &&
    (!detail ||
      (version(value.version) &&
        Array.isArray(value.roleIds) &&
        value.roleIds.length <= ROLE_TEMPLATES.length &&
        value.roleIds.every(identifier) &&
        new Set(value.roleIds).size === value.roleIds.length))
  );
}
function role(value: unknown, detail: boolean): boolean {
  const keys = ['roleId', 'builtInKey', 'capabilityScope', 'version'];
  if (detail) keys.push('grants', 'adoptedReleaseVersion', 'adoptedReleaseFingerprint');
  return (
    fields(value, keys) &&
    identifier(value.roleId) &&
    typeof value.builtInKey === 'string' &&
    typeof value.capabilityScope === 'string' &&
    ROLE_TEMPLATES.includes(value.builtInKey + ':' + value.capabilityScope) &&
    version(value.version) &&
    (!detail ||
      (grants(value.grants) &&
        (value.adoptedReleaseVersion === 1 || isRegistryRelease(value.adoptedReleaseVersion)) &&
        typeof value.adoptedReleaseFingerprint === 'string' &&
        /^[0-9a-f]{64}$/.test(value.adoptedReleaseFingerprint)))
  );
}
function organization(value: unknown): boolean {
  return (
    fields(value, ['organizationId', 'slug', 'displayName', 'status', 'isDefault', 'version']) &&
    identifier(value.organizationId) &&
    slug(value.slug) &&
    displayName(value.displayName) &&
    typeof value.status === 'string' &&
    organizationStates.has(value.status) &&
    typeof value.isDefault === 'boolean' &&
    version(value.version)
  );
}
function context(value: unknown): boolean {
  if (
    !fields(value, [
      'tenantId',
      'organizationId',
      'tenantName',
      'organizationName',
      'entryOrigin',
      'canUseCurrentHost',
    ]) ||
    !isTenantId(value.tenantId) ||
    !nullableId(value.organizationId) ||
    !displayName(value.tenantName) ||
    !(value.organizationId === null
      ? value.organizationName === null
      : displayName(value.organizationName)) ||
    typeof value.entryOrigin !== 'string' ||
    typeof value.canUseCurrentHost !== 'boolean'
  )
    return false;
  try {
    const url = new URL(value.entryOrigin);
    return url.protocol === 'https:' && url.origin === value.entryOrigin;
  } catch {
    return false;
  }
}
// Ordered cumulative pairs, with the exact TenantAdmin delta introduced by each release.
const release = (start: number, count: number) =>
  Object.freeze({ count, delta: Object.freeze(PERMISSION_PAIRS.slice(start, count)) });
export const REGISTRY_RELEASES = Object.freeze({
  2: release(5, 8),
  3: release(8, 9),
  4: release(9, 10),
});

export function isRegistryRelease(value: unknown): value is keyof typeof REGISTRY_RELEASES {
  return typeof value === 'number' && Object.hasOwn(REGISTRY_RELEASES, value);
}

function permissions(value: unknown): boolean {
  if (!fields(value, ['items', 'release']) || !Array.isArray(value.items)) return false;
  const release = value.release;
  if (
    !fields(release, ['version', 'fingerprint', 'tenantAdminDelta']) ||
    !isRegistryRelease(release.version)
  )
    return false;
  const { count, delta } = REGISTRY_RELEASES[release.version];
  const allowed = PERMISSION_PAIRS.slice(0, count);
  return (
    value.items.length === count &&
    value.items.every(
      (item) =>
        fields(item, ['scope', 'key', 'labelKey', 'canGrant']) &&
        typeof item.scope === 'string' &&
        typeof item.key === 'string' &&
        allowed.includes(item.scope + ':' + item.key) &&
        text(item.labelKey, 200) &&
        typeof item.canGrant === 'boolean',
    ) &&
    new Set(value.items.map((item) => item.scope + ':' + item.key)).size === count &&
    typeof release.fingerprint === 'string' &&
    /^[0-9a-f]{64}$/.test(release.fingerprint) &&
    grants(release.tenantAdminDelta) &&
    release.tenantAdminDelta.length === delta.length &&
    release.tenantAdminDelta.every((item) => delta.includes(item.scope + ':' + item.key))
  );
}
export const CAPABILITY_FLAGS = Object.freeze([
  'canReadTenantMembers',
  'canReadOrganizationMembers',
  'canWriteMemberProfiles',
  'canManageMemberships',
  'canReadRoles',
  'canChangeRoleGrants',
  'canAdoptRoleRelease',
  'canWriteOwnProfile',
  'canManageOrganizations',
  'canManageCustomFields',
  'canManageFederation',
] as const);

export function isAdministrationSuccess(shape: AdministrationShape, value: unknown): boolean {
  switch (shape) {
    case 'invitation':
      return invitation(value);
    case 'invitations':
      return page(value, invitation);
    case 'invitableRoles':
      return (
        fields(value, ['items']) &&
        Array.isArray(value.items) &&
        value.items.length <= ROLE_TEMPLATES.length &&
        value.items.every((item) => role(item, false)) &&
        new Set(value.items.map((item) => item.roleId)).size === value.items.length &&
        new Set(value.items.map((item) => item.builtInKey + ':' + item.capabilityScope)).size ===
          value.items.length
      );
    case 'invitationPolicy':
      return (
        fields(value, ['days', 'present', 'version', 'canEdit']) &&
        lifetimeDays(value.days) &&
        typeof value.canEdit === 'boolean' &&
        (value.present === true
          ? version(value.version)
          : value.present === false && value.version === null && value.days === 14)
      );
    case 'version':
      return fields(value, ['version']) && version(value.version);
    case 'members':
      return page(value, (item) => member(item, false));
    case 'member':
      return member(value, true);
    case 'erasureTarget':
      return (
        fields(value, ['membershipId', 'status', 'revokedAt']) &&
        identifier(value.membershipId) &&
        value.status === 'Revoked' &&
        utcInstant(value.revokedAt)
      );
    case 'profile':
      return (
        fields(value, ['displayName', 'preferredLocale', 'version']) &&
        profileInput({
          displayName: value.displayName,
          preferredLocale: value.preferredLocale,
        }) &&
        version(value.version)
      );
    case 'role':
      return role(value, true);
    case 'roles':
      return (
        fields(value, ['items']) &&
        Array.isArray(value.items) &&
        value.items.length === ROLE_TEMPLATES.length &&
        value.items.every((item) => role(item, false)) &&
        new Set(value.items.map((item) => item.roleId)).size === ROLE_TEMPLATES.length &&
        new Set(value.items.map((item) => item.builtInKey + ':' + item.capabilityScope)).size ===
          ROLE_TEMPLATES.length
      );
    case 'permissions':
      return permissions(value);
    case 'contexts':
      return page(value, context);
    case 'capabilities':
      return (
        fields(value, CAPABILITY_FLAGS) &&
        CAPABILITY_FLAGS.every((flag) => typeof value[flag] === 'boolean')
      );
    case 'organization':
      return organization(value);
    case 'organizations':
      return (
        fields(value, ['items', 'defaultOrganizationId', 'tenantVersion', 'pageInfo']) &&
        Array.isArray(value.items) &&
        value.items.length <= 100 &&
        value.items.every(organization) &&
        nullableId(value.defaultOrganizationId) &&
        version(value.tenantVersion) &&
        pageInfo(value.pageInfo)
      );
  }
}
