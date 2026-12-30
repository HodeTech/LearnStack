import { describe, expect, it } from 'vitest';

import {
  COMPOSITE_KEYS,
  PRIMITIVE_KEYS,
  isCompositeKey,
  isPrimitiveKey,
  resolveRendererKey,
} from './index';

describe('closed built-in renderer registry (ADR-0013, ADR-0018)', () => {
  it.each([...PRIMITIVE_KEYS, ...COMPOSITE_KEYS])(
    'resolves only the registered version of %s',
    (key) => {
      const primitive = (PRIMITIVE_KEYS as readonly string[]).includes(key);
      // An overlap is a registry error, never a silent choice between components.
      expect(isPrimitiveKey(key)).toBe(primitive);
      expect(isCompositeKey(key)).toBe(!primitive);
      expect(resolveRendererKey({ key, schemaVersion: 1 })).toEqual({
        kind: primitive ? 'primitive' : 'composite',
        key,
        schemaVersion: 1,
      });
      for (const schemaVersion of [0, -1, 1.5, 2, NaN, Infinity])
        expect(resolveRendererKey({ key, schemaVersion })).toEqual({ kind: 'unknown-version' });
    },
  );

  it.each(['', 'TEXT', 'text ', 'constructor', '__proto__', 'english.vocabulary-list'])(
    'withholds unregistered key %j even at the current version',
    (key) => {
      expect(isPrimitiveKey(key)).toBe(false);
      expect(isCompositeKey(key)).toBe(false);
      expect(resolveRendererKey({ key, schemaVersion: 1 })).toEqual({ kind: 'unknown-key' });
      expect(resolveRendererKey({ key, schemaVersion: 2 })).toEqual({ kind: 'unknown-key' });
    },
  );
});
