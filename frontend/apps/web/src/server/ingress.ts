import { createHmac, timingSafeEqual } from 'node:crypto';
import { closeSync, constants, fstatSync, openSync, readFileSync, readSync } from 'node:fs';
import type { IncomingMessage, ServerResponse } from 'node:http';
import { isIP } from 'node:net';
import { resolve } from 'node:path';

import { AUTH_INPUT_LIMIT, BFF_POST_PATHS, bffPostTarget } from './auth/http-paths.js';
import { validTarget } from './auth/page-query.js';

export { MAX_TARGET_BYTES, validTarget } from './auth/page-query.js';

export const INGRESS_HEADER = 'x-learnstack-ingress-provenance';
export const PUBLIC_HTTPS_PORT = 3000;
const MAX_ENVELOPE_BYTES = 12288;
const MAC_DOMAIN = 'learnstack.public-ingress.v1\0';
export const PUBLIC_ENV_KEYS = [
  'LEARNSTACK_PUBLIC_API_ORIGIN',
  'LEARNSTACK_PUBLIC_HOP_SECRET',
  'LEARNSTACK_PUBLIC_TLS_CERT',
  'LEARNSTACK_PUBLIC_TLS_KEY',
] as const;

export interface IngressContext {
  readonly host: string;
  readonly peer: string;
  readonly method: string;
  readonly target: string;
}

export interface PublicServerConfiguration {
  readonly apiOrigin: string;
  readonly secret: string;
  readonly certificate: string;
  readonly privateKey: string;
}

function containsControl(value: string): boolean {
  return [...value].some(
    (character) => character.charCodeAt(0) < 32 || character.charCodeAt(0) === 127,
  );
}

/** Strict literals only; all IPv4-mapped forms share the direct IPv4 identity. */
export function canonicalAddress(value: string): string | null {
  if (value.length > 45 || value.includes('%')) return null;
  const family = isIP(value);
  if (family === 4) return value;
  if (family !== 6) return null;
  const canonical = new URL('http://[' + value + ']/').hostname.slice(1, -1);
  const mapped = /^::ffff:([0-9a-f]+):([0-9a-f]+)$/.exec(canonical);
  if (!mapped) return canonical;
  const high = Number.parseInt(mapped[1] ?? '', 16);
  const low = Number.parseInt(mapped[2] ?? '', 16);
  return [high >>> 8, high & 255, low >>> 8, low & 255].join('.');
}

