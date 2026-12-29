import { createHash, randomUUID } from 'node:crypto';
import { constants, readFileSync } from 'node:fs';
import { lstat, mkdir, open, readFile, unlink } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { parseEnv } from 'node:util';
import { readComposeEnvironmentFile } from './compose.mjs';
import { refuse } from './development-realm-errors.mjs';

const containerKeys = {
  KEYCLOAK_ADMIN: 'KC_BOOTSTRAP_ADMIN_USERNAME',
  KEYCLOAK_ADMIN_PASSWORD: 'KC_BOOTSTRAP_ADMIN_PASSWORD',
  KEYCLOAK_WEB_CLIENT_SECRET: 'KEYCLOAK_WEB_CLIENT_SECRET',
};
const privateKeys = Object.keys(containerKeys);
const importKeys = ['KEYCLOAK_DEMO_PASSWORD', 'KEYCLOAK_HUB_DEMO_PASSWORD', 'KEYCLOAK_API_CLIENT_SECRET'];
const machineKeys = ['KEYCLOAK_FEDERATION_ADMIN_SECRET', 'KEYCLOAK_ACCOUNT_REMOVAL_SECRET'];
const serviceKeys = [...privateKeys, ...importKeys, ...machineKeys];

// parseEnv trims fields, interprets comments and collapses duplicates. Require
// the exact line the paired launcher will consume, including any outer quotes.
function exactAssignment(source, key, value) {
  const lines = [...source.matchAll(new RegExp(`^[ \\t]*(?:export[ \\t]+)?${key}[ \\t]*[=:].*$`, 'gm'))];
  if (value === undefined) return lines.length === 0;
  return lines.length === 1 && [value, "'" + value + "'", '"' + value + '"']
    .some(raw => lines[0][0] === key + '=' + raw);
}

function checkApiCounterpart(source, values, key, expected, ambient) {
  if (!exactAssignment(source, key, values[key])
      || (values[key] !== undefined && values[key] !== expected)
      || (ambient[key] !== undefined && ambient[key] !== expected))
    refuse('preflight', 'configuration');
}

/** Read through one no-follow handle; private credentials never come from a shared file. */
export async function readRealmEnvironmentFile(path) {
  return readComposeEnvironmentFile(path);
}

export function isLocalDockerEndpoint(value) {
  if (typeof value !== 'string' || !value.startsWith('unix:///')) return false;
  try {
    const endpoint = new URL(value);
    return endpoint.protocol === 'unix:' && endpoint.host === '' && endpoint.pathname.length > 1
      && !endpoint.search && !endpoint.hash;
  } catch { return false; }
}

/** Check the effective engine before any stack start, migration or credential use. */
export function validateLocalDockerContext(environment, context) {
  const endpoint = context?.[0]?.Endpoints?.docker?.Host;
  if (!Array.isArray(context) || context.length !== 1 || !isLocalDockerEndpoint(endpoint)
      || (environment.DOCKER_HOST !== undefined && environment.DOCKER_HOST !== endpoint)
      || environment.DOCKER_TLS_VERIFY || environment.DOCKER_CERT_PATH)
    refuse('preflight', 'configuration');
}

/** Selected private file is data; inherited credentials never silently override it. */
export function realmEnvironment(source, ambient = process.env) {
  if (typeof source !== 'string' || Buffer.byteLength(source) > 256 * 1024 || source.includes('\0'))
    refuse('preflight', 'configuration');
  const values = parseEnv(source);
  // Older files may omit the import-only defaults. Compose owns their fallback.
  const selectedKeys = [...privateKeys, ...importKeys.filter(key => values[key] !== undefined)];
  for (const key of selectedKeys) {
    if (!exactAssignment(source, key, values[key]) || !values[key] || /[\r\n\0]/.test(values[key]))
      refuse('preflight', key === 'KEYCLOAK_WEB_CLIENT_SECRET' ? 'missing_web_secret' : 'configuration');
    if (ambient[key] !== undefined && ambient[key] !== values[key]) refuse('preflight', 'configuration');
  }
  const passwords = selectedKeys.filter(key => key !== 'KEYCLOAK_ADMIN').map(key => values[key]);
  if (new Set(passwords).size !== passwords.length || importKeys.some(key => values[key] !== undefined
      && (values[key].length < 12 || values[key].includes('${') || Buffer.byteLength(values[key]) > 256
        || [values.IdentityEvents__ClientSecret, values.KEYCLOAK_FEDERATION_ADMIN_SECRET,
          values.KEYCLOAK_ACCOUNT_REMOVAL_SECRET].includes(values[key]))))
    refuse('preflight', 'configuration');
  return Object.freeze(Object.fromEntries(selectedKeys.map((key) => [key, values[key]])));
}

