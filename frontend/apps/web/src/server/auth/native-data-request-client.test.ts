// @vitest-environment node
import { describe, expect, it, vi } from 'vitest';

import {
  createNativeAdministrationCaller,
  createNativeRetainedDataRequestCaller,
} from './native-administration-client';
import { createNativeApiTransport, NATIVE_API_MAX_BYTES } from './native-api-transport';
import type { RetainedDataRequestOperation } from './native-operation-contract';

const id = '019a154b-0000-7000-8000-000000000011';
const tenant = '019a154b-0000-7000-8000-0000000000ff';
const configuration = {
  apiOrigin: 'https://api.example.test',
  secret: 'private-hop-'.padEnd(48, 'x'),
  nativeSourceSecret: Buffer.from(Array.from({ length: 32 }, (_, index) => index + 1)).toString(
    'base64url',
  ),
};
const binding = { host: 'institution.example.test:3000', source: '203.0.113.19' };
const json = (value: unknown, status = 200, headers: Record<string, string> = {}) =>
  new Response(JSON.stringify(value), {
    status,
    headers: { 'content-type': 'application/json', 'cache-control': 'no-store', ...headers },
  });
const signal = () => new AbortController().signal;

describe('native data-request operation sources (ADR-0106 § 9)', () => {
  it('performs the retained set selector-free and nothing else on the retained caller', async () => {
    const transport = vi.fn<typeof fetch>(async () =>
      json({
        items: [],
        pageInfo: { nextCursor: null, previousCursor: null, hasNext: false, hasPrevious: false },
      }),
    );
    const caller = createNativeRetainedDataRequestCaller(configuration, transport);
    expect(
      (
        await caller(
          'owned-token',
          binding,
          { kind: 'listRetainedDataRequests', group: 'tenant', limit: 20 },
          signal(),
        )
      ).kind,
    ).toBe('success');
    expect(transport.mock.calls[0]![0]).toBe(
      'https://api.example.test/api/v1/identity/data-request-entry/requests?group=tenant&limit=20',
    );
    const headers = new Headers(transport.mock.calls[0]![1]!.headers);
    expect(headers.get('X-LearnStack-Native-Session-Secret')).toBe(
      configuration.nativeSourceSecret,
    );
    expect(headers.has('X-LearnStack-Native-Tenant-Id')).toBe(false);
    expect(headers.has('X-LearnStack-Native-Organization-Id')).toBe(false);
    for (const operation of [
      { kind: 'listOwnDataRequests', limit: 20 },
      { kind: 'listOwnConsentScopes' },
      { kind: 'getOwnCapabilities' },
    ])
      expect(
        await caller(
          'owned-token',
          binding,
          operation as unknown as RetainedDataRequestOperation,
          signal(),
        ),
      ).toEqual({ kind: 'invalid-request' });
    expect(transport).toHaveBeenCalledOnce();
  });

  it('keeps own operations in the session scope and refuses retained ones on the session caller', async () => {
    const transport = vi.fn<typeof fetch>(async () =>
      json({ id, kind: 'export', status: 'requested', version: '0' }, 202, {
        etag: '"0"',
        location: '/api/v1/identity/me/data-requests/' + id,
      }),
    );
    const caller = createNativeAdministrationCaller(configuration, transport);
    const scoped = { ...binding, tenantId: tenant, organizationId: null };
    const result = await caller(
      'owned-token',
      scoped,
      { kind: 'createOwnDataExport', idempotencyKey: 'k'.repeat(43) },
      signal(),
    );
    expect(result).toMatchObject({ kind: 'success', status: 202 });
    const init = transport.mock.calls[0]![1]!;
    expect(new Headers(init.headers).get('X-LearnStack-Native-Tenant-Id')).toBe(tenant);
    expect(new Headers(init.headers).get('Idempotency-Key')).toBe('k'.repeat(43));
    expect(
      await caller(
        'owned-token',
        scoped,
        { kind: 'listRetainedDataRequestScopes' } as never,
        signal(),
      ),
    ).toEqual({ kind: 'invalid-request' });
    expect(transport).toHaveBeenCalledOnce();
  });

  it('admits 202 as a success status and still refuses any other 2xx', async () => {
    const accepted = vi.fn<typeof fetch>(async () =>
      json({ id, kind: 'export', status: 'requested', version: '0' }, 202, {
        etag: '"0"',
        location: '/api/v1/identity/me/data-requests/' + id,
      }),
    );
    const caller = createNativeAdministrationCaller(configuration, accepted);
    const scoped = { ...binding, tenantId: tenant, organizationId: null };
    const own = { kind: 'createOwnDataExport', idempotencyKey: 'k'.repeat(43) } as const;
    expect(await caller('owned-token', scoped, own, signal())).toMatchObject({
      kind: 'success',
      status: 202,
    });
    const other = createNativeAdministrationCaller(
      configuration,
      vi.fn<typeof fetch>(async () => json({}, 203)),
    );
    await expect(other('owned-token', scoped, own, signal())).rejects.toThrow();
  });

  it('refuses a 202 for every operation whose success is 200 or 201: the transport admits it, the SDK does not', async () => {
    const transport = vi.fn<typeof fetch>(async () =>
      json({ displayName: 'Person', preferredLocale: null, version: '1' }, 202, { etag: '"1"' }),
    );
    const caller = createNativeAdministrationCaller(configuration, transport);
    const scoped = { ...binding, tenantId: tenant, organizationId: null };
    for (const operation of [
      { kind: 'getOwnProfile' },
      {
        kind: 'createInvitation',
        invitation: { email: 'person@example.test', roleId: id, roleVersion: '1' },
        idempotencyKey: 'k'.repeat(43),
      },
      { kind: 'mintOwnDataExportTicket', id },
    ] as const)
      expect(await caller('owned-token', scoped, operation, signal())).toEqual({
        kind: 'invalid-response',
        reason: 'unexpected-status',
      });
    expect(transport).toHaveBeenCalledTimes(3);
  });

  it('zeroes every buffer of a chunk body the transport read, once the response holds its own copy', async () => {
    const plain = Buffer.alloc(131072, 0x61);
    const payload = Buffer.from(
      JSON.stringify({ index: 0, count: 2, bytes: plain.toString('base64') }),
    );
    const parts = [
      new Uint8Array(payload.subarray(0, 1000)),
      new Uint8Array(payload.subarray(1000)),
    ];
    const transport = vi.fn<typeof fetch>(
      async () =>
        new Response(
          new ReadableStream<Uint8Array>({
            start(controller) {
              for (const part of parts) controller.enqueue(part);
              controller.close();
            },
          }),
          { headers: { 'content-type': 'application/json', 'cache-control': 'no-store' } },
        ),
    );
    // Observe both the initial allocation and its replacement as the reader grows.
    const assembled: Uint8Array[] = [];
    const set = Uint8Array.prototype.set;
    vi.spyOn(Uint8Array.prototype, 'set').mockImplementation(function (
      this: Uint8Array,
      source: ArrayLike<number>,
      offset?: number,
    ) {
      if (parts.includes(source as Uint8Array)) assembled.push(this);
      return set.call(this, source, offset);
    });
    const caller = createNativeAdministrationCaller(configuration, transport);
    const result = await caller(
      'owned-token',
      { ...binding, tenantId: tenant, organizationId: null },
      { kind: 'readOwnDataExportChunk', id, ticket: 'T'.repeat(42) + 'A', index: 0 },
      signal(),
    );
    expect(result).toMatchObject({
      kind: 'success',
      data: { index: 0, count: 2, bytes: plain.toString('base64') },
    });
    for (const part of parts) expect(part.every((byte) => byte === 0)).toBe(true);
    expect(assembled).toHaveLength(2);
    expect(assembled[0]!.byteLength).toBe(parts[0]!.byteLength);
    expect(assembled[1]!.byteLength).toBe(payload.byteLength);
    for (const buffer of assembled) expect(buffer.every((byte) => byte === 0)).toBe(true);
  });

  it("performs the administrator's group operations in the session's exact scope only", async () => {
    const organization = '019a154b-0000-7000-8000-0000000000ee';
    const receipt = {
      id,
      kind: 'export',
      origin: 'administrator',
      status: 'requested',
      createdAt: '2026-11-23T10:00:00Z',
      updatedAt: null,
      completedAt: null,
      lastRefusal: null,
      failureReason: null,
      retained: [],
      artifact: null,
      version: '0',
      executeAt: null,
      requestedByYou: true,
      membershipIds: [tenant.slice(0, -2) + '12'],
    };
    const transport = vi.fn<typeof fetch>(async (input) =>
      String(input).endsWith('/data-requests?limit=20')
        ? json({
            items: [receipt],
            pageInfo: {
              nextCursor: null,
              previousCursor: null,
              hasNext: false,
              hasPrevious: false,
            },
          })
        : json(receipt, 200, { etag: '"0"' }),
    );
    const caller = createNativeAdministrationCaller(configuration, transport);
    const scoped = { ...binding, tenantId: tenant, organizationId: organization };
    expect(
      (await caller('owned-token', scoped, { kind: 'listDataRequests', limit: 20 }, signal())).kind,
    ).toBe('success');
    expect(
      (await caller('owned-token', scoped, { kind: 'getDataRequest', id }, signal())).kind,
    ).toBe('success');
    expect(transport.mock.calls.map(([url]) => url)).toEqual([
      'https://api.example.test/api/v1/identity/data-requests?limit=20',
      'https://api.example.test/api/v1/identity/data-requests/' + id,
    ]);
    for (const [, init] of transport.mock.calls) {
      const headers = new Headers(init!.headers);
      expect(headers.get('X-LearnStack-Native-Tenant-Id')).toBe(tenant);
      expect(headers.get('X-LearnStack-Native-Organization-Id')).toBe(organization);
    }
    // The retained entry never performs an administrator operation.
    const retained = createNativeRetainedDataRequestCaller(configuration, transport);
    for (const operation of [
      { kind: 'listDataRequests', limit: 20 },
      { kind: 'createDataExportForSubject', membershipId: id, idempotencyKey: 'k'.repeat(43) },
    ])
      expect(
        await retained(
          'owned-token',
          binding,
          operation as unknown as RetainedDataRequestOperation,
          signal(),
        ),
      ).toEqual({ kind: 'invalid-request' });
    expect(transport).toHaveBeenCalledTimes(2);
  });
});