/** Syntax only. The API, never this ingress, decides whether a host is live. */
export function normalizeHost(value: string): string | null {
  if (
    value.length === 0 ||
    value.length > 260 ||
    containsControl(value) ||
    /[\s\\/@?#,]/.test(value)
  ) {
    return null;
  }
  const match = /^(\[[0-9a-fA-F:]+\]|[^:]+)(?::([0-9]+))?$/.exec(value);
  if (!match) return null;
  const port = match[2];
  if (port && (!/^[1-9][0-9]{0,4}$/.test(port) || Number(port) > 65535)) return null;
  let name = (match[1] ?? '').toLowerCase();
  if (name.startsWith('[')) {
    const address = canonicalAddress(name.slice(1, -1));
    if (!address || isIP(address) !== 6) return null;
    name = '[' + address + ']';
  } else {
    name = name.replace(/\.$/, '');
    if (
      name.length > 253 ||
      !name.split('.').every((label) => /^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?$/.test(label))
    )
      return null;
  }
  return name + (port ? ':' + port : '');
}

export function validSecret(value: string | undefined): value is string {
  return value !== undefined && /^[\x21-\x7e]{32,256}$/.test(value);
}

function signature(payload: string, secret: string): Buffer {
  return createHmac('sha256', secret).update(MAC_DOMAIN).update(payload).digest();
}

export function mintProvenance(context: IngressContext, secret: string): string {
  if (
    !validSecret(secret) ||
    normalizeHost(context.host) !== context.host ||
    canonicalAddress(context.peer) !== context.peer ||
    !/^[A-Z]{1,20}$/.test(context.method) ||
    !validTarget(context.target)
  )
    throw new Error('Invalid ingress context');
  const payload = Buffer.from(
    JSON.stringify([context.host, context.peer, context.method, context.target]),
  ).toString('base64url');
  return 'v1.' + payload + '.' + signature(payload, secret).toString('base64url');
}

export function verifyProvenance(
  envelope: string | null,
  secret: string | undefined,
  expected?: { readonly method: string; readonly target: string },
): IngressContext | null {
  if (!envelope || !validSecret(secret) || Buffer.byteLength(envelope) > MAX_ENVELOPE_BYTES) {
    return null;
  }
  const parts = /^v1\.([A-Za-z0-9_-]+)\.([A-Za-z0-9_-]{43})$/.exec(envelope);
  if (!parts) return null;
  const payload = parts[1] ?? '';
  const mac = Buffer.from(parts[2] ?? '', 'base64url');
  const bytes = Buffer.from(payload, 'base64url');
  if (
    bytes.toString('base64url') !== payload ||
    mac.toString('base64url') !== parts[2] ||
    !timingSafeEqual(signature(payload, secret), mac)
  )
    return null;
  try {
    const values: unknown = JSON.parse(bytes.toString('utf8'));
    if (
      !Array.isArray(values) ||
      values.length !== 4 ||
      !values.every((value): value is string => typeof value === 'string')
    )
      return null;
    const [host, peer, method, target] = values as [string, string, string, string];
    if (
      normalizeHost(host) !== host ||
      canonicalAddress(peer) !== peer ||
      !/^[A-Z]{1,20}$/.test(method) ||
      !validTarget(target) ||
      (expected && (expected.method !== method || expected.target !== target))
    )
      return null;
    return Object.freeze({ host, peer, method, target });
  } catch {
    return null;
  }
}

/**
 * Next 15.5.28 normalizes `.rsc` on the full URL before parsing, then deletes
 * `_rsc`, serializing URLSearchParams even when absent. Retain the signed raw
 * target for route identity and inert query data; this grants no suffix aliases.
 */
export function verifyNextProvenance(
  envelope: string | null,
  secret: string | undefined,
  observed: { readonly method: string; readonly target: string },
): IngressContext | null {
  const context = verifyProvenance(envelope, secret);
  if (!context || context.method !== observed.method) return null;
  const projected = new URL(
    ('https://ingress.invalid' + context.target).replace(/\.rsc($|\?)/, '$1'),
  );
  projected.searchParams.delete('_rsc');
  return projected.pathname + projected.search === observed.target ? context : null;
}

function privateInboundHeader(name: string): boolean {
  return /^(?:forwarded|x-forwarded(?:-.*)?|x-real-ip|x-client-ip|x-cluster-client-ip|true-client-ip|cf-connecting-ip|x-vercel(?:-.*)?|x-original-url|x-scheme|x-host|x-learnstack-.*|x-tenant-id|x-organization-id|x-locale|x-middleware-.*|x-invoke-.*|x-nextjs-.*|x-matched-path|x-now-route-matches|x-next-resume-state-length|next-url|next-resume|x-prerender-revalidate(?:-if-generated)?)$/i.test(
    name,
  );
}

export const MAX_REQUEST_HEADERS = 128;

/** Called before Next, including upgrades. Never signs a forwarded peer. */
export function admitIncomingRequest(
  request: IncomingMessage,
  secret: string,
  bffEnabled = false,
): boolean {
  if (request.rawHeaders.length > MAX_REQUEST_HEADERS * 2) return false;
  const hosts: string[] = [];
  for (let i = 0; i < request.rawHeaders.length; i += 2) {
    if (request.rawHeaders[i]?.toLowerCase() === 'host')
      hosts.push(request.rawHeaders[i + 1] ?? '');
  }
  const host = hosts.length === 1 ? normalizeHost(hosts[0] ?? '') : null;
  const peer = canonicalAddress(request.socket.remoteAddress ?? '');
  const method = request.method ?? '';
  const target = request.url ?? '';
  if (
    !host ||
    !peer ||
    (method !== 'GET' && method !== 'HEAD' && !(bffEnabled && bffPostTarget(method, target))) ||
    !validTarget(target)
  )
    return false;
  const path = target.split('?', 1)[0];
  const bffAuthority =
    path === '/api/auth' ||
    path?.startsWith('/api/auth/') ||
    (path !== undefined && BFF_POST_PATHS.includes(path)) ||
    path === '/account/activity' ||
    path === '/account/consents' ||
    path === '/account/data' ||
    path === '/invitations' ||
    path === '/invitations/confirm' ||
    path === '/studio' ||
    path?.startsWith('/studio/') ||
    path === '/portal' ||
    path?.startsWith('/portal/');
  // Public Host syntax normalization remains unchanged. Credential flows must
  // use the actual native HTTPS authority, not a caller-selected callback port
  // or a trailing-dot origin that cannot pass the exact POST Origin check.
  if (
    bffEnabled &&
    bffAuthority &&
    (hosts[0]?.toLowerCase() !== host || !host.endsWith(':' + PUBLIC_HTTPS_PORT))
  )
    return false;
  if (bffPostTarget(method, target)) {
    // Next may clone/buffer a middleware body before its route parser runs. Only
    // known-length bounded forms reach it; chunked/ambiguous bodies stay outside.
    const length = request.headers['content-length'];
    if (
      request.headers['transfer-encoding'] !== undefined ||
      typeof length !== 'string' ||
      !/^[0-9]+$/.test(length) ||
      Number(length) > AUTH_INPUT_LIMIT
    )
      return false;
  }
  for (const name of Object.keys(request.headers)) {
    if (privateInboundHeader(name)) delete request.headers[name];
  }
  const safeRaw: string[] = [];
  for (let i = 0; i < request.rawHeaders.length; i += 2) {
    const name = request.rawHeaders[i] ?? '';
    if (!privateInboundHeader(name)) {
      safeRaw.push(name, name.toLowerCase() === 'host' ? host : (request.rawHeaders[i + 1] ?? ''));
    }
  }
  const envelope = mintProvenance({ host, peer, method, target }, secret);
  request.headers.host = host;
  request.headers[INGRESS_HEADER] = envelope;
  request.rawHeaders = [...safeRaw, INGRESS_HEADER, envelope];
  return true;
}

export function refuseIngress(response: ServerResponse): void {
  response.writeHead(404, { 'cache-control': 'no-store', 'content-type': 'text/plain' });
  response.end(response.req.method === 'HEAD' ? undefined : 'Not found');
}

/** No eval, interpolation or shell parsing; malformed/duplicate keys fail closed. */
export function parseLocalEnvironment(source: string): Record<string, string> {
  const values: Record<string, string> = Object.create(null) as Record<string, string>;
  for (const line of source.split(/\r?\n/)) {
    if (/^\s*(?:#.*)?$/.test(line)) continue;
    const match = /^([A-Za-z_][A-Za-z0-9_-]*)=(.*)$/.exec(line);
    if (!match || Object.hasOwn(values, match[1] ?? ''))
      throw new Error('Invalid local environment');
    const key = match[1] ?? '';
    if (key.includes('-') && !/^Idempotency__CustomFields__Keys__[A-Za-z0-9_-]+$/.test(key))
      throw new Error('Invalid local environment');
    let value = match[2] ?? '';
    if (value.startsWith("'") || value.startsWith('"')) {
      if (value.length < 2 || value.at(-1) !== value[0])
        throw new Error('Invalid local environment');
      value = value.slice(1, -1);
    }
    values[key] = value;
  }
  return values;
}

function readOptionalEnvironment(path: string): Record<string, string> {
  try {
    return parseLocalEnvironment(readFileSync(path, 'utf8'));
  } catch (error) {
    if (error instanceof Error && 'code' in error && error.code === 'ENOENT') return {};
    throw new Error('Cannot read local environment');
  }
}

/** API secrets use one bounded owner-private descriptor; no path is reopened after validation. */
function readOptionalApiEnvironment(path: string): Record<string, string> {
  let descriptor: number | undefined;
  let bytes: Buffer | undefined;
  try {
    descriptor = openSync(path, constants.O_RDONLY | constants.O_NOFOLLOW | constants.O_NONBLOCK);
    const stat = fstatSync(descriptor);
    const maximum = 256 * 1024;
    if (
      !stat.isFile() ||
      stat.uid !== process.getuid?.() ||
      stat.nlink !== 1 ||
      (stat.mode & 0o077) !== 0 ||
      stat.size > maximum
    )
      throw new Error('Cannot read local environment');
    bytes = Buffer.alloc(maximum + 1);
    let size = 0;
    while (size < bytes.length) {
      const count = readSync(descriptor, bytes, size, bytes.length - size, null);
      if (count === 0) break;
      size += count;
    }
    if (size > maximum) throw new Error('Cannot read local environment');
    return parseLocalEnvironment(
      new TextDecoder('utf-8', { fatal: true }).decode(bytes.subarray(0, size)),
    );
  } catch (error) {
    if (
      descriptor === undefined &&
      error instanceof Error &&
      'code' in error &&
      error.code === 'ENOENT'
    )
      return {};
    throw new Error('Cannot read local environment');
  } finally {
    bytes?.fill(0);
    if (descriptor !== undefined) closeSync(descriptor);
  }
}

export function loadLocalEnvironment(
  root: string,
  environment: Readonly<Record<string, string | undefined>>,
  options: { apiAuthentication?: boolean } = {},
): Record<string, string> {
  const read = options.apiAuthentication ? readOptionalApiEnvironment : readOptionalEnvironment;
  const source = read(resolve(root, '.env'));
  const projection = read(resolve(root, 'frontend/apps/web/.env.local'));
  const result = { ...source };
  for (const key of PUBLIC_ENV_KEYS) {
    const values = [source[key], projection[key], environment[key]].filter(
      (value): value is string => value !== undefined,
    );
    if (new Set(values).size > 1) throw new Error('Conflicting public server configuration');
    if (values[0] !== undefined) result[key] = values[0];
  }
  for (const key of [
    'ConnectionStrings__Default',
    'ConnectionStrings__PlatformAdmin',
    'ConnectionStrings__OutboxDispatcher',
  ]) {
    if (environment[key] !== undefined) result[key] = environment[key];
  }
  if (options.apiAuthentication) {
    // A complete explicit process pair overrides the selected root file as one
    // value. A partial pair cannot borrow its missing partner from that file.
    const auxiliaryKeys = [
      'ConnectionStrings__IdentityAuthorization',
      'ConnectionStrings__AuthorizationEvidence',
    ];
    const explicit = auxiliaryKeys.filter((key) => environment[key] !== undefined);
    if (explicit.length !== 0 && explicit.length !== auxiliaryKeys.length)
      throw new Error('Incomplete API authorization source configuration');
    for (const key of explicit) result[key] = environment[key]!;
  }
  // Web startup does not consume API authentication configuration. Only the API
  // launcher resolves the exact issuer/authority pair and its conflict checks.
  const identityKeys = ['Authentication__Tenant__Issuer', 'Identity__AuthorityId'];
  for (const key of identityKeys) delete result[key];
  if (options.apiAuthentication) {
    for (const input of [source, projection, environment]) {
      const present = identityKeys.filter((key) => input[key] !== undefined);
      if (
        present.length !== 0 &&
        (present.length !== identityKeys.length || present.some((key) => !input[key]))
      )
        throw new Error('Incomplete API authentication configuration');
    }
    for (const key of identityKeys) {
      const values = [source[key], projection[key], environment[key]].filter(
        (value): value is string => value !== undefined,
      );
      if (new Set(values).size > 1) throw new Error('Conflicting API authentication configuration');
      if (values[0] !== undefined) result[key] = values[0];
    }
  }
  const nativeKeys = [
    'Identity__NativeSession__CurrentSecret',
    'Identity__NativeSession__PreviousSecret',
    'Identity__NativeSession__PreviousRetiresAt',
    'Identity__NativeSession__HttpsPort',
    'Identity__SelfBootstrap__Enabled',
  ];
  for (const key of nativeKeys) delete result[key];
  if (options.apiAuthentication) {
    for (const key of nativeKeys) {
      const values = [source[key], projection[key], environment[key]].filter(
        (value): value is string => value !== undefined,
      );
      if (new Set(values).size > 1) throw new Error('Conflicting API native configuration');
      const value = values[0];
      if (value === undefined) continue;
      if (
        typeof value !== 'string' ||
        !value.trim() ||
        containsControl(value) ||
        Buffer.byteLength(value) > 256
      )
        throw new Error('Invalid API native configuration');
      result[key] = value;
    }
  }
  const invitationKeys = [
    'InvitationEmail__KeyRing',
    'InvitationEmail__Smtp__Host',
    'InvitationEmail__Smtp__Port',
    'InvitationEmail__Smtp__Sender',
    'InvitationEmail__Smtp__Tls',
    'InvitationEmail__Smtp__Username',
    'InvitationEmail__Smtp__Password',
  ];
  for (const key of invitationKeys) delete result[key];
  if (options.apiAuthentication) {
    for (const key of invitationKeys) {
      const values = [source[key], projection[key], environment[key]].filter(
        (value): value is string => value !== undefined,
      );
      if (new Set(values).size > 1)
        throw new Error('Conflicting API invitation email configuration');
      const value = values[0];
      if (value === undefined) continue;
      const optional =
        key === 'InvitationEmail__Smtp__Username' || key === 'InvitationEmail__Smtp__Password';
      if (
        typeof value !== 'string' ||
        (!optional && !value.trim()) ||
        containsControl(value) ||
        Buffer.byteLength(value) > 8192
      )
        throw new Error('Invalid API invitation email configuration');
      result[key] = value;
    }
  }
  // Only the selected API runtime receives these export settings.
  const dataExportKeys = [
    'DataExport__KeyRing',
    'DataExport__MaxBytes',
    'DataExport__AuditWitnessKey',
  ];
  for (const key of dataExportKeys) delete result[key];
  if (options.apiAuthentication) {
    for (const key of dataExportKeys) {
      const values = [source[key], projection[key], environment[key]].filter(
        (value): value is string => value !== undefined,
      );
      if (new Set(values).size > 1) throw new Error('Conflicting API data export configuration');
      const value = values[0];
      if (value === undefined) continue;
      if (
        typeof value !== 'string' ||
        !value.trim() ||
        containsControl(value) ||
        Buffer.byteLength(value) > 8192
      )
        throw new Error('Invalid API data export configuration');
      result[key] = value;
    }
  }
  const removalKey = 'AccountRemoval__ClientSecret';
  delete result[removalKey];
  delete result.KEYCLOAK_ACCOUNT_REMOVAL_SECRET;
  if (options.apiAuthentication) {
    const values = [source[removalKey], projection[removalKey], environment[removalKey]].filter(
      (value): value is string => value !== undefined && value !== '',
    );
    const secret = values[0];
    if (
      new Set(values).size > 1 ||
      (secret !== undefined &&
        source.KEYCLOAK_ACCOUNT_REMOVAL_SECRET !== undefined &&
        secret !== source.KEYCLOAK_ACCOUNT_REMOVAL_SECRET)
    )
      throw new Error('Conflicting API account removal configuration');
    if (secret !== undefined) {
      if (!secret.trim() || containsControl(secret) || Buffer.byteLength(secret) > 256)
        throw new Error('Invalid API account removal configuration');
      result[removalKey] = secret;
    }
  }
  // Only the API launcher selects this closed secret namespace. Invalid or
  // conflicting selected values remain invalid for the operation-local API
  // check instead of preventing unrelated routes from starting.
  const current = 'Idempotency__CustomFields__CurrentKeyId';
  const prefix = 'Idempotency__CustomFields__Keys__';
  for (const key of Object.keys(result))
    if (key === current || key.startsWith(prefix)) delete result[key];
  if (options.apiAuthentication) {
    const inputs = [source, projection, environment];
    const names = new Set(
      inputs.flatMap((input) => Object.keys(input).filter((key) => key.startsWith(prefix))),
    );
    const safe = (value: string | undefined) =>
      value !== undefined && !containsControl(value) && Buffer.byteLength(value) <= 256
        ? value
        : '';
    const select = (key: string) => {
      const found = inputs
        .map((input) => input[key])
        .filter((value): value is string => value !== undefined);
      return new Set(found).size === 1 ? safe(found[0]) : '';
    };
    if (inputs.some((input) => input[current] !== undefined)) result[current] = select(current);
    let invalid = names.size > 4;
    for (const name of [...names].slice(0, 5)) {
      const id = name.slice(prefix.length);
      if (!/^[a-z0-9-]{1,32}$/.test(id)) {
        invalid = true;
        continue;
      }
      result[name] = select(name);
    }
    if (invalid) result[`${prefix}invalid_id`] = '';
  }
  return result;
}

export function publicServerConfiguration(
  values: Record<string, string | undefined>,
  root: string,
): PublicServerConfiguration {
  const secret = values.LEARNSTACK_PUBLIC_HOP_SECRET;
  const origin = values.LEARNSTACK_PUBLIC_API_ORIGIN;
  const certificate = values.LEARNSTACK_PUBLIC_TLS_CERT;
  const privateKey = values.LEARNSTACK_PUBLIC_TLS_KEY;
  if (!validSecret(secret) || !origin || !certificate || !privateKey) {
    throw new Error('Incomplete public server configuration');
  }
  try {
    const url = new URL(origin);
    if (
      url.protocol !== 'http:' ||
      url.hostname !== '127.0.0.1' ||
      url.username ||
      url.password ||
      url.pathname !== '/' ||
      url.search ||
      url.hash ||
      origin !== url.origin
    )
      throw new Error();
  } catch {
    throw new Error('Invalid private API origin');
  }
  return Object.freeze({
    apiOrigin: origin,
    secret,
    certificate: resolve(root, certificate),
    privateKey: resolve(root, privateKey),
  });
}
