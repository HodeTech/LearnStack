// @vitest-environment node
import { createHash } from 'node:crypto';

import type {
  Invitation,
  MembershipDetail,
  PermissionRegistry,
  RoleDetail,
} from '@learnstack/sdk/administration-server';
import { describe, expect, it, vi } from 'vitest';

import type { NativeOperation, NativeOperationResult } from './native-operation-contract';
import type { NativePageSnapshot, PageCapabilities } from './page-contract';
import { pageFormCount } from './page-form-keys';
import { nativeDocumentPlan, preloadPage } from './page-preload';
import { createPageSnapshotPool } from './page-snapshot-pool';
import { BffSessionError } from './session-contract';

const memberId = '019a154b-0000-7000-8000-000000000012';
const roleId = '019a154b-0000-7000-8000-000000000013';
const organizationId = '019a154b-0000-7000-8000-000000000014';
const actor = '019a154b-0000-7000-8000-000000000011';
const capabilities: PageCapabilities = {
  canReadTenantMembers: true,
  canReadOrganizationMembers: true,
  canWriteMemberProfiles: true,
  canManageMemberships: true,
  canReadRoles: true,
  canChangeRoleGrants: true,
  canAdoptRoleRelease: true,
  canWriteOwnProfile: true,
  canManageOrganizations: true,
  canManageCustomFields: true,
  canManageFederation: false,
};
const member: MembershipDetail = {
  membershipId: memberId,
  userId: actor,
  organizationId: null,
  status: 'Active',
  displayName: 'Target member',
  preferredLocale: 'en',
  roleIds: [roleId],
  version: '7',
};
const role: RoleDetail = {
  roleId,
  builtInKey: 'TenantAdmin',
  capabilityScope: 'Tenant',
  version: '8',
  grants: [{ scope: 'Tenant', key: 'identity.membership.admin' }],
  adoptedReleaseVersion: 1,
  adoptedReleaseFingerprint: 'a'.repeat(64),
};
const invitation: Invitation = {
  invitationId: memberId,
  email: 'recipient@example.test',
  organizationId: null,
  roleId,
  roleVersion: role.version,
  status: 'Pending',
  expiresAt: '2026-11-18T12:00:00Z',
  version: '9007199254740999',
  deliveryStatus: 'Queued',
  acceptanceDisposition: null,
};
const common: Omit<NativePageSnapshot, 'capabilities' | 'ownProfile' | 'profileState' | 'outcome'> =
  {
    target: '/studio',
    site: {
      displayName: 'School',
      defaultLocale: 'en',
      enabledLocales: ['en', 'tr'],
      theme: null,
      showPlatformAttribution: true,
    },
    session: {
      state: 'authenticated',
      displayName: 'School',
      expiresAt: 1800000300000,
      limitedByAbsolute: false,
      csrfToken: 'A'.repeat(43),
    },
    scopeKind: 'tenant',
    formKeys: ['owned-form-key'],
  };
function success<const T>(data: T): NativeOperationResult {
  return {
    kind: 'success' as const,
    status: 200 as const,
    data: data as Extract<NativeOperationResult, { kind: 'success' }>['data'],
    etag: null,
    location: null,
    replayed: false,
  } as NativeOperationResult;
}

