// @vitest-environment node
import { afterEach, describe, expect, it, vi } from 'vitest';

import { BFF_COOKIES, bffCookies } from './cookies';
import type { NativeRetainedDataRequestCaller } from './native-operation-contract';
import { BFF_LIMITS } from './session-store';
import { bffFixture, bffHost, bffOpaque, bffRequest, bffSource } from '../../test/bff-fixture';
import { SnapshotWire } from '../../test/page-response-fixture';

const path = '/api/auth/entry/continue';
const epoch = 1_800_000_000;
type Fixture = ReturnType<typeof bffFixture>;
type Prior = Awaited<ReturnType<Fixture['enter']>>;
const fixtures: Fixture[] = [];

afterEach(async () => {
  for (const f of fixtures.splice(0)) {
    await f.requestRuntime.stop();
    await f.store.stop();
    f.publicAdmission.shutdown();
  }
});

async function fixture(retainedDataRequest?: NativeRetainedDataRequestCaller) {
  const f = bffFixture({ retainedDataRequest });
  fixtures.push(f);
  const prior = await f.enter();
  const previous = (await f.provider.redeem.mock.results[0]!.value) as Awaited<
    ReturnType<typeof f.provider.redeem>
  >;
  f.advance(1_123);
  const proof = 'csrfToken=' + prior.finished.entry.csrfToken;
  const post = (form: string, cookie = prior.cookie, origin = 'https://' + bffHost) =>
    f.http.handle(bffRequest(path, { method: 'POST', cookie, form, headers: { origin } }));
  async function start(activity = 'data') {
    const response = (await post(proof + '&activity=' + activity))!;
    expect(response.status).toBe(303);
    expect(response.headers.get('referrer-policy')).toBe('no-referrer');
    expect(response.headers.get('location')).toBe('https://identity.example.test/authorize');
    const [edit] = response.headers.getSetCookie();
    expect(response.headers.getSetCookie()).toHaveLength(1);
    expect(edit).toContain('Max-Age=300; HttpOnly; Secure; SameSite=Lax');
    const pair = edit!.split(';')[0]!;
    const name = pair.split('=')[0]!;
    expect(name.startsWith(BFF_COOKIES.login)).toBe(true);
    const state = name.slice(BFF_COOKIES.login.length);
    const cookie = prior.cookie + '; ' + pair;
    const callback = (host = bffHost, jar = cookie) =>
      f.http.handle(
        bffRequest('/api/auth/callback/keycloak?code=one&state=' + state, { host, cookie: jar }),
      );
    return { callback, cookie, name };
  }
  const fresh = {
    ...previous,
    identity: { ...previous.identity, authTime: epoch + 2 },
    accessToken: 'new-access-canary',
  };
  return { f, prior, previous, fresh, start, post, proof };
}

function pinned(f: Fixture, prior: Prior, target: '/account/data' | '/account/consents') {
  const wire = new SnapshotWire();
  const binding = { host: bffHost, peer: bffSource, method: 'GET', target };
  const { signal, cleaned } = f.runNative(wire, binding, () => {
    if (target === '/account/data') {
      const lease = f.requestRuntime.nativeDataRequestResponse(binding);
      f.store.retainDataRequests(prior.binding, lease, 'entry');
      lease.publish({ kind: 'data_request_result', status: 200 });
      wire.native.write('first verified batch');
      return lease;
    }
    const lease = f.requestRuntime.nativeConsentResponse(binding);
    const retention = f.store.retainConsent(prior.binding, lease);
    expect(retention.expiresAt).toBe(prior.finished.entry.expiresAt);
    expect(retention.remainingMs).toBe(BFF_LIMITS.transactionMs - 1123);
    return lease;
  });
  return { wire, signal, cleaned };
}

