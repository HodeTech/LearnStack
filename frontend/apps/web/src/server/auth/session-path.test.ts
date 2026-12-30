import { isPlatformId } from '@learnstack/sdk';
import { expect, expectTypeOf, it } from 'vitest';

import type { NativeReturnPath } from './session-contract';
import { isNativeReturnPath, isScreenId } from './session-path';

const id = '019a154b-0000-7000-8000-000000000011';
it('admits fixed screens at compile time and brands only validated detail URLs', () => {
  expectTypeOf('/studio/data-requests/erasure' as const).toMatchTypeOf<NativeReturnPath>();
  expectTypeOf('/studio/members/arbitrary' as const).not.toMatchTypeOf<NativeReturnPath>();
  const screen: string = '/studio/members/' + id;
  expectTypeOf(screen).not.toMatchTypeOf<NativeReturnPath>();
  if (!isNativeReturnPath(screen)) throw new Error('Detail screen refused');
  expectTypeOf(screen).toMatchTypeOf<NativeReturnPath>();
});

it.each([
  id,
  '00000000-0000-7000-8000-000000000001',
  '00000000-0000-7000-8000-000000000002',
  id.toUpperCase(),
  id.replace('-7', '-4'),
  id.replace('-8', '-c'),
  '',
  id + '?x',
  id + '/',
])('keeps standalone ingress and detail screens aligned with platform IDs (%j)', (value) => {
  expect(isScreenId(value)).toBe(isPlatformId(value));
  for (const group of ['members', 'roles', 'custom-fields', 'invitations', 'data-requests']) {
    expect(isNativeReturnPath('/studio/' + group + '/' + value)).toBe(isPlatformId(value));
  }
});
