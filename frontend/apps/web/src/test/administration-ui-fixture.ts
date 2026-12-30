import type {
  NativePageSnapshot,
  PageMemberDetail,
  PageRole,
  PageView,
} from '../server/auth/page-contract';
import { isNativeReturnPath } from '../server/auth/session-path';

export const uiMemberId = '019a154b-0000-7000-8000-000000000011';
export const uiRoleId = '019a154b-0000-7000-8000-000000000022';
export const uiOtherRoleId = '019a154b-0000-7000-8000-000000000033';
export const uiMember: PageMemberDetail = {
  membershipId: uiMemberId,
  displayName: '<Member>',
  preferredLocale: 'en',
  status: 'Active',
  inCurrentScope: true,
  organizationScoped: false,
  version: '9223372036854775807',
  roleIds: [uiRoleId],
  canWriteProfile: true,
  canChangeStatus: true,
  canReplaceRoles: true,
};
export const uiRole: PageRole = {
  roleId: uiRoleId,
  builtInKey: 'TenantAdmin',
  capabilityScope: 'Tenant',
  version: '9007199254740993',
};
export const uiOtherRole: PageRole = {
  roleId: uiOtherRoleId,
  builtInKey: 'Instructor',
  capabilityScope: 'Tenant',
  version: '1',
};

function screenPath(view: PageView): string {
  switch (view.kind) {
    case 'data_request':
      return '/studio/data-requests/' + view.request.id;
    case 'invitation':
      return '/studio/invitations/' + view.invitation.invitationId;
    case 'member':
      return '/studio/members/' + view.member.membershipId;
    case 'role':
      return '/studio/roles/' + view.role.roleId;
    case 'custom_field':
      return '/studio/custom-fields/' + view.definition.definitionId;
    case 'profile':
      return '/portal/profile';
    case 'portal':
    case 'studio':
      return '/' + view.kind;
    case 'data_request_erasure':
      return '/studio/data-requests/erasure';
    default:
      return '/studio/' + view.kind.replaceAll('_', '-');
  }
}

export function administrationSnapshot(
  view: PageView,
  overrides: Partial<NativePageSnapshot> = {},
): NativePageSnapshot {
  const path = screenPath(view);
  if (!isNativeReturnPath(path)) throw new Error('Invalid test screen');
  return {
    target: path,
    site: {
      displayName: 'Institution',
      defaultLocale: 'en',
      enabledLocales: ['en', 'tr'],
      theme: null,
      showPlatformAttribution: true,
    },
    session: {
      state: 'authenticated',
      displayName: 'Admitted institution',
      csrfToken: 'A'.repeat(43),
      expiresAt: Date.now() + 180_000,
      limitedByAbsolute: false,
    },
    scopeKind: 'tenant',
    capabilities: {
      canReadTenantMembers: true,
      canReadOrganizationMembers: false,
      canWriteMemberProfiles: true,
      canManageMemberships: true,
      canReadRoles: true,
      canChangeRoleGrants: true,
      canAdoptRoleRelease: true,
      canWriteOwnProfile: true,
      canManageOrganizations: true,
      canManageCustomFields: true,
      canManageFederation: false,
    },
    ownProfile: {
      displayName: 'My contextual name',
      preferredLocale: 'en',
      version: '9007199254740995',
    },
    profileState: 'available',
    formKeys: Array.from(
      { length: 180 },
      (_, index) => String(index).padStart(3, '0') + 'K'.repeat(40),
    ),
    outcome: { kind: 'ready', view },
    ...overrides,
  };
}
