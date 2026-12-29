import { describe, expect, it } from 'vitest';

import { pageFormCount, pageFormKey } from './page-form-keys';
import type { PageForm } from './page-form-keys';
import { administrationSnapshot } from '../../test/administration-ui-fixture';

describe('finite prepared form identities', () => {
  const base = administrationSnapshot({ kind: 'profile', canWrite: true });
  const rows = (
    name:
      | 'membershipRole'
      | 'roleGrant'
      | 'removeAnswer'
      | 'grantConsent'
      | 'withdrawConsent'
      | 'withdrawHistory',
    count: number,
  ) => Array.from({ length: count }, (_, row) => [name, row] as const);
  it.each([
    [
      'profile',
      [
        'profile',
        'answers',
        'nativeAnswers',
        ...rows('removeAnswer', 40),
        ...rows('grantConsent', 40),
        ...rows('withdrawConsent', 40),
        ...rows('withdrawHistory', 20),
      ],
    ],
    [
      'member',
      [
        'profile',
        'toggleMember',
        'revokeMember',
        'requestExport',
        'answers',
        'nativeAnswers',
        ...rows('membershipRole', 8),
        ...rows('removeAnswer', 40),
      ],
    ],
    ['role', ['adoptRelease', ...rows('roleGrant', 8)]],
    ['custom_field', ['fieldBuilder', 'nativeFieldBuilder', 'publishField', 'removeField']],
    ['invitation', ['reissueInvitation', 'revokeInvitation']],
    ['data_request', ['cancelRequest', 'revokeExport']],
  ] as const)('reserves independent keys for all concurrent %s controls', (kind, forms) => {
    const snapshot = { ...base, formKeys: base.formKeys.slice(0, pageFormCount(kind)) };
    const keys = forms.map((form) => pageFormKey(snapshot, form));
    expect(new Set(keys).size).toBe(forms.length);
  });
  it('refuses missing builder keys, malformed keys and row overflow before a form can submit', () => {
    for (const formKeys of [[], Array(20).fill(''), Array(20).fill('!'.repeat(43))])
      expect(() => pageFormKey({ ...base, formKeys }, 'fieldBuilder')).toThrow(
        'Prepared form unavailable',
      );
    for (const form of [
      ['membershipRole', -1],
      ['roleGrant', 8],
      ['removeAnswer', 40],
      ['grantConsent', 0.1],
    ] as const satisfies readonly PageForm[])
      expect(() => pageFormKey(base, form)).toThrow('Prepared form unavailable');
  });
});