function refused(status: number): NativeOperationResult {
  return {
    kind: 'api-error',
    status,
    error: { code: 'not_found' },
    problem: {
      status,
      type: 'about:blank',
      title: 'Unavailable',
      instance: '/owned',
      code: 'not_found',
      messageKey: 'lockey_not_found',
      correlationId: actor,
    },
  };
}
function fixture(overrides: Partial<Record<NativeOperation['kind'], NativeOperationResult>> = {}) {
  const results: Partial<Record<NativeOperation['kind'], NativeOperationResult>> = {
    getOwnCapabilities: success(capabilities),
    getOwnProfile: success({ displayName: 'Current actor', preferredLocale: 'tr', version: '3' }),
    getMembership: success(member),
    getOwnCustomFields: success({ membershipId: memberId, version: '7', fields: [] }),
    getMembershipCustomFields: success({ membershipId: memberId, version: '7', fields: [] }),
    listOwnConsentScopes: success({
      items: [{ membershipId: memberId, tenantId: actor, organizationId: null }],
      pageInfo: { nextCursor: null, previousCursor: null, hasNext: false, hasPrevious: false },
    }),
    listOwnConsentHistory: success({
      items: [],
      pageInfo: { nextCursor: null, previousCursor: null, hasNext: false, hasPrevious: false },
    }),
    listInvitations: success({
      items: [invitation],
      pageInfo: {
        nextCursor: 'private-invitation-cursor',
        previousCursor: null,
        hasNext: true,
        hasPrevious: false,
      },
    }),
    getInvitation: success(invitation),
    listInvitableRoles: success({ items: [role] }),
    getInvitationPolicy: success({ days: 14, present: false, version: null, canEdit: false }),
    listRoles: success({ items: [role] }),
    getRole: success(role),
    getPermissions: success<PermissionRegistry>({
      items: [
        {
          scope: 'Tenant',
          key: 'identity.membership.admin',
          labelKey: 'lockey_membership_admin',
          canGrant: true,
        },
      ],
      release: { version: 2, fingerprint: 'b'.repeat(64), tenantAdminDelta: [] },
    }),
    listMemberships: success({
      items: [{ ...member, status: 'Active' }],
      pageInfo: {
        nextCursor: 'private-api-cursor',
        previousCursor: null,
        hasNext: true,
        hasPrevious: false,
      },
    }),
    listOrganizationMemberships: success({
      items: [{ ...member, organizationId, status: 'Active' }],
      pageInfo: { nextCursor: null, previousCursor: null, hasNext: false, hasPrevious: false },
    }),
    listDataRequests: success({
      items: [],
      pageInfo: { nextCursor: null, previousCursor: null, hasNext: false, hasPrevious: false },
    }),
    ...overrides,
  };
  const read = vi.fn(
    async (operation: NativeOperation): Promise<NativeOperationResult> =>
      results[operation.kind] ?? { kind: 'invalid-request' },
  );
  const wrap = vi.fn(() => 'opaque-browser-cursor');
  return {
    read,
    wrap,
    calls: () => read.mock.calls.map(([operation]) => operation.kind),
    load: (target: string, currentOrganization: string | null = null, issuer?: string) => {
      const plan = nativeDocumentPlan(target, false);
      return preloadPage(
        plan,
        {
          ...common,
          target: plan.target,
          scopeKind: currentOrganization === null ? 'tenant' : 'organization',
        },
        currentOrganization,
        read,
        wrap,
        issuer,
      );
    },
  };
}

