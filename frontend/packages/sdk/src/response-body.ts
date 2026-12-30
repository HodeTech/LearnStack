import type { ApiResult } from './api-result.js';

const NATIVE_RESPONSE_BYTES = 256 * 1024;

/** Public GETs only succeed with 200. Other responses never need the catalog budget. */
export const publicResponseLimits = Object.freeze({
  successBytes: 8 * 1024 * 1024,
  problemBytes: NATIVE_RESPONSE_BYTES,
});
// Fetch exposes decoded chunks but may retain the encoded Content-Length.
// Only use a declared length for early refusal when it measures those chunks.
export function exceedsDeclaredLimit(headers: Headers, limit: number): boolean {
  const encoding = headers.get('content-encoding')?.toLowerCase();
  if (encoding && encoding !== 'identity') return false;
  const declared = headers.get('content-length');
  return declared !== null && /^\d+$/.test(declared) && Number(declared) > limit;
}

export function admittedJsonMedia(headers: Headers, success: boolean) {
  const type = headers.get('content-type');
  if (!type || type.includes(',')) return null;
  const media = type.split(';', 1)[0]?.trim().toLowerCase();
  const expected = success ? 'application/json' : 'application/problem+json';
  return media === expected ? expected : null;
}

type BodyPolicy = Readonly<{
  successBytes?: number;
  problemBytes?: number;
  parse?: (source: string, limit: number) => unknown;
  clearChunks?: boolean;
}>;
type BodyResult =
  | { kind: 'decoded'; value: unknown }
  | Extract<ApiResult<never>, { kind: 'invalid-response' | 'transport-error' | 'cancelled' }>;

/**
 * Read the actual bytes, even with absent or inaccurate Content-Length. Keep no
 * array of chunks: a one-byte view can retain an arbitrarily large backing store.
 * A cancelled read joins the transport's cancellation before releasing its lock.
 * Clear the owned buffers and, for sensitive responses, each delivered chunk.
 * Decoded text, parsed strings and transport-private buffers cannot be erased here.
 */
export async function readJsonResponse(
  response: Response,
  expected: number,
  signal?: AbortSignal,
  policy: BodyPolicy = {},
): Promise<BodyResult> {
  const success = response.status === expected;
  const limit = (success ? policy.successBytes : policy.problemBytes) ?? NATIVE_RESPONSE_BYTES;
  const invalid = {
    kind: 'invalid-response',
    reason: success ? 'invalid-success' : 'invalid-problem',
  } as const;
  if (signal?.aborted || (!success && response.status < 400)) {
    await response.body?.cancel().catch(() => undefined);
    return signal?.aborted
      ? { kind: 'cancelled' }
      : { kind: 'invalid-response', reason: 'unexpected-status' };
  }
  if (!response.body) return { kind: 'invalid-response', reason: 'malformed-json' };
  let reader: ReadableStreamDefaultReader<Uint8Array>;
  try {
    reader = response.body.getReader();
  } catch {
    return { kind: 'transport-error' };
  }
  let cancelling: Promise<void> | undefined;
  const cancel = () => {
    cancelling ??= reader.cancel().catch(() => undefined);
  };
  signal?.addEventListener('abort', cancel, { once: true });
  try {
    if (signal?.aborted) {
      cancel();
      return { kind: 'cancelled' };
    }
    if (
      !admittedJsonMedia(response.headers, success) ||
      exceedsDeclaredLimit(response.headers, limit)
    ) {
      cancel();
      return invalid;
    }
    return await readChunks(reader, limit, policy, signal, cancel, invalid);
  } catch {
    // Even a SyntaxError originating in the stream is a transport failure.
    cancel();
    return { kind: 'transport-error' };
  } finally {
    signal?.removeEventListener('abort', cancel);
    if (cancelling) await cancelling;
    reader.releaseLock();
  }
}

async function readChunks(
  reader: ReadableStreamDefaultReader<Uint8Array>,
  limit: number,
  policy: BodyPolicy,
  signal: AbortSignal | undefined,
  cancel: () => void,
  invalid: Extract<BodyResult, { kind: 'invalid-response' }>,
): Promise<BodyResult> {
  let bytes = new Uint8Array(0);
  let size = 0;
  try {
    for (;;) {
      const chunk = await reader.read();
      if (chunk.done) break;
      try {
        if (signal?.aborted) return { kind: 'cancelled' };
        const length = size + chunk.value.byteLength;
        if (length > limit) {
          cancel();
          return invalid;
        }
        if (length > bytes.length) {
          const next = new Uint8Array(Math.min(limit, Math.max(length, bytes.length * 2)));
          next.set(bytes);
          bytes.fill(0);
          bytes = next;
        }
        bytes.set(chunk.value, size);
        size = length;
      } finally {
        if (policy.clearChunks) chunk.value.fill(0);
      }
    }
    if (signal?.aborted) return { kind: 'cancelled' };
    try {
      const source = new TextDecoder('utf-8', { fatal: true }).decode(bytes.subarray(0, size));
      const value: unknown = policy.parse ? policy.parse(source, limit) : JSON.parse(source);
      return { kind: 'decoded', value };
    } catch {
      return { kind: 'invalid-response', reason: 'malformed-json' };
    }
  } finally {
    bytes.fill(0);
  }
}