/** API-only event credential; neither the browser/BFF client nor a demo service identity. */
export function eventReaderEnvironment(source, ambient = process.env) {
  const values = parseEnv(source);
  const key = 'IdentityEvents__ClientSecret';
  const value = values[key];
  if (!exactAssignment(source, key, value) || typeof value !== 'string' || !value.trim()
      || value.length < 16 || value.length > 4096
      || /[\r\n\0]/.test(value) || value === values.KEYCLOAK_WEB_CLIENT_SECRET || value === values.KEYCLOAK_ADMIN_PASSWORD
      || ambient[key] !== undefined && ambient[key] !== value) refuse('preflight', 'configuration');
  return value;
}

/**
 * ADR-0099's federation admin client secret: required, one assignment, and refused by the same
 * rule the API applies (empty, over 1,024 bytes, the mask literal or a `${` vault reference). It
 * is distinct from every other private credential; the API's `Federation__ClientSecret`, when the
 * same file carries it, must be the identical value.
 */
export function federationAdminEnvironment(source, ambient = process.env) {
  const values = parseEnv(source);
  const key = 'KEYCLOAK_FEDERATION_ADMIN_SECRET';
  const exact = [...source.matchAll(/^KEYCLOAK_FEDERATION_ADMIN_SECRET=/gm)];
  const aliases = [...source.matchAll(/^[ \t]*(?:export[ \t]+)?KEYCLOAK_FEDERATION_ADMIN_SECRET[ \t]*=/gm)];
  const value = values[key];
  if (exact.length === 0 && aliases.length === 0) refuse('preflight', 'missing_federation_secret');
  if (!exactAssignment(source, key, value) || typeof value !== 'string' || !value.trim()
      || value.length < 16 || Buffer.byteLength(value, 'utf8') > 1024 || value === '**********' || value.startsWith('${')
      || /[\r\n\0]/.test(value) || [values.KEYCLOAK_WEB_CLIENT_SECRET, values.KEYCLOAK_ADMIN_PASSWORD,
        values.IdentityEvents__ClientSecret, values.KEYCLOAK_ACCOUNT_REMOVAL_SECRET].includes(value)
      || ambient[key] !== undefined && ambient[key] !== value) refuse('preflight', 'configuration');
  checkApiCounterpart(source, values, 'Federation__ClientSecret', value, ambient);
  return value;
}

/**
 * ADR-0107 section 7's account-removal client secret (manage-users only): required, one assignment, and
 * refused by the same rule the API applies (empty, over 1,024 bytes, the mask literal or a `${` vault
 * reference). It is distinct from every other private credential, the federation admin secret
 * included; the API's `AccountRemoval__ClientSecret`, when the same file carries it, must be the
 * identical value.
 */
export function accountRemovalEnvironment(source, ambient = process.env) {
  const values = parseEnv(source);
  const key = 'KEYCLOAK_ACCOUNT_REMOVAL_SECRET';
  const exact = [...source.matchAll(/^KEYCLOAK_ACCOUNT_REMOVAL_SECRET=/gm)];
  const aliases = [...source.matchAll(/^[ \t]*(?:export[ \t]+)?KEYCLOAK_ACCOUNT_REMOVAL_SECRET[ \t]*=/gm)];
  const value = values[key];
  if (exact.length === 0 && aliases.length === 0) refuse('preflight', 'missing_account_removal_secret');
  if (!exactAssignment(source, key, value) || typeof value !== 'string' || !value.trim()
      || value.length < 16 || Buffer.byteLength(value, 'utf8') > 1024 || value === '**********' || value.startsWith('${')
      || /[\r\n\0]/.test(value) || [values.KEYCLOAK_WEB_CLIENT_SECRET, values.KEYCLOAK_ADMIN_PASSWORD,
        values.IdentityEvents__ClientSecret, values.KEYCLOAK_FEDERATION_ADMIN_SECRET].includes(value)
      || ambient[key] !== undefined && ambient[key] !== value) refuse('preflight', 'configuration');
  checkApiCounterpart(source, values, 'AccountRemoval__ClientSecret', value, ambient);
  return value;
}

