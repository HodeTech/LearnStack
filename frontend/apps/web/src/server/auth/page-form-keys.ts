import { ROLE_TEMPLATES, PERMISSION_PAIRS } from '@learnstack/sdk';

import type { NativePageSnapshot, PageView } from './page-contract.js';

// Only one page is prepared per response. Independent pages can reuse offsets,
// while controls rendered together (including native fallbacks) never share a key.
export const grantCount = Math.max(
  ...['Tenant', 'Organization'].map(
    (scope) => PERMISSION_PAIRS.filter((pair) => pair.startsWith(scope + ':')).length,
  ),
);
const slots = {
  profile: 0,
  toggleMember: 1,
  revokeMember: 2,
  adoptRelease: grantCount,
  createInvitation: 0,
  reissueInvitation: 0,
  revokeInvitation: 1,
  invitationPolicy: 0,
  publishField: 0,
  removeField: 1,
  fieldBuilder: 10,
  nativeFieldBuilder: 11,
  cancelRequest: 0,
  revokeExport: 1,
  requestErasure: 0,
} as const;
const extendedSlots = {
  ...slots,
  answers: 30,
  nativeAnswers: 31,
  requestExport: 32,
} as const;

const standaloneCount = Math.max(...Object.values(slots)) + 1;

const rows = {
  membershipRole: [3, ROLE_TEMPLATES.length],
  roleGrant: [0, grantCount],
  removeAnswer: [40, 40],
  grantConsent: [80, 40],
  withdrawConsent: [120, 40],
  withdrawHistory: [160, 20],
} as const;
export type PageForm = keyof typeof extendedSlots | readonly [keyof typeof rows, number];

export function pageFormCount(kind: PageView['kind']) {
  if (kind === 'profile') return rows.withdrawHistory[0] + rows.withdrawHistory[1];
  if (kind === 'member') return rows.removeAnswer[0] + rows.removeAnswer[1];
  return standaloneCount;
}

export function pageFormKey(snapshot: NativePageSnapshot, form: PageForm): string {
  let offset: number;
  if (typeof form === 'string') {
    offset = extendedSlots[form];
  } else {
    const [name, row] = form;
    const [start, count] = rows[name];
    if (!Number.isInteger(row) || row < 0 || row >= count)
      throw new Error('Prepared form unavailable');
    offset = start + row;
  }
  const key = snapshot.formKeys[offset];
  if (!key || !/^[A-Za-z0-9_-]{43}$/.test(key)) throw new Error('Prepared form unavailable');
  return key;
}
