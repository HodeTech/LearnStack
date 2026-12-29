export class ResponseLimitError extends Error {}

/** Copy just the delivered views and keep no chunk list. The transport owns
 * cancellation and releases its reader. A sensitive caller clears the returned
 * view after Response has taken its own copy. */
export async function readBoundedBody(
  limit: number,
  read: () => Promise<ReadableStreamReadResult<Uint8Array>>,
  clearChunks = false,
): Promise<Uint8Array> {
  let body = new Uint8Array(0);
  let size = 0;
  try {
    for (;;) {
      const chunk = await read();
      if (chunk.done) return body.subarray(0, size);
      try {
        const length = size + chunk.value.byteLength;
        if (length > limit) throw new ResponseLimitError();
        if (length > body.length) {
          const next = new Uint8Array(Math.min(limit, Math.max(length, body.length * 2)));
          next.set(body);
          if (clearChunks) body.fill(0);
          body = next;
        }
        body.set(chunk.value, size);
        size = length;
      } finally {
        if (clearChunks) chunk.value.fill(0);
      }
    }
  } catch (error) {
    if (clearChunks) body.fill(0);
    throw error;
  }
}