describe('finite native page preparation reads and safe projections', () => {
  it.each([
    ['/studio', 'studio', []],
    ['/portal', 'portal', []],
    [
      '/portal/profile',
      'profile',
      ['getOwnCustomFields', 'listOwnConsentScopes', 'listOwnConsentHistory'],
    ],
    ['/studio/members', 'members', ['listMemberships']],
    [
      '/studio/members/' + memberId,
      'member',
      ['getMembership', 'listRoles', 'getMembershipCustomFields', 'listDataRequests'],
    ],
    ['/studio/roles', 'roles', ['listRoles']],
    ['/studio/invitations', 'invitations', ['listInvitations', 'listInvitableRoles']],
    ['/studio/invitations/' + memberId, 'invitation', ['getInvitation', 'listInvitableRoles']],
    ['/studio/invitation-policy', 'invitation_policy', ['getInvitationPolicy']],
    ['/studio/roles/' + roleId, 'role', ['getRole', 'getPermissions']],
  ] as const)('loads only the finite reads for %s', async (target, kind, calls) => {
    const test = fixture();
    const result = await test.load(target);
    expect(test.calls()).toEqual(['getOwnCapabilities', 'getOwnProfile', ...calls]);
    expect(result.outcome).toMatchObject({ kind: 'ready', view: { kind } });
    expect(result.ownProfile?.preferredLocale).toBe('tr');
    expect(JSON.stringify(result)).not.toContain(actor);
    expect(JSON.stringify(result)).not.toContain('userId');
  });

  // The registry read's source release N returns release N+1 and the backend accepts only 1–3, so a
  // v3 Role discovers v4 through source 3, and a v4 Role (current, no v5) keeps the newest view, source 3.
  it.each([
    [1, 1],
    [2, 2],
    [3, 3],
    [4, 3],
  ] as const)(
    'reads the permission registry for an adopted v%i Role with source release %i',
    async (adopted, source) => {
      const test = fixture({
        getRole: success<RoleDetail>({ ...role, adoptedReleaseVersion: adopted }),
      });
      const result = await test.load('/studio/roles/' + roleId);
      expect(result.outcome).toMatchObject({ kind: 'ready', view: { kind: 'role' } });
      expect(test.read.mock.calls.map(([operation]) => operation)).toContainEqual({
        kind: 'getPermissions',
        sourceReleaseVersion: source,
      });
    },
  );
  it('accepts distinct revisions of one concept and refuses mixed keys', async () => {
    for (const key of ['answer', 'unrelated']) {
      const test = fixture({
        getCustomFieldDefinition: success({
          definitionId: actor,
          key: 'answer',
          activeRevision: null,
        }),
        listCustomFieldRevisions: success({
          items: [{ definitionId: memberId, key }],
          pageInfo: { nextCursor: null, previousCursor: null, hasNext: false, hasPrevious: false },
        }),
      });
      const result = await test.load('/studio/custom-fields/' + actor);
      expect(result.outcome.kind).toBe(key === 'answer' ? 'ready' : 'failure');
    }
  });

  it('keeps custom definition pages at twenty without reducing existing directory pages', () => {
    expect(nativeDocumentPlan('/studio/custom-fields?limit=100', false).limit).toBe(20);
    expect(nativeDocumentPlan('/studio/members?limit=100', false).limit).toBe(100);
    expect(nativeDocumentPlan('/studio/invitations?limit=25', false).limit).toBe(25);
  });
  it('does not disclose a partial profile when its custom fields read is refused', async () => {
    const test = fixture({ getOwnCustomFields: refused(403) });
    const result = await test.load('/portal/profile');
    expect(result.outcome).toMatchObject({ kind: 'failure', reason: 'denied' });
    expect(test.calls()).toEqual(['getOwnCapabilities', 'getOwnProfile', 'getOwnCustomFields']);
  });
  it('keeps a new profile ready without inventing history or requesting it', async () => {
    const test = fixture({
      listOwnConsentScopes: success({
        items: [],
        pageInfo: { nextCursor: null, previousCursor: null, hasNext: false, hasPrevious: false },
      }),
      listOwnConsentHistory: refused(404),
    });
    const result = await test.load('/portal/profile');
    expect(result.outcome).toMatchObject({ kind: 'ready', view: { kind: 'profile' } });
    expect(
      result.outcome.kind === 'ready' && result.outcome.view.kind === 'profile'
        ? result.outcome.view.consents
        : null,
    ).toBeUndefined();
    expect(test.calls()).toEqual([
      'getOwnCapabilities',
      'getOwnProfile',
      'getOwnCustomFields',
      'listOwnConsentScopes',
    ]);
  });
  it('keeps the editable profile when separately admitted consent history exceeds the combined budget', async () => {
    const labels = Object.fromEntries(
      'en tr de fr it uk es pt nl hy ka ko ja zh ar fa bg hr hu pl sv no da fi et el ro'
        .split(' ')
        .map((locale) => [locale, 'x'.repeat(128)]),
    );
    const schema = {
      $schema: 'https://json-schema.org/draft/2020-12/schema',
      type: 'object',
      properties: { value: { type: 'boolean' } },
      required: ['value'],
      additionalProperties: false,
    };
    const id = (index: number) => '019a154b-0000-7000-8000-' + String(index).padStart(12, '0');
    const notices = { en: 'Allow my profile field.', tr: 'Onay.' };
    const noticeHashes = Object.fromEntries(
      Object.entries(notices).map(([key, text]) => [
        key,
        createHash('sha256').update(text).digest('hex'),
      ]),
    );
    const items = Array.from({ length: 20 }, (_, index) => ({
      evidenceId: id(index + 100),
      sequence: '1',
      isGranted: true,
      membershipId: memberId,
      definitionId: id(index),
      definitionVersion: 1,
      purposeKey: 'purpose',
      noticeLocale: 'en',
      noticeHash: noticeHashes.en,
      noticeText: notices.en,
      labels,
    }));
    const fields = Array.from({ length: 40 }, (_, index) => ({
      conceptKey: 'key-' + String(index % 20),
      definitionId: id(index),
      schemaVersion: index < 20 ? 1 : 2,
      state: index < 20 ? 'Retired' : 'Missing',
      isRequired: false,
      consent: index < 20 ? { evidenceId: id(index + 100), sequence: '1', isGranted: true } : null,
      envelope: index < 20 ? { value: true } : null,
      definition: {
        schema,
        labels,
        piiCategory: 'Sensitive',
        sort: 0,
        purposeKey: 'purpose',
        notices,
        formLabels: null,
        status: index < 20 ? 'Deprecated' : 'Active',
        noticeHashes,
      },
    }));
    const test = fixture({
      getOwnCustomFields: success({ membershipId: memberId, version: '7', fields }),
      listOwnConsentHistory: success({
        items,
        pageInfo: { nextCursor: null, previousCursor: null, hasNext: false, hasPrevious: false },
      }),
    });
    const page = {
      ...(await test.load('/portal/profile')),
      formKeys: Array.from({ length: pageFormCount('profile') }, () => 'a'.repeat(43)),
    };
    expect(Buffer.byteLength(JSON.stringify(page))).toBeGreaterThan(256 * 1024);
    const pool = createPageSnapshotPool();
    let finish!: () => void;
    const finished = new Promise<void>((resolve) => {
      finish = resolve;
    });
    const publishPage = vi.fn();
    const { lease } = pool.reserve(
      {},
      {
        signal: new AbortController().signal,
        cleaned: finished,
        assertCurrent: vi.fn(),
        invalidate: vi.fn(),
        publishPage,
      },
    );
    try {
      lease.pin(() => true, 30_000);
      const snapshot = lease.publish(page);
      expect(publishPage).toHaveBeenCalledExactlyOnceWith(snapshot);
      expect(pool.counts().bytes).toBeLessThanOrEqual(256 * 1024);
      if (snapshot.outcome.kind !== 'ready' || snapshot.outcome.view.kind !== 'profile')
        throw new Error('Expected profile');
      const view = snapshot.outcome.view;
      expect(view.customFields?.fields).toEqual(fields);
      expect(view.consents).toBeUndefined();
      expect(view.consentHistoryIncomplete).toBe(true);
      expect(Object.isFrozen(view.customFields?.fields)).toBe(true);
    } finally {
      finish();
      await pool.stop();
    }
  });
  it('loads history only for the exact current membership and organization', async () => {
    const test = fixture();
    const result = await test.load('/portal/profile');
    expect(result.outcome).toMatchObject({
      kind: 'ready',
      view: { kind: 'profile', consents: { items: [] } },
    });
    expect(test.read).toHaveBeenLastCalledWith({
      kind: 'listOwnConsentHistory',
      membershipId: memberId,
      limit: 20,
      cursor: undefined,
    });
  });
  it.each([
    { membershipId: roleId, organizationId: null },
    { membershipId: memberId, organizationId },
  ])('does not retarget or scan another retained scope: %j', async (scope) => {
    const test = fixture({
      listOwnConsentScopes: success({
        items: [{ ...scope, tenantId: actor }],
        pageInfo: {
          nextCursor: 'next-scope',
          previousCursor: null,
          hasNext: true,
          hasPrevious: false,
        },
      }),
      listOwnConsentHistory: refused(404),
    });
    const result = await test.load('/portal/profile');
    expect(result.outcome).toMatchObject({ kind: 'ready', view: { kind: 'profile' } });
    expect(
      result.outcome.kind === 'ready' && result.outcome.view.kind === 'profile'
        ? result.outcome.view.consents
        : null,
    ).toBeUndefined();
    expect(test.calls().filter((call) => call === 'listOwnConsentScopes')).toHaveLength(1);
    expect(test.calls()).not.toContain('listOwnConsentHistory');
  });
  it('marks discovery incomplete when twenty earlier scopes leave the current membership beyond the page', async () => {
    const test = fixture({
      listOwnConsentScopes: success({
        items: Array.from({ length: 20 }, (_, index) => ({
          membershipId: `019a154b-0000-7000-8000-${String(index + 100).padStart(12, '0')}`,
          tenantId: actor,
          organizationId: null,
        })),
        pageInfo: {
          nextCursor: 'next-scope',
          previousCursor: null,
          hasNext: true,
          hasPrevious: false,
        },
      }),
    });
    const result = await test.load('/portal/profile');
    expect(result.outcome).toMatchObject({
      kind: 'ready',
      view: {
        kind: 'profile',
        consentHistoryIncomplete: true,
        customFields: { membershipId: memberId },
      },
    });
    expect(test.read).toHaveBeenLastCalledWith({ kind: 'listOwnConsentScopes', limit: 20 });
    expect(test.calls()).not.toContain('listOwnConsentHistory');
  });
  it.each(['listOwnConsentScopes', 'listOwnConsentHistory'] as const)(
    'withholds the profile when %s is refused',
    async (kind) => {
      const test = fixture({ [kind]: refused(404) });
      const result = await test.load('/portal/profile');
      expect(result.outcome).toMatchObject({ kind: 'failure' });
      if (kind === 'listOwnConsentScopes')
        expect(test.calls()).not.toContain('listOwnConsentHistory');
    },
  );
  it('uses the branch directory when only organization coverage is available and seals pagination', async () => {
    const test = fixture({
      getOwnCapabilities: success({ ...capabilities, canReadTenantMembers: false }),
    });
    await test.load('/studio/members?limit=7', organizationId);
    expect(test.calls()).toEqual([
      'getOwnCapabilities',
      'getOwnProfile',
      'listOrganizationMemberships',
    ]);
    expect(test.read).toHaveBeenLastCalledWith({ kind: 'listOrganizationMemberships', limit: 7 });
    const tenant = fixture();
    const result = await tenant.load('/studio/members');
    expect(tenant.wrap).toHaveBeenCalledExactlyOnceWith('private-api-cursor');
    expect(result.outcome).toMatchObject({
      kind: 'ready',
      view: { endCursor: 'opaque-browser-cursor', hasNextPage: true },
    });
    expect(JSON.stringify(result)).not.toContain('private-api-cursor');
  });

  it('allows independent member management without requesting inaccessible role choices', async () => {
    const test = fixture({ getOwnCapabilities: success({ ...capabilities, canReadRoles: false }) });
    const result = await test.load('/studio/members/' + memberId);
    expect(test.calls()).toEqual([
      'getOwnCapabilities',
      'getOwnProfile',
      'getMembership',
      'getMembershipCustomFields',
      'listDataRequests',
    ]);
    expect(result.outcome).toMatchObject({
      kind: 'ready',
      view: {
        roles: null,
        member: { canWriteProfile: true, canChangeStatus: true, canReplaceRoles: false },
      },
    });
  });

  it.each(['/studio/roles', '/studio/roles/' + roleId])(
    'withholds %s before any Role API when role reading is denied',
    async (target) => {
      const test = fixture({
        getOwnCapabilities: success({ ...capabilities, canReadRoles: false }),
      });
      const result = await test.load(target);
      expect(test.calls()).toEqual(['getOwnCapabilities', 'getOwnProfile']);
      expect(result.outcome).toMatchObject({ kind: 'failure', reason: 'denied', status: 403 });
    },
  );

  it('withholds member data before any directory API without current coverage', async () => {
    const test = fixture({
      getOwnCapabilities: success({
        ...capabilities,
        canReadTenantMembers: false,
        canReadOrganizationMembers: false,
      }),
    });
    const result = await test.load('/studio/members');
    expect(test.calls()).toEqual(['getOwnCapabilities', 'getOwnProfile']);
    expect(result.outcome).toMatchObject({ kind: 'failure', reason: 'denied' });
  });

  it('keeps a cross-scope detail read-only and uses own profile rather than target locale', async () => {
    const test = fixture({ getMembership: success({ ...member, organizationId }) });
    const result = await test.load('/studio/members/' + memberId);
    expect(result.ownProfile?.preferredLocale).toBe('tr');
    expect(result.outcome).toMatchObject({
      kind: 'ready',
      view: {
        member: {
          preferredLocale: 'en',
          inCurrentScope: false,
          organizationScoped: true,
          canWriteProfile: false,
          canChangeStatus: false,
          canReplaceRoles: false,
        },
      },
    });
    expect(JSON.stringify(result)).not.toContain(organizationId);
  });

  it.each(['Suspended', 'Revoked'] as const)(
    'retains %s lifecycle restrictions independently of permissions',
    async (status) => {
      const test = fixture({ getMembership: success({ ...member, status }) });
      expect((await test.load('/studio/members/' + memberId)).outcome).toMatchObject({
        kind: 'ready',
        view: {
          member: {
            canWriteProfile: false,
            canChangeStatus: status === 'Suspended',
            canReplaceRoles: status === 'Suspended',
          },
        },
      });
    },
  );

  it.each([
    [false, true, null, false, true],
    [true, false, null, true, false],
    [true, true, organizationId, false, false],
  ] as const)(
    'keeps grant editing and release adoption separate within exact held scope',
    async (change, adopt, organization, expectedChange, expectedAdopt) => {
      const test = fixture({
        getOwnCapabilities: success({
          ...capabilities,
          canChangeRoleGrants: change,
          canAdoptRoleRelease: adopt,
        }),
      });
      expect((await test.load('/studio/roles/' + roleId, organization)).outcome).toMatchObject({
        kind: 'ready',
        view: {
          canChangeGrants: expectedChange,
          canAdoptRelease: expectedAdopt,
        },
      });
    },
  );

  it('treats missing exact own profile as legitimate on a derived branch', async () => {
    const test = fixture({ getOwnProfile: refused(404) });
    const result = await test.load('/portal/profile', organizationId);
    expect(result).toMatchObject({
      ownProfile: null,
      profileState: 'missing',
      outcome: { kind: 'ready', view: { kind: 'profile', canWrite: false } },
    });
    expect(test.calls()).toEqual(['getOwnCapabilities', 'getOwnProfile']);
  });

  it.each([
    [400, 'invalid_cursor'],
    [403, 'denied'],
    [404, 'not_found'],
    [429, 'busy'],
    [503, 'unavailable'],
  ] as const)(
    'projects API %i as the closed failure %s without exposing backend metadata',
    async (status, reason) => {
      const test = fixture({ listMemberships: refused(status) });
      const result = await test.load('/studio/members');
      expect(result.outcome).toEqual({ kind: 'failure', reason, status, retryAfterSeconds: null });
      expect(JSON.stringify(result)).not.toContain(actor);
      expect(JSON.stringify(result)).not.toContain('lockey_');
    },
  );

  it('stops before optional reads when common authorization fails and preserves cancellation', async () => {
    const denied = fixture({ getOwnCapabilities: refused(403) });
    expect((await denied.load('/studio/members')).outcome.kind).toBe('failure');
    expect(denied.calls()).toEqual(['getOwnCapabilities']);
    const cancelled = fixture({ getOwnProfile: { kind: 'cancelled' } });
    await expect(cancelled.load('/studio')).rejects.toThrow(BffSessionError);
    expect(cancelled.calls()).toEqual(['getOwnCapabilities', 'getOwnProfile']);
  });

  it.each([
    [37, true, 37],
    [86_400, true, 86_400],
    [0, true, null],
    [86_401, true, null],
    [37, false, null],
  ] as const)(
    'projects only a bounded rate-limit retry hint (%i, rate-limited=%s)',
    async (retryAfter, rateLimited, expected) => {
      const failure = refused(429);
      if (failure.kind !== 'api-error') throw new Error('Expected API refusal fixture');
      const test = fixture({
        listMemberships: {
          ...failure,
          error: rateLimited ? { code: 'rate_limited', retryAfter } : { code: 'not_found' },
        },
      });
      expect((await test.load('/studio/members')).outcome).toEqual({
        kind: 'failure',
        reason: 'busy',
        status: 429,
        retryAfterSeconds: expected,
      });
    },
  );
});

