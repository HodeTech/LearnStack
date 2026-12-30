import { COMPOSITE_KEYS, type CompositeKey } from './composites';
import { PRIMITIVE_KEYS, type PrimitiveKey } from './primitives';

// Keep old versions registered while any published instance references them (ADR-0013).
const supportedVersions: Record<PrimitiveKey | CompositeKey, readonly number[]> = {
  text: [1],
  markdown: [1],
  image: [1],
  video: [1],
  audio: [1],
  pdf: [1],
  code: [1],
  math: [1],
  link: [1],
  list: [1],
  tabs: [1],
  'embed-html': [1],
  'default-card': [1],
  'content-list': [1],
  'media-gallery': [1],
  'rich-page': [1],
};

export type ResolvedRenderer =
  | { readonly kind: 'primitive'; readonly key: PrimitiveKey; readonly schemaVersion: number }
  | { readonly kind: 'composite'; readonly key: CompositeKey; readonly schemaVersion: number }
  | { readonly kind: 'unknown-key' }
  | { readonly kind: 'unknown-version' };

export function isPrimitiveKey(key: string): key is PrimitiveKey {
  return (PRIMITIVE_KEYS as readonly string[]).includes(key);
}

export function isCompositeKey(key: string): key is CompositeKey {
  return (COMPOSITE_KEYS as readonly string[]).includes(key);
}

/**
 * Match an exact built-in descriptor. A future tenant block lookup must independently
 * resolve that tenant's (block key, version) before selecting a composite.
 * Unknown descriptors carry no untrusted text into either placeholder.
 */
export function resolveRendererKey({
  key,
  schemaVersion,
}: {
  readonly key: string;
  readonly schemaVersion: number;
}): ResolvedRenderer {
  if (isPrimitiveKey(key))
    return supportedVersions[key].includes(schemaVersion)
      ? { kind: 'primitive', key, schemaVersion }
      : { kind: 'unknown-version' };
  if (isCompositeKey(key))
    return supportedVersions[key].includes(schemaVersion)
      ? { kind: 'composite', key, schemaVersion }
      : { kind: 'unknown-version' };
  return { kind: 'unknown-key' };
}
