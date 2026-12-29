import { describe, expect, it, vi } from 'vitest';

import { createAdministrationServerSdk } from './administration-server.js';
import { createAuthenticatedServerSdk } from './authenticated-server.js';
import { createServerSdk } from './server.js';

const native = 256 * 1024;
const calls = [
  [
    'public',
    8 * 1024 * 1024,
    (response: Response, signal: AbortSignal) =>
      createServerSdk(async () => response).getSite({ signal }),
  ],
  [
    'account',
    native,
    (response: Response, signal: AbortSignal) =>
      createAuthenticatedServerSdk(async () => response).getAccountSite({ signal }),
  ],
  [
    'federation',
    native,
    (response: Response, signal: AbortSignal) =>
      createAdministrationServerSdk(async () => response).getFederationConnection({ signal }),
  ],
  [
    'custom fields',
    native,
    (response: Response, signal: AbortSignal) =>
      createAdministrationServerSdk(async () => response).getOwnCustomFields({ signal }),
  ],
] as const;

describe.each(calls)('%s streaming response', (_name, limit, call) => {
  it.each([200, 503])(
    'cancels on the first extra byte for HTTP %s despite a false length',
    async (status) => {
      const cancel = vi.fn();
      const size = status === 200 ? limit : native;
      const pull = vi.fn((controller: ReadableStreamDefaultController<Uint8Array>) => {
        controller.enqueue(new Uint8Array(size));
        controller.enqueue(Uint8Array.of(1));
      });
      const stream = new ReadableStream({ pull, cancel }, { highWaterMark: 0 });
      const response = new Response(stream, {
        status,
        headers: {
          'Content-Length': '1',
          'Content-Type': status === 200 ? 'application/json' : 'application/problem+json',
        },
      });
      expect(await call(response, new AbortController().signal)).toEqual({
        kind: 'invalid-response',
        reason: status === 200 ? 'invalid-success' : 'invalid-problem',
      });
      expect(pull).toHaveBeenCalledOnce();
      expect(cancel).toHaveBeenCalledOnce();
      expect(stream.locked).toBe(false);
    },
  );
  it('aborts a blocked body read', async () => {
    const controller = new AbortController();
    const cancel = vi.fn();
    const stream = new ReadableStream<Uint8Array>(
      {
        pull() {
          controller.abort();
        },
        cancel,
      },
      { highWaterMark: 0 },
    );
    expect(await call(new Response(stream), controller.signal)).toEqual({ kind: 'cancelled' });
    expect(cancel).toHaveBeenCalledOnce();
    expect(stream.locked).toBe(false);
  });
  it('distinguishes stream failure from invalid JSON and malformed UTF-8', async () => {
    const stream = new ReadableStream<Uint8Array>({
      start(controller) {
        controller.error(new SyntaxError('private'));
      },
    });
    const signal = new AbortController().signal;
    expect(await call(new Response(stream), signal)).toEqual({ kind: 'transport-error' });
    for (const payload of ['{', Uint8Array.of(34, 255, 34)]) {
      expect(await call(new Response(payload), signal)).toEqual({
        kind: 'invalid-response',
        reason: 'malformed-json',
      });
    }
  });
});
it('accepts an exact-limit public response split within a UTF-8 character and checks success media type', async () => {
  const site = {
    displayName: 'İpek',
    enabledLocales: ['tr'],
    defaultLocale: 'tr',
    theme: null,
    showPlatformAttribution: true,
  };
  const bytes = new TextEncoder().encode(JSON.stringify(site));
  const split = bytes.indexOf(196) + 1;
  const stream = new ReadableStream<Uint8Array>({
    start(controller) {
      controller.enqueue(bytes.subarray(0, split));
      controller.enqueue(bytes.subarray(split));
      controller.enqueue(new Uint8Array(8 * 1024 * 1024 - bytes.length).fill(32));
      controller.close();
    },
  });
  const sdk = createServerSdk(
    async () =>
      new Response(stream, { headers: { 'Content-Type': 'application/json; charset=UTF-8' } }),
  );
  expect(await sdk.getSite()).toEqual({ kind: 'success', status: 200, data: site });
  expect(await createServerSdk(async () => new Response(JSON.stringify(site))).getSite()).toEqual({
    kind: 'invalid-response',
    reason: 'invalid-success',
  });
});
