// @vitest-environment node
import { afterEach, describe, expect, it, vi } from 'vitest';

import { BFF_COOKIES, bffCookies } from './cookies';
import type { NativeRetainedDataRequestCaller } from './native-operation-contract';
import { BFF_LIMITS } from './session-store';
import { bffFixture, bffHost, bffOpaque, bffRequest, bffSource } from '../../test/bff-fixture';
import { heldWork, SnapshotWire } from '../../test/page-response-fixture';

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

const retainedPage = async (): ReturnType<NativeRetainedDataRequestCaller> => ({
  kind: 'success',
  status: 200,
  etag: null,
  location: null,
  replayed: false,
  data: {
    items: [],
    pageInfo: { nextCursor: null, previousCursor: null, hasNext: false, hasPrevious: false },
  },
});

async function fixture(retainedDataRequest?: NativeRetainedDataRequestCaller) {
  const f = bffFixture({ retainedDataRequest, retainedConsent: retainedPage });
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
    const callback = (host = bffHost, jar = cookie, signal?: AbortSignal) =>
      f.http.handle(
        bffRequest('/api/auth/callback/keycloak?code=one&state=' + state, {
          host,
          cookie: jar,
          signal,
        }),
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

function pinned(
  f: Fixture,
  prior: Prior,
  target: '/account/data' | '/account/consents',
  pendingEnd?: () => void,
) {
  const wire = new SnapshotWire();
  wire.deferFinish = !!pendingEnd;
  const binding = { host: bffHost, peer: bffSource, method: 'GET', target };
  const { lease, retention } = f.runNative(wire, binding, () => {
    if (target === '/account/data') {
      const lease = f.requestRuntime.nativeDataRequestResponse(binding);
      const retention = f.store.retainDataRequests(prior.binding, lease, 'entry');
      lease.publish({ kind: 'data_request_result', status: 200 });
      if (pendingEnd) wire.native.end('retained data page', pendingEnd);
      else wire.native.write('first verified batch');
      return { lease, retention };
    }
    const lease = f.requestRuntime.nativeConsentResponse(binding);
    const retention = f.store.retainConsent(prior.binding, lease);
    if (pendingEnd) {
      lease.publish({ kind: 'consent_result', status: 200 });
      wire.native.end('retained consent page', pendingEnd);
    }
    return { lease, retention };
  });
  expect(retention.expiresAt).toBe(prior.finished.entry.expiresAt);
  return { wire, signal: lease.signal, cleaned: lease.cleaned, retention };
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
        const completed = vi.fn();
        const pending = challenge.callback().finally(completed);
        await vi.waitFor(() => expect(transfer.signal.aborted).toBe(true));
        expect(transfer.wire.destroyed).toBe(true);
        expect(transfer.wire.callbacks).toHaveLength(1);
        expect(consent.signal.aborted).toBe(true);
        await expect(
          f.store.start({
            host: bffHost,
            source: bffSource,
            browser: prior.binding.browser,
            returnPath: '/',
          }),
        ).rejects.toMatchObject({ reason: 'transaction' });
        expect((await sibling.callback())?.status).toBe(400);
        expect(completed).not.toHaveBeenCalled();
        for (const value of [transfer, consent]) value.wire.drainCallbacks();
        const response = (await pending)!;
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
        await expect(f.store.entry(prior.binding, bffSource)).rejects.toMatchObject({
          reason: 'revoked',
        });
        const next = await f.store.entry({ ...prior.binding, handle }, bffSource);
        expect(next.csrfToken).not.toBe(prior.finished.entry.csrfToken);
        expect(next.expiresAt).toBe(prior.finished.entry.expiresAt + 1123);
        for (const replay of [challenge, sibling]) {
          const stale = (await replay.callback())!;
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

  it.each(['/account/consents', '/account/data'] as const)(
    'destroys a stalled end(body) for %s before publishing the replacement',
    async (target) => {
      const { f, prior, fresh, start } = await fixture();
      const ended = vi.fn();
      const page = pinned(f, prior, target, ended);
      try {
        const challenge = await start(target === '/account/consents' ? 'consents' : 'data');
        f.advance(1_000);
        f.provider.redeem.mockResolvedValueOnce(fresh);
        expect(page.wire.writableEnded).toBe(true);
        expect(page.wire.destroyed).toBe(false);
        const pending = challenge.callback();
        await vi.waitFor(() => expect(page.signal.aborted).toBe(true));
        expect(page.wire.destroyed).toBe(true);
        await page.cleaned;
        expect((await pending)?.headers.get('location')).toBe(target);
        expect(f.store.counts().owners).toBe(1);
        expect(f.requestRuntime.counts()).toBe(0);
        expect(ended).not.toHaveBeenCalled();
        expect(page.wire.listenerCount('finish')).toBe(0);
      } finally {
        page.wire.destroy();
        page.wire.drainCallbacks();
        await page.cleaned;
      }
    },
  );

  it('keeps a racing exchange fenced until its provider work settles', async () => {
    const { f, fresh, start } = await fixture();
    const first = await start();
    const second = await start();
    const held = heldWork();
    f.advance(1_000);
    f.provider.redeem
      .mockImplementationOnce(async () => {
        await held.promise;
        return fresh;
      })
      .mockResolvedValueOnce({ ...fresh, accessToken: 'second-fresh-access' });
    const losing = first.callback();
    const completed = vi.fn();
    try {
      await vi.waitFor(() => expect(f.provider.redeem).toHaveBeenCalledTimes(2));
      const winning = second.callback().finally(completed);
      await vi.waitFor(() => expect(f.store.counts().owners).toBe(2));
      expect(completed).not.toHaveBeenCalled();
      held.finish();
      const refused = (await losing)!;
      expect(refused.headers.get('location')).toBe('/api/auth/signin');
      expect(refused.headers.getSetCookie()).toEqual([expect.stringContaining(first.name + '=;')]);
      expect((await winning)?.headers.get('location')).toBe('/account/data');
      expect(f.store.counts().owners).toBe(1);
    } finally {
      held.finish();
    }
  });

  it.each(['cancel', 'logout', 'entry expiry', 'access expiry', 'refresh expiry'])(
    'withholds publication on %s during prior response settlement',
    async (failure) => {
      const { f, prior, fresh, start } = await fixture();
      const transfer = pinned(f, prior, '/account/data');
      const controller = new AbortController();
      try {
        const challenge = await start();
        f.advance(1_000);
        f.provider.redeem.mockResolvedValueOnce({
          ...fresh,
          ...(failure === 'access expiry' ? { accessExpiresAt: 3_000 } : {}),
          ...(failure === 'refresh expiry' ? { refreshExpiresAt: 3_000 } : {}),
        });
        const completed = vi.fn();
        const pending = challenge
          .callback(undefined, undefined, controller.signal)
          .finally(completed);
        await vi.waitFor(() => expect(transfer.signal.aborted).toBe(true));
        if (failure === 'cancel') controller.abort();
        else if (failure === 'logout') {
          const { issuer, subject, sid } = fresh.identity;
          f.store.applyProviderLogout({
            issuer,
            subject,
            sid,
            jti: 'during-settlement',
            fingerprint: 'a'.repeat(64),
            issuedAt: epoch * 1000 + 2_000,
            expiresAt: epoch * 1000 + 120_000,
          });
        } else f.advance(failure === 'entry expiry' ? BFF_LIMITS.transactionMs : 1_000);
        expect(completed).not.toHaveBeenCalled();
        transfer.wire.drainCallbacks();
        const response = (await pending)!;
        expect(response.headers.get('location')).toBe('/api/auth/signin');
        expect(response.headers.getSetCookie()).toEqual([
          expect.stringContaining(challenge.name + '=;'),
        ]);
        expect(f.store.counts().owners).toBe(0);
      } finally {
        transfer.wire.destroy();
        transfer.wire.drainCallbacks();
        await transfer.cleaned;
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

  it.each(['data', 'consents'])(
    'shortens all outstanding views after a %s read refresh and never extends them',
    async (kind) => {
      const { f, previous } = await fixture(retainedPage);
      f.provider.redeem.mockResolvedValueOnce({ ...previous, accessExpiresAt: 55_000 });
      const prior = await f.enter();
      const data = pinned(f, prior, '/account/data');
      const consent = pinned(f, prior, '/account/consents');
      const csrf = prior.finished.entry.csrfToken;
      const read = () =>
        kind === 'data'
          ? f.store.retainedDataRequest(
              prior.binding,
              bffSource,
              { kind: 'listRetainedDataRequestScopes' },
              csrf,
              data.signal,
            )
          : f.store.retainedConsent(
              prior.binding,
              bffSource,
              { kind: 'listOwnConsentScopes' },
              csrf,
              consent.signal,
            );
      f.provider.refresh.mockResolvedValueOnce({
        ...previous,
        accessExpiresAt: 54_000,
        refreshExpiresAt: 58_000,
      });
      vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] });
      try {
        await read();
        expect(f.provider.refresh).toHaveBeenCalledTimes(1);
        for (const view of [data, consent]) {
          expect(view.retention.remainingMs).toBe(58_000 - 1_123);
          expect(view.retention.expiresAt).toBe(epoch * 1000 + 58_000);
        }
        f.advance(1_000);
        vi.advanceTimersByTime(1_000);
        await read();
        expect(f.provider.refresh).toHaveBeenCalledTimes(2);
        for (const view of [data, consent]) {
          expect(view.retention.remainingMs).toBe(58_000 - 2_123);
          expect(view.retention.expiresAt).toBe(epoch * 1000 + 58_000);
        }
        vi.advanceTimersByTime(58_000 - 2_123 - 1);
        for (const view of [data, consent]) expect(view.signal.aborted).toBe(false);
        vi.advanceTimersByTime(1);
        for (const view of [data, consent]) expect(view.signal.aborted).toBe(true);
      } finally {
        vi.useRealTimers();
        for (const view of [data, consent]) {
          view.wire.destroy();
          view.wire.drainCallbacks();
          await view.cleaned;
        }
      }
    },
  );

  it.each(['access', 'refresh'])(
    'aborts a stalled retained transfer at %s expiry before the entry deadline',
    async (kind) => {
      const { f, previous } = await fixture(async () => ({
        kind: 'success',
        status: 200,
        data: { version: '1' },
        etag: null,
        location: null,
        replayed: false,
      }));
      f.provider.redeem.mockResolvedValueOnce({
        ...previous,
        accessExpiresAt: kind === 'access' ? 65_000 : 55_000,
      });
      f.provider.refresh.mockResolvedValueOnce({ ...previous, refreshExpiresAt: 65_000 });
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
    },
  );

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
