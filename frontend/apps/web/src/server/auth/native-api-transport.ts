import { randomBytes } from 'node:crypto';

import {
  admittedJsonMedia,
  DATA_EXPORT_BATCH_RESPONSE_BYTES,
  exceedsDeclaredLimit,
  isTenantId,
  isPlatformId,
  receiptPageResponseLimit,
} from '@learnstack/sdk/administration-server';
import { invitationEntryResponseLimit } from '@learnstack/sdk/invitation-entry-server';

import { readBoundedBody, ResponseLimitError } from '../bounded-response.js';
import { canonicalAddress, normalizeHost, validSecret } from '../ingress.js';
import { NativeApiError } from './native-contract.js';
import type { NativeBinding, NativeScope } from './native-contract.js';

export const NATIVE_API_MAX_BYTES = 256 * 1024;

// Batches and live receipt lists can exceed 256 KiB. Match the full wire
// string, including the retained group's exact query. Problems keep the ordinary cap.
const uuidV7 = '[0-9a-f]{8}-[0-9a-f]{4}-7[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}';
const liveBatch = new RegExp(
  '^/api/v1/identity/me/data-requests/' + uuidV7 + '/artifact/chunk-batches$',
);
const retainedBatch = new RegExp(
  '^/api/v1/identity/data-request-entry/chunk-batches[?]group=(?:tenant|' + uuidV7 + ')$',
);

export const NATIVE_API_DEADLINE_MS = 10_000;
export type NativeApiConfiguration = Readonly<{
  apiOrigin: string;
  secret: string;
  nativeSourceSecret: string;
}>;
const trace = /^00-([0-9a-f]{32})-([0-9a-f]{16})-[0-9a-f]{2}$/;
export function nativeScope(value: NativeScope): boolean {
  return (
    isTenantId(value.tenantId) &&
    (value.organizationId === null || isPlatformId(value.organizationId))
  );
}
export function wireObject(value: unknown): value is Record<string, unknown> {
  return value !== null && typeof value === 'object' && !Array.isArray(value);
}
export function exactFields(
  value: unknown,
  fields: readonly string[],
): value is Record<string, unknown> {
  return (
    wireObject(value) &&
    Object.keys(value).length === fields.length &&
    fields.every((field) => Object.hasOwn(value, field))
  );
}
export function storableText(value: unknown, maximum: number): value is string {
  if (
    typeof value !== 'string' ||
    value.length === 0 ||
    value.length > maximum ||
    /^\p{White_Space}+$/u.test(value)
  )
    return false;
  for (const point of value) {
    const code = point.codePointAt(0)!;
    if (code === 0 || (code >= 0xd800 && code <= 0xdfff)) return false;
  }
  return true;
}

