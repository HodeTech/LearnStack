import { fileURLToPath } from 'node:url';

import * as ts from 'typescript';
import { expect, it } from 'vitest';

import { CAPABILITY_FLAGS, REGISTRY_RELEASES } from './administration-policy.js';
import {
  isActorId,
  isPlatformId,
  isTenantId,
  PERMISSION_PAIRS,
  PLATFORM_TENANT_ID,
  ROLE_TEMPLATES,
} from './identity-policy.js';
import snapshot from '../../../../backend/openapi/v1.json';

const domain = 'Modules/Identity/LearnStack.Modules.Identity.Domain/';
const permissions = 'LearnStack.SharedKernel/Permissions/';
function read(name: string) {
  const source = ts.sys.readFile(
    fileURLToPath(new URL('../../../../backend/src/' + name + '.cs', import.meta.url)),
  );
  if (!source) throw new Error('Missing registry source ' + name);
  return source;
}
it('binds the reserved tenant and system identities to their backend values', () => {
  const sentinel = (name: string) =>
    read('LearnStack.SharedKernel/Identifiers/' + name).match(
      /(?:PlatformSentinel|SystemActor) \{ get; \} =\s*From\(Guid.Parse\("([0-9a-f-]+)"\)\)/,
    )?.[1];
  expect(sentinel('TenantId')).toBe(PLATFORM_TENANT_ID);
  expect(isTenantId(PLATFORM_TENANT_ID)).toBe(false);
  const actor = sentinel('UserId');
  expect(actor).toBeDefined();
  expect(isActorId(actor)).toBe(false);
  expect(isPlatformId(actor)).toBe(false);
  expect(isPlatformId(PLATFORM_TENANT_ID)).toBe(false);
});
it('binds the accepted role templates and permission releases to their backend declarations', () => {
  const manifest = read(domain + 'IdentityFoundationManifest');
  const release = read(domain + 'IdentityRoleRelease');
  const templates = [
    ...manifest.matchAll(/new\(BuiltInRoleKey\.(\w+), PermissionScope\.(\w+),/g),
  ].map(([, name, scope]) => name + ':' + scope);
  expect(templates).toEqual(ROLE_TEMPLATES);
  const keys = new Map(
    [...manifest.matchAll(/public const string (\w+) = "([^"]+)";/g)].map(([, name, key]) => [
      name,
      key,
    ]),
  );
  const pairs = [
    ...manifest.matchAll(/new PermissionDefinition\(PermissionScope\.(\w+), (\w+)\)/g),
  ].map(([, scope, name]) => scope + ':' + keys.get(name));
  const versions = Object.keys(REGISTRY_RELEASES);
  expect(release).toContain('Current => Version' + versions.at(-1) + ';');
  const sources = [
    ...release.matchAll(/new\((\d+),\s*[^;]*?\[?(\w+Permissions)\.Definitions?\]?\);/g),
  ];
  expect(sources.map(([, version]) => version)).toEqual(versions);
  for (const [, version, name] of sources) {
    const definition = read(permissions + name);
    const delta = [...definition.matchAll(/new\(PermissionScope\.(\w+), "([^"]+)"\)/g)].map(
      ([, scope, key]) => scope + ':' + key,
    );
    pairs.push(...delta);
    expect(REGISTRY_RELEASES[Number(version) as keyof typeof REGISTRY_RELEASES]).toEqual({
      count: pairs.length,
      delta,
    });
  }
  expect([...pairs].sort()).toEqual([...PERMISSION_PAIRS].sort());
});
it('binds the advisory action flags to the OpenAPI required boolean properties', () => {
  const schema = snapshot.components.schemas.OwnCapabilitiesDto;
  expect([...schema.required].sort()).toEqual([...CAPABILITY_FLAGS].sort());
  expect(Object.keys(schema.properties).sort()).toEqual([...CAPABILITY_FLAGS].sort());
  for (const property of Object.values(schema.properties)) expect(property.type).toBe('boolean');
});
