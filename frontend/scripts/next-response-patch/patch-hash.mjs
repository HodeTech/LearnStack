import { isUtf8 } from 'node:buffer';
import { createHash } from 'node:crypto';

// pnpm 9.12.3's patch identity is base32(MD5(normalized UTF-8)). SHA-256
// independently authenticates the carrier; the MD5 value is only a lock key.
export function pnpmPatchHash(text) {
  // Valid UTF-8 without CR survives decode/normalize/re-encode byte-for-byte.
  // Keep malformed UTF-8 and every CR on the original normalization path.
  const normalized =
    Buffer.isBuffer(text) && isUtf8(text) && !text.includes(13) ? text : normalizePatchText(text);
  const bytes = createHash('md5').update(normalized).digest();
  const alphabet = 'abcdefghijklmnopqrstuvwxyz234567';
  let buffer = 0;
  let bits = 0;
  let output = '';
  for (const byte of bytes) {
    buffer = (buffer << 8) | byte;
    bits += 8;
    while (bits >= 5) {
      bits -= 5;
      output += alphabet[(buffer >>> bits) & 31];
    }
  }
  if (bits) output += alphabet[(buffer << (5 - bits)) & 31];
  return output;
}

function normalizePatchText(text) {
  const decoded = Buffer.isBuffer(text) ? text.toString('utf8') : text;
  return decoded.replaceAll('\r\n', '\n');
}