describe('invitation page authority and exact lifetime choices', () => {
  it('uses only invitable summaries when Role read is unavailable, retaining precise pinned versions', async () => {
    const test = fixture({ getOwnCapabilities: success({ ...capabilities, canReadRoles: false }) });
    const result = await test.load('/studio/invitations');
    expect(test.calls()).toEqual([
      'getOwnCapabilities',
      'getOwnProfile',
      'listInvitations',
      'listInvitableRoles',
    ]);
    expect(test.wrap).toHaveBeenCalledWith('private-invitation-cursor');
    expect(result.outcome).toMatchObject({
      kind: 'ready',
      view: {
        kind: 'invitations',
        endCursor: 'opaque-browser-cursor',
        roles: [{ roleId, version: role.version }],
        items: [{ version: invitation.version, roleVersion: role.version, canReissue: true }],
      },
    });
    expect(JSON.stringify(result)).not.toContain('private-invitation-cursor');
  });

  it('does not synthesize a grantable Role or replacement pin for changed or missing choices', async () => {
    for (const roles of [[], [{ ...role, version: '9' }]]) {
      const test = fixture({ listInvitableRoles: success({ items: roles }) });
      expect((await test.load('/studio/invitations/' + memberId)).outcome).toMatchObject({
        kind: 'ready',
        view: {
          kind: 'invitation',
          invitation: { canRevoke: true, canReissue: false, roleVersion: role.version },
        },
      });
      expect(test.calls()).not.toContain('listRoles');
    }
  });

  it('preserves both accepted dispositions without deriving membership permissions', async () => {
    for (const acceptanceDisposition of ['created', 'already_member'] as const) {
      const test = fixture({
        getInvitation: success({ ...invitation, status: 'Accepted', acceptanceDisposition }),
      });
      const page = await test.load('/studio/invitations/' + memberId);
      expect(page.outcome).toMatchObject({
        kind: 'ready',
        view: {
          invitation: {
            acceptanceDisposition,
            canRevoke: false,
            canReissue: false,
          },
        },
      });
      expect(test.calls()).not.toContain('getMembership');
    }
  });

  it('uses policy canEdit rather than invitation-management flags and refuses branch scope before its getter', async () => {
    const test = fixture({
      getOwnCapabilities: success({ ...capabilities, canManageMemberships: false }),
      getInvitationPolicy: success({ days: 14, present: true, version: '0', canEdit: true }),
    });
    expect((await test.load('/studio/invitation-policy')).outcome).toMatchObject({
      kind: 'ready',
      view: {
        kind: 'invitation_policy',
        policy: { present: true, version: '0', canEdit: true },
      },
    });
    test.read.mockClear();
    expect((await test.load('/studio/invitation-policy', organizationId)).outcome).toMatchObject({
      kind: 'failure',
      reason: 'denied',
    });
    expect(test.calls()).toEqual(['getOwnCapabilities', 'getOwnProfile']);
  });

  it('owns pagination only on the exact invitation list and refuses unknown detail routing', () => {
    expect(nativeDocumentPlan('/studio/invitations?limit=25&cursor=YQ', false)).toMatchObject({
      kind: 'invitations',
      limit: 25,
      cursor: 'YQ',
    });
    for (const target of [
      '/studio/invitations/' + memberId + '?cursor=YQ',
      '/studio/invitation-policy?limit=10',
      '/studio/invitations/not-a-uuid',
      '/studio/unknown/' + roleId,
    ])
      expect(() => nativeDocumentPlan(target, false)).toThrow();
  });

  it('ADR-0099: reads the federation detail only for a tenant-scope federation administrator and derives the IdP values server-side', async () => {
    const alias = 'lsf-' + 'a'.repeat(32);
    const connection = {
      connectionId: '019a154b-0000-7000-8000-0000000000cc',
      protocol: 'saml',
      alias,
      displayName: 'Acme SSO',
      issuerOrEntityId: 'https://idp.example/entity',
      status: 'draft',
      source: 'metadata_url',
      clientId: null,
      configurationRevision: '1',
      configurationDigest: 'a'.repeat(64),
      desiredDigest: 'a'.repeat(64),
      lastProviderDigest: null,
      pending: null,
      testExpiresAt: null,
      version: '2',
    };
    const issuer = 'https://keycloak.example/realms/learnstack';
    const test = fixture({
      getOwnCapabilities: success({ ...capabilities, canManageFederation: true }),
      getFederationConnection: success({ connection, provider: 'matches' }),
    });
    const ready = await test.load('/studio/federation', null, issuer);
    expect(test.calls()).toEqual([
      'getOwnCapabilities',
      'getOwnProfile',
      'getFederationConnection',
    ]);
    expect(ready.outcome).toMatchObject({
      kind: 'ready',
      view: {
        kind: 'federation',
        federation: {
          connection: { alias, status: 'draft' },
          provider: 'matches',
          values: {
            redirectUri: issuer + '/broker/' + alias + '/endpoint',
            entityId: issuer,
            descriptorUrl: issuer + '/broker/' + alias + '/endpoint/descriptor',
          },
        },
      },
    });
    expect(
      (await test.load('/studio/federation', null, 'http://evil.example/realms/x')).outcome,
    ).toMatchObject({ view: { federation: { values: null } } });
    test.read.mockClear();
    expect((await test.load('/studio/federation', organizationId, issuer)).outcome).toMatchObject({
      kind: 'failure',
      reason: 'denied',
    });
    expect(test.calls()).toEqual(['getOwnCapabilities', 'getOwnProfile']);
    const plain = fixture();
    expect((await plain.load('/studio/federation', null, issuer)).outcome).toMatchObject({
      kind: 'failure',
      reason: 'denied',
    });
    expect(plain.calls()).not.toContain('getFederationConnection');
  });
});