/** Seed, demo and reconciliation qualify the same set of credentials on each private read. */
export function realmCredentials(source, ambient = process.env, webSource = '') {
  const values = { ...realmEnvironment(source, ambient) };
  const eventReaderSecret = eventReaderEnvironment(source, ambient);
  const federationSecret = federationAdminEnvironment(source, ambient);
  const accountRemovalSecret = accountRemovalEnvironment(source, ambient);
  if (webSource.includes('\0')) refuse('preflight', 'configuration');
  const projection = parseEnv(webSource);
  checkApiCounterpart(webSource, projection, 'Federation__ClientSecret', federationSecret, ambient);
  checkApiCounterpart(webSource, projection, 'AccountRemoval__ClientSecret', accountRemovalSecret, ambient);
  values.KEYCLOAK_FEDERATION_ADMIN_SECRET = federationSecret;
  values.KEYCLOAK_ACCOUNT_REMOVAL_SECRET = accountRemovalSecret;
  // Legacy sources can omit import-only defaults. Offline seed validation
  // uses their public template values. Check Compose's actual selection before up.
  if (importKeys.some(key => values[key] === undefined)) {
    let template;
    try { template = parseEnv(readFileSync(new URL('../.env.example', import.meta.url), 'utf8')); }
    catch { refuse('preflight', 'configuration'); }
    for (const key of importKeys) {
      values[key] ??= template[key];
      if (!values[key] || values[key].length < 12 || values[key].includes('${')
          || Buffer.byteLength(values[key]) > 256 || (ambient[key] !== undefined && ambient[key] !== values[key]))
        refuse('preflight', 'configuration');
    }
  }
  const passwords = [eventReaderSecret, ...serviceKeys.filter(key => key !== 'KEYCLOAK_ADMIN').map(key => values[key])];
  if (new Set(passwords).size !== passwords.length) refuse('preflight', 'configuration');
  return Object.freeze({ values: Object.freeze(values), eventReaderSecret, federationSecret, accountRemovalSecret });
}

/** Require the selected deployment's explicit immutable pair before migrations. */
export function seedAuthorityEnvironment(source, ambient = process.env) {
  const values = parseEnv(source);
  const keys = ['Identity__AuthorityId', 'Authentication__Tenant__Issuer'];
  for (const key of keys) {
    if ([...source.matchAll(new RegExp(`^${key}=`, 'gm'))].length !== 1
        || [...source.matchAll(new RegExp(`^[ \\t]*(?:export[ \\t]+)?${key}[ \\t]*=`, 'gm'))].length !== 1
        || !values[key] || (ambient[key] !== undefined && ambient[key] !== values[key]))
      refuse('preflight', 'configuration');
  }
  if (!/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/.test(values.Identity__AuthorityId)
      || values.Identity__AuthorityId === '00000000-0000-0000-0000-000000000000'
      || values.Authentication__Tenant__Issuer !== 'http://localhost:8080/realms/learnstack')
    refuse('preflight', 'configuration');
  return Object.freeze(Object.fromEntries(keys.map(key => [key, values[key]])));
}

