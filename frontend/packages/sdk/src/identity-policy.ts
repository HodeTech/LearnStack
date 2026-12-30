/** The registry assigns tenant IDs. LearnStack issues its own resource IDs as UUIDv7. */
export const PLATFORM_TENANT_ID = '00000000-0000-7000-8000-000000000002';
const SYSTEM_ACTOR_ID = '00000000-0000-7000-8000-000000000001';
export function isCanonicalUuid(value: unknown): value is string {
  return (
    typeof value === 'string' &&
    /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/.test(value) &&
    value !== '00000000-0000-0000-0000-000000000000'
  );
}
export function isTenantId(value: unknown): value is string {
  return (
    isCanonicalUuid(value) &&
    /[1-8]/.test(value.charAt(14)) &&
    /[89ab]/.test(value.charAt(19)) &&
    value !== PLATFORM_TENANT_ID
  );
}
/** Caller-selected LearnStack resources exclude both platform sentinels (UuidV7.IsResourceId). */
export function isPlatformId(value: unknown): value is string {
  return (
    typeof value === 'string' &&
    value !== PLATFORM_TENANT_ID &&
    value !== SYSTEM_ACTOR_ID &&
    /^[0-9a-f]{8}-[0-9a-f]{4}-7[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/.test(value)
  );
}

export function isActorId(value: unknown): value is string {
  return isPlatformId(value);
}

export const ROLE_TEMPLATES = Object.freeze([
  'TenantAdmin:Tenant',
  'Instructor:Tenant',
  'Learner:Tenant',
  'Guardian:Tenant',
  'Editor:Tenant',
  'OrgAdmin:Organization',
  'OrgInstructor:Organization',
  'Learner:Organization',
]);
export const PERMISSION_PAIRS = Object.freeze([
  'Tenant:identity.membership.admin',
  'Tenant:identity.role.admin',
  'Tenant:identity.membership_profile.write',
  'Organization:identity.membership.admin',
  'Organization:identity.membership_profile.write',
  'Tenant:tenancy.organization.admin',
  'Tenant:tenancy.locale.write',
  'Tenant:tenancy.setting.write',
  'Tenant:customization.custom_field.admin',
  'Tenant:identity.federation.admin',
]);