/** Configured native transport. Callers supply only plans built by the closed clients. */
export function createNativeApiTransport(
  configuration: NativeApiConfiguration,
  transport: typeof fetch,
) {
  let origin: URL;
  try {
    origin = new URL(configuration.apiOrigin);
  } catch {
    throw new NativeApiError('configuration');
  }
  const loopback =
    origin.protocol === 'http:' && ['localhost', '127.0.0.1', '[::1]'].includes(origin.hostname);
  const native = configuration.nativeSourceSecret;
  const decoded =
    typeof native === 'string' && /^[A-Za-z0-9_-]{43}$/.test(native)
      ? Buffer.from(native, 'base64url')
      : null;
  if (
    origin.origin !== configuration.apiOrigin ||
    (!loopback && origin.protocol !== 'https:') ||
    !validSecret(configuration.secret) ||
    !decoded ||
    decoded.length !== 32 ||
    decoded.toString('base64url') !== native ||
    decoded.every((byte) => byte === decoded[0]) ||
    native === configuration.secret
  )
    throw new NativeApiError('configuration');
  const apiOrigin = origin.origin;
  const secret = configuration.secret;
  const nativeSourceSecret = native;
  return async (
    token: string,
    binding: NativeBinding,
    scope: NativeScope | null,
    path: string,
    init: RequestInit,
    caller: AbortSignal,
  ): Promise<Response> => {
    if (
      normalizeHost(binding.host) !== binding.host ||
      canonicalAddress(binding.source) !== binding.source ||
      typeof token !== 'string' ||
      !token ||
      /[^\x21-\x7e]/.test(token) ||
      (scope !== null && !nativeScope(scope)) ||
      !path.startsWith('/api/v1/') ||
      path.includes('#') ||
      !['GET', 'PUT', 'POST', 'PATCH'].includes(init.method ?? '')
    )
      throw new NativeApiError('configuration');
    const deadline = AbortSignal.timeout(NATIVE_API_DEADLINE_MS);
    const signal = AbortSignal.any([caller, deadline]);
    const interrupted = () => {
      if (signal.aborted) throw new NativeApiError(caller.aborted ? 'cancelled' : 'deadline');
    };
    const outgoing = new Headers(init.headers);
    for (const [name] of outgoing)
      if (
        !['accept', 'content-type', 'idempotency-key', 'if-match', 'if-none-match'].includes(name)
      )
        throw new NativeApiError('configuration');
    outgoing.set('Accept', 'application/json');
    outgoing.set('Authorization', 'Bearer ' + token);
    outgoing.set('X-LearnStack-Host', binding.host);
    outgoing.set('X-LearnStack-Hop-Secret', secret);
    outgoing.set('X-LearnStack-Native-Session-Secret', nativeSourceSecret);
    outgoing.set('X-LearnStack-Visitor-Address', binding.source);
    const match = binding.traceparent?.match(trace);
    outgoing.set(
      'traceparent',
      match && match[1] !== '0'.repeat(32) && match[2] !== '0'.repeat(16)
        ? binding.traceparent!
        : '00-' + randomBytes(16).toString('hex') + '-' + randomBytes(8).toString('hex') + '-00',
    );
    if (scope !== null) {
      outgoing.set('X-LearnStack-Native-Tenant-Id', scope.tenantId);
      if (scope.organizationId !== null)
        outgoing.set('X-LearnStack-Native-Organization-Id', scope.organizationId);
    }
    let reader: ReadableStreamDefaultReader<Uint8Array> | undefined;
    let cancellation: Promise<void> | undefined;
    const cancel = () => {
      if (reader) cancellation ??= reader.cancel().catch(() => undefined);
    };
    // A data-export chunk body is decrypted plaintext. Every byte buffer read here is zeroed once the response is
    // built or refused: the returned Response holds its own copy (Fetch's body extraction copies a BufferSource).
    let body: Uint8Array | undefined;
    try {
      interrupted();
      const response = await transport(apiOrigin + path, {
        method: init.method,
        body: init.body,
        headers: outgoing,
        cache: 'no-store',
        credentials: 'omit',
        redirect: 'error',
        signal,
      });
      reader = response.body?.getReader();
      signal.addEventListener('abort', cancel, { once: true });
      if (signal.aborted) cancel();
      interrupted();
      // Validate the original headers before projecting a normalized Content-Type.
      const media = admittedJsonMedia(response.headers, response.status < 400);
      if (
        response.redirected ||
        response.headers.has('set-cookie') ||
        // The transport admits every success status an operation of the closed clients declares: 202 is a
        // data-request creation's acceptance (ADR-0106 § 10). It does not decide which operation expects which:
        // each SDK operation refuses any success status other than its own as `unexpected-status`.
        (response.status < 400 && ![200, 201, 202].includes(response.status)) ||
        media === null
      )
        throw new NativeApiError('response');
      const receiptLimit =
        response.status === 200 && init.method === 'GET' && scope !== null
          ? receiptPageResponseLimit(path)
          : undefined;
      const limit =
        response.status === 200 &&
        init.method === 'POST' &&
        (scope === null ? retainedBatch : liveBatch).test(path)
          ? DATA_EXPORT_BATCH_RESPONSE_BYTES
          : (receiptLimit ?? invitationEntryResponseLimit(path) ?? NATIVE_API_MAX_BYTES);
      if (exceedsDeclaredLimit(response.headers, limit)) throw new NativeApiError('response');
      const source = reader;
      body = source
        ? await readBoundedBody(
            limit,
            () => {
              interrupted();
              return source.read();
            },
            true,
          )
        : new Uint8Array(0);
      interrupted();
      const headers = new Headers({ 'content-type': media });
      for (const name of [
        'ETag',
        'Location',
        'Idempotency-Replayed',
        'Retry-After',
        'Cache-Control',
      ]) {
        const value = response.headers.get(name);
        if (value !== null) headers.set(name, value);
      }
      return new Response(body, { status: response.status, headers });
    } catch (error) {
      interrupted();
      if (error instanceof ResponseLimitError) throw new NativeApiError('response');
      throw error instanceof NativeApiError ? error : new NativeApiError('transport');
    } finally {
      body?.fill(0);
      signal.removeEventListener('abort', cancel);
      cancel();
      if (cancellation) await cancellation;
      reader?.releaseLock();
    }
  };
}