describe('ADR-0110 retained interactive re-entry', () => {
  it('admits only the current entry, exact Origin, CSRF and one closed activity', async () => {
    const { f, prior, post, proof } = await fixture();
    const form = proof + '&activity=data';
    for (const body of [
      proof,
      form + '&activity=data',
      form + '&group=tenant',
      form + '&returnTo=/studio',
      proof + '&activity=other',
    ])
      expect((await post(body))?.status).toBe(400);
    expect((await post(form, prior.cookie, 'https://other.test'))?.status).toBe(400);
    expect((await post('activity=data&csrfToken=' + bffOpaque()))?.status).toBe(403);
    expect((await post(form, ''))?.headers.get('location')).toBe('/api/auth/signin');
    f.advance(BFF_LIMITS.transactionMs);
    expect((await post(form))?.headers.get('location')).toBe('/api/auth/signin');
    expect(f.provider.begin).toHaveBeenCalledTimes(1);
    expect(f.provider.refresh).not.toHaveBeenCalled();
  });

  it.each(['data', 'consents'])(
    'renews only %s, fences concurrent challenges and aborts stalled personal responses',
    async (activity) => {
      const { f, prior, fresh, start } = await fixture();
      const transfer = pinned(f, prior, '/account/data');
      const consent = pinned(f, prior, '/account/consents');
      try {
        const sibling = await start();
        const challenge = await start(activity);
        expect(f.provider.begin).toHaveBeenLastCalledWith(
          'https://' + bffHost + '/api/auth/callback/keycloak',
          expect.any(AbortSignal),
          'retained_continuation',
        );
        expect(transfer.signal.aborted).toBe(false);
        f.advance(1_000);
        f.provider.redeem.mockResolvedValueOnce(fresh);
        const response = (await challenge.callback())!;
        expect(response.status).toBe(303);
        expect(response.headers.get('location')).toBe('/account/' + activity);
        expect(response.headers.get('cache-control')).toBe('no-store');
        expect(await response.text()).toBe('null');
        expect(response.headers.getSetCookie().join(' ')).not.toMatch(/canary|subject|session=/);
        const cookies = bffCookies(
          response.headers
            .getSetCookie()
            .map((v) => v.split(';')[0])
            .filter((v) => !v!.endsWith('='))
            .join('; '),
        );
        const handle = cookies.get(BFF_COOKIES.entry)!;
        expect(handle).not.toBe(prior.binding.handle);
        expect(cookies.get(BFF_COOKIES.browser)).toBe(prior.binding.browser);
        expect(f.native.self).toHaveBeenCalledExactlyOnceWith(
          fresh.accessToken,
          { host: bffHost, source: bffSource },
          expect.any(AbortSignal),
        );
        expect(f.native.verifyAssociation).toHaveBeenCalledTimes(1);
        expect(f.native.admit).not.toHaveBeenCalled();
        expect(f.native.bootstrap).not.toHaveBeenCalled();
        expect(f.provider.refresh).not.toHaveBeenCalled();
        expect(transfer.signal.aborted).toBe(true);
        expect(transfer.wire.destroyed).toBe(true);
        expect(consent.signal.aborted).toBe(true);
        await expect(f.store.entry(prior.binding, bffSource)).rejects.toMatchObject({
          reason: 'revoked',
        });
        const next = await f.store.entry({ ...prior.binding, handle }, bffSource);
        expect(next.csrfToken).not.toBe(prior.finished.entry.csrfToken);
        expect(next.expiresAt).toBe(prior.finished.entry.expiresAt + 1123);
        for (const pending of [challenge, sibling]) {
          const stale = (await pending.callback())!;
          expect(stale.headers.getSetCookie()).toEqual([]);
          expect(stale.status).toBe(400);
        }
        expect(f.provider.redeem).toHaveBeenCalledTimes(2);
      } finally {
        for (const value of [transfer, consent]) {
          value.wire.destroy();
          value.wire.drainCallbacks();
          await value.cleaned;
        }
      }
    },
  );

  it.each([
    'missing',
    'stale-second',
    'future',
    'fraction',
    'broker',
    'issuer',
    'subject',
    'unchanged',
    'missing-user',
    'unverified-access',
    'cancelled',
    'expired',
  ])('withholds a new handle and returns to fixed sign-in on %s', async (failure) => {
    const { f, previous, fresh, start } = await fixture();
    const challenge = await start();
    f.advance(failure === 'expired' ? BFF_LIMITS.transactionMs : 1_000);
    const identity = {
      ...fresh.identity,
      ...(failure === 'missing' ? { authTime: undefined } : {}),
      ...(failure === 'stale-second' ? { authTime: epoch + 1 } : {}),
      ...(failure === 'future' ? { authTime: epoch + 3 } : {}),
      ...(failure === 'fraction' ? { authTime: epoch + 1.5 } : {}),
      ...(failure === 'subject' ? { subject: 'another-person' } : {}),
      ...(failure === 'issuer' ? { issuer: 'https://other.example.test' } : {}),
      ...(failure === 'broker' ? { idp: 'lsf-' + 'a'.repeat(32) } : {}),
    };
    if (failure === 'cancelled')
      f.provider.redeem.mockRejectedValueOnce(new Error('private-canary'));
    else
      f.provider.redeem.mockResolvedValueOnce({
        ...fresh,
        identity,
        accessToken: failure === 'unchanged' ? previous.accessToken : fresh.accessToken,
      });
    if (failure === 'missing-user')
      f.native.self.mockResolvedValueOnce({ state: 'missing', federationAlias: null });
    if (failure === 'unverified-access')
      f.native.verifyAssociation.mockImplementationOnce(() => {
        throw new Error('private-canary');
      });
    const refused = (await challenge.callback())!;
    expect(refused.headers.get('location')).toBe('/api/auth/signin');
    expect(refused.headers.getSetCookie()).toEqual([
      expect.stringContaining(challenge.name + '=;'),
    ]);
    expect(await refused.text()).toBe('null');
    expect(f.provider.refresh).not.toHaveBeenCalled();
    const replay = (await challenge.callback())!;
    expect(replay.status).toBe(400);
    expect(replay.headers.getSetCookie()).toEqual([]);
    expect(f.provider.redeem).toHaveBeenCalledTimes(failure === 'expired' ? 1 : 2);
  });

  it('binds host, browser and proof without burning an unrelated transaction and honours entry logout', async () => {
    const { f, start, prior } = await fixture();
    const { callback, cookie, name } = await start();
    for (const wrong of [
      await callback('other.example.test:3000'),
      await callback(bffHost, cookie.replace(prior.binding.browser, bffOpaque())),
      await callback(bffHost, prior.cookie + '; ' + name + '=' + bffOpaque()),
    ]) {
      expect(wrong?.status).toBe(400);
      expect(wrong?.headers.getSetCookie()).toEqual([]);
    }
    expect(f.store.counts().transactionRecords).toBe(1);
    f.store.discardEntry(prior.binding, prior.finished.entry.csrfToken);
    expect((await callback())?.status).toBe(400);
    expect(f.provider.redeem).toHaveBeenCalledTimes(1);
  });

  it('refuses a brokered prior entry before provider work, even if its host binding is valid', async () => {
    const { f, previous } = await fixture();
    const alias = 'lsf-' + 'a'.repeat(32);
    f.provider.redeem.mockResolvedValueOnce({
      ...previous,
      identity: { ...previous.identity, idp: alias },
    });
    f.native.self.mockResolvedValueOnce({ state: 'missing', federationAlias: alias });
    const prior = await f.enter();
    await expect(
      f.store.continueEntry(prior.binding, bffSource, prior.finished.entry.csrfToken, 'data'),
    ).rejects.toMatchObject({ reason: 'reauthenticate' });
    expect(f.provider.begin).toHaveBeenCalledTimes(2);
  });

  it('permits completion after prior expiry within the new fixed authorization only', async () => {
    const { f, start, fresh } = await fixture();
    f.advance(295_000);
    const { callback } = await start();
    f.advance(10_000);
    f.store.sweep();
    f.provider.redeem.mockResolvedValueOnce({
      ...fresh,
      identity: { ...fresh.identity, authTime: epoch + 306 },
    });
    expect((await callback())?.headers.get('location')).toBe('/account/data');
    expect(f.store.counts().owners).toBe(1);
    f.advance(BFF_LIMITS.transactionMs - 10_000);
    f.store.sweep();
    expect(f.store.counts().owners).toBe(0);
  });

  it('aborts a stalled retained transfer at access expiry before the entry deadline', async () => {
    const { f, previous } = await fixture(async () => ({
      kind: 'success',
      status: 200,
      data: { version: '1' },
      etag: null,
      location: null,
      replayed: false,
    }));
    f.provider.redeem.mockResolvedValueOnce({ ...previous, accessExpiresAt: 65_000 });
    const prior = await f.enter();
    const transfer = pinned(f, prior, '/account/data');
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] });
    try {
      await f.store.retainedDataRequest(
        prior.binding,
        bffSource,
        {
          kind: 'mintRetainedDataExportTicket',
          group: 'tenant',
          id: 'request',
        },
        prior.finished.entry.csrfToken,
        transfer.signal,
      );
      vi.advanceTimersByTime(65_000 - 1_123 - 1);
      expect(transfer.signal.aborted).toBe(false);
      vi.advanceTimersByTime(1);
      expect(transfer.signal.aborted).toBe(true);
      expect(transfer.wire.destroyed).toBe(true);
    } finally {
      vi.useRealTimers();
      transfer.wire.destroy();
      transfer.wire.drainCallbacks();
      await transfer.cleaned;
    }
  });

  it('keeps one credential through a pinned retained ticket and releases it after response cleanup', async () => {
    const retained = vi.fn<NativeRetainedDataRequestCaller>(async () => ({
      kind: 'success',
      status: 200,
      data: { version: '1' },
      etag: null,
      location: null,
      replayed: false,
    }));
    const { f, previous } = await fixture(retained);
    f.provider.redeem.mockResolvedValueOnce({ ...previous, accessExpiresAt: 65_000 });
    const prior = await f.enter();
    const transfer = pinned(f, prior, '/account/data');
    const operation = {
      kind: 'mintRetainedDataExportTicket',
      group: 'tenant',
      id: 'request',
    } as const;
    const call = (signal?: AbortSignal) =>
      f.store.retainedDataRequest(
        prior.binding,
        bffSource,
        operation,
        prior.finished.entry.csrfToken,
        signal,
      );
    try {
      await call(transfer.signal);
      f.advance(8_000);
      await f.store.retainedDataRequest(
        prior.binding,
        bffSource,
        {
          kind: 'readRetainedDataExportChunkBatch',
          group: 'tenant',
          id: 'request',
          ticket: 'owned',
          startIndex: 0,
          count: 8,
        },
        prior.finished.entry.csrfToken,
        transfer.signal,
      );
      expect(f.provider.refresh).not.toHaveBeenCalled();
      expect(retained.mock.calls.map(([token]) => token)).toEqual([
        previous.accessToken,
        previous.accessToken,
      ]);
    } finally {
      transfer.wire.destroy();
      transfer.wire.drainCallbacks();
      await transfer.cleaned;
    }
    await call();
    expect(f.provider.refresh).toHaveBeenCalledTimes(1);
  });
});