describe('ADR-0110 reserved transport ceiling', () => {
  const own = '/api/v1/identity/me/data-requests/' + id + '/artifact/chunk-batches';
  const retained = '/api/v1/identity/data-request-entry/chunk-batches?group=';
  const scope = { tenantId: tenant, organizationId: null };
  const limit = 1536 * 1024;
  const read = (path: string, live: boolean, size: number, status = 200, method = 'POST') => {
    const request = createNativeApiTransport(
      configuration,
      async () =>
        new Response(new Uint8Array(size), {
          status,
          headers: {
            'content-type': status >= 400 ? 'application/problem+json' : 'application/json',
          },
        }),
    );
    return request('owned-token', binding, live ? scope : null, path, { method }, signal());
  };
  it.each(['/api/v1/identity/me/data-requests', '/api/v1/identity/data-requests'])(
    'reserves 2 MiB only for live GET 200 receipt pages on %s',
    async (base) => {
      const large = NATIVE_API_MAX_BYTES + 1;
      const ceiling = 2 * 1024 * 1024;
      for (const suffix of ['', '?cursor=c%2B1', '?limit=100', '?cursor=A&limit=20']) {
        const path = base + suffix;
        const response = await read(path, true, ceiling, 200, 'GET');
        expect((await response.arrayBuffer()).byteLength).toBe(ceiling);
        await expect(read(path, true, ceiling + 1, 200, 'GET')).rejects.toThrow();
        await expect(read(path, false, large, 200, 'GET')).rejects.toThrow();
        await expect(read(path, true, large, 200, 'POST')).rejects.toThrow();
        await expect(read(path, true, large, 202, 'GET')).rejects.toThrow();
        await expect(read(path, true, large, 503, 'GET')).rejects.toThrow();
      }
      for (const suffix of [
        '/',
        '/' + id,
        '?',
        '?other=A',
        '?limit=00',
        '?limit=101',
        '?limit=1&limit=2',
        '?limit=20&cursor=A',
        '?cursor=%20',
        '?cursor=' + 'A'.repeat(1025),
      ]) {
        await expect(read(base + suffix, true, large, 200, 'GET')).rejects.toThrow();
      }
    },
  );
  it('admits exactly the two scoped 200 batch responses through the closed SDK and transport', async () => {
    for (const [path, live] of [
      [own, true],
      [retained + 'tenant', false],
      [retained + id, false],
    ] as const) {
      const response = await read(path, live, limit);
      expect((await response.arrayBuffer()).byteLength).toBe(limit);
      await expect(read(path, live, limit + 1)).rejects.toThrow();
      await expect(read(path, !live, NATIVE_API_MAX_BYTES + 1)).rejects.toThrow();
      await expect(read(path, live, NATIVE_API_MAX_BYTES + 1, 200, 'GET')).rejects.toThrow();
      await expect(read(path, live, NATIVE_API_MAX_BYTES + 1, 503)).rejects.toThrow();
      await expect(read(path, live, NATIVE_API_MAX_BYTES + 1, 202)).rejects.toThrow();
    }
    const ticket = 'T'.repeat(42) + 'A';
    const bytes = Buffer.alloc(1024 * 1024, 42).toString('base64');
    const transport = vi.fn<typeof fetch>(async () =>
      json({ startIndex: 0, count: 8, chunkCount: 512, bytes }),
    );
    const range = { ticket, id, startIndex: 0, count: 8 };
    const result = await createNativeAdministrationCaller(configuration, transport)(
      'owned-token',
      { ...binding, ...scope },
      { kind: 'readOwnDataExportChunkBatch', ...range },
      signal(),
    );
    expect(result.kind).toBe('success');
    const entry = await createNativeRetainedDataRequestCaller(configuration, transport)(
      'owned-token',
      binding,
      { kind: 'readRetainedDataExportChunkBatch', group: 'tenant', ...range },
      signal(),
    );
    expect(entry.kind).toBe('success');
    expect(transport.mock.calls.map(([url]) => url)).toEqual([
      configuration.apiOrigin + own,
      configuration.apiOrigin + retained + 'tenant',
    ]);
    expect(
      new Headers(transport.mock.calls[1]![1]!.headers).has('x-learnstack-native-tenant-id'),
    ).toBe(false);
  });
  it('leaves ordinary routes and lookalikes at 256 KiB', async () => {
    for (const [path, live] of [
      [own.replace('chunk-batches', 'chunks'), true],
      [own + '?x', true],
      [own.replace(id, 'other'), true],
      [retained + 'tenant&group=tenant', false],
      [retained + 'not-a-group', false],
      [retained.replace('chunk-batches', 'chunks') + 'tenant', false],
    ] as const) {
      await expect(read(path, live, NATIVE_API_MAX_BYTES + 1)).rejects.toThrow();
    }
  });
});