/** One exclusive local owner, never reclaimed from age or a guessed process state. */
export async function acquireRealmLock(identity, directory = join(tmpdir(), `learnstack-realm-${process.getuid()}`)) {
  if (typeof identity !== 'string' || !identity || Buffer.byteLength(identity) > 4096)
    refuse('lock', 'configuration');
  await mkdir(directory, { mode: 0o700 }).catch((error) => {
    if (error.code !== 'EEXIST') refuse('lock', 'configuration');
  });
  const parent = await lstat(directory);
  if (!parent.isDirectory() || parent.isSymbolicLink() || parent.uid !== process.getuid()
      || (parent.mode & 0o777) !== 0o700) refuse('lock', 'configuration');
  const path = join(directory, createHash('sha256').update(identity).digest('hex') + '.lock');
  let handle;
  try { handle = await open(path, constants.O_CREAT | constants.O_EXCL | constants.O_WRONLY | constants.O_NOFOLLOW, 0o600); }
  catch (error) { refuse('lock', error.code === 'EEXIST' ? 'lock_busy' : 'configuration'); }
  let nonce;
  let owned;
  try {
    try {
      nonce = randomUUID();
      await handle.writeFile(nonce, 'utf8');
      owned = await handle.stat();
    } finally { await handle.close(); }
  } catch {
    await unlink(path).catch(() => refuse('cleanup', 'cleanup'));
    refuse('lock', 'configuration');
  }
  let released = false;
  return Object.freeze({
    release: async () => {
      if (released) refuse('cleanup', 'cleanup');
      const current = await lstat(path);
      if (!current.isFile() || current.isSymbolicLink() || current.dev !== owned.dev
          || current.ino !== owned.ino || current.nlink !== 1 || current.uid !== owned.uid
          || current.size !== Buffer.byteLength(nonce) || (current.mode & 0o777) !== 0o600
          || await readFile(path, 'utf8') !== nonce) refuse('cleanup', 'cleanup');
      await unlink(path);
      released = true;
    },
  });
}

/** Require the resolved model to preserve every selected Keycloak credential before startup. */
export function validateRealmModel(model, values) {
  const environment = model?.services?.keycloak?.environment;
  for (const name of serviceKeys) {
    const key = containerKeys[name] ?? name;
    if (!values[name] || environment?.[key] !== values[name] || (key !== name && environment[name] !== undefined))
      refuse('preflight', 'configuration');
  }
}

/** Only the selected running Compose service may receive the private admin credential. */
export function validateRealmTarget(selected, model, containers, inspected, context, values) {
  validateLocalDockerContext(selected.env ?? {}, context);
  const service = model?.services?.keycloak;
  // Exact tag-and-digest reference: a tag-only or foreign-digest container is refused.
  const image = 'quay.io/keycloak/keycloak:26.7.5@sha256:37dbaf6f0722c9ec246335f36e1ef8b2e6cb960f7c27e0d8c615121a3d475a85';
  if (model?.name !== selected.project || service?.image !== image
      || !Array.isArray(containers) || containers.length !== 1 || typeof containers[0] !== 'string'
      || !/^[a-f0-9]{64}$/.test(containers[0]) || inspected?.Id !== containers[0]
      || inspected?.Config?.Image !== image || inspected?.State?.Running !== true
      || inspected?.Config?.Labels?.['com.docker.compose.project'] !== selected.project
      || inspected?.Config?.Labels?.['com.docker.compose.service'] !== 'keycloak'
      || !Array.isArray(context) || context.length !== 1
      || !isLocalDockerEndpoint(context[0]?.Endpoints?.docker?.Host))
    refuse('preflight', 'configuration');
  const ports = inspected.NetworkSettings?.Ports?.['8080/tcp'];
  if (!Array.isArray(ports) || ports.length !== 1 || ports[0].HostIp !== '127.0.0.1'
      || ports[0].HostPort !== '8080') refuse('preflight', 'configuration');
  const environment = inspected.Config.Env;
  if (!Array.isArray(environment) || environment.some(entry => typeof entry !== 'string'))
    refuse('preflight', 'configuration');
  validateRealmModel(model, values);
  for (const name of serviceKeys) {
    const key = containerKeys[name] ?? name;
    const entries = environment.filter(entry => entry.startsWith(key + '='));
    if (entries.length !== 1 || entries[0] !== `${key}=${values[name]}`
        || (key !== name && environment.some(entry => entry.startsWith(name + '='))))
      refuse('preflight', 'configuration');
  }
  return Object.freeze({ baseUrl: 'http://localhost:8080/',
    expectedIssuer: 'http://localhost:8080/realms/learnstack',
    lockIdentity: containers[0] + '/realms/learnstack' });
}
