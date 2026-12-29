/** Shared bounds for the configured transport and its closed admission snapshot. */
export const PUBLIC_API_DEADLINE_MS = 10_000;
export const MAX_PUBLIC_RESPONSE_BYTES = 8 * 1024 * 1024;

/** Both public transports own cancellation and deadlines. Copy only the delivered
 * view so a small chunk cannot retain an arbitrarily large backing buffer. */
export async function readPublicBody(
  response: Response,
  limit: number,
  read: () => Promise<ReadableStreamReadResult<Uint8Array>>,
): Promise<Uint8Array> {
  const declared = response.headers.get('content-length');
  if (declared !== null && /^[0-9]+$/.test(declared) && Number(declared) > limit)
    throw new Error('Public API response exceeds the consumer limit');
  let body = new Uint8Array(0);
  let size = 0;
  for (;;) {
    const chunk = await read();
    if (chunk.done) return body.subarray(0, size);
    const length = size + chunk.value.byteLength;
    if (length > limit) throw new Error('Public API response exceeds the consumer limit');
    if (length > body.length) {
      const next = new Uint8Array(Math.min(limit, Math.max(length, body.length * 2)));
      next.set(body);
      body = next;
    }
    body.set(chunk.value, size);
    size = length;
  }
}
