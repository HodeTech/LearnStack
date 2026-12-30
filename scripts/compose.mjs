import { spawn } from 'node:child_process';
import { closeSync, constants, existsSync, fstatSync, openSync, readSync } from 'node:fs';
import { resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { parseEnv } from 'node:util';
import { localTool } from './local-tool.mjs';
import { RealmError, realmFailureNotice, refuse } from './development-realm-errors.mjs';

export const repositoryRoot = fileURLToPath(new URL('../', import.meta.url));

const selectionMessages = Object.freeze({
  mode: 'Unsupported Compose mode',
  project: 'Invalid Compose project',
  missing: 'Compose environment file is missing; run make public-env',
  reserved: 'Reserved COMPOSE_* controls cannot appear in the selected environment',
});
class ComposeSelectionError extends Error {
  constructor(code) {
    super(selectionMessages[code]);
    this.code = code;
  }
}

/** Only locally classified selection failures may expose a specific notice. */
export function composeSelectionFailure(error) {
  return error instanceof ComposeSelectionError ? selectionMessages[error.code] : undefined;
}

/** Unknown argv stays strict; these operations cannot install a client secret. */
function lifecycleOnly(args) {
  if (!Array.isArray(args) || args.some(value => typeof value !== 'string')) return false;
  let index = 0;
  while (args[index] === '--profile') {
    if (!/^(?:\w[\w.-]*|\*)$/.test(args[index + 1] ?? '')) return false;
    index += 2;
  }
  const command = args[index++];
  if (command === 'config') return args.length === index + 1 && args[index] === '--services';
  const flagsByCommand = {
    down: ['-v', '--volumes', '--remove-orphans'],
    logs: ['-f', '--follow', '-t', '--timestamps', '--no-color', '--no-log-prefix'],
    ps: ['-a', '--all', '-q', '--quiet', '--services', '--no-trunc'],
    stop: [],
  };
  if (!Object.hasOwn(flagsByCommand, command)) return false;
  return lifecycleOptions(args, index, command, flagsByCommand[command]);
}

function lifecycleOptions(args, index, command, flags) {
  const values = {
    down: { '-t': /^\d+$/, '--timeout': /^\d+$/ },
    logs: { '--tail': /^(?:all|\d+)$/, '--since': /^[^-\r\n\0][^\r\n\0]*$/, '--until': /^[^-\r\n\0][^\r\n\0]*$/ },
    ps: { '--format': /^(?:json|table)$/, '--status': /^(?:paused|restarting|removing|running|dead|created|exited)$/ },
    stop: { '-t': /^\d+$/, '--timeout': /^\d+$/ },
  }[command];
  for (; index < args.length; index++) {
    const argument = args[index];
    if (flags.includes(argument)) continue;
    if (/^[a-zA-Z0-9][a-zA-Z0-9_.-]*$/.test(argument)) continue;
    const separator = argument.indexOf('=');
    const option = separator === -1 ? argument : argument.slice(0, separator);
    if (!Object.hasOwn(values, option)) return false;
    const value = separator === -1 ? args[++index] : argument.slice(separator + 1);
    if (typeof value !== 'string' || !values[option].test(value)) return false;
  }
  return true;
}

/** Qualify the selected private source before its first content read. */
export function readComposeEnvironmentFile(path) {
  return readPrivateEnvironmentFile(path, false);
}

/** Only the default local API combines the root file with the optional web projection. */
export function readLocalWebProjection(file, root = repositoryRoot) {
  if (resolve(root, file) !== resolve(root, '.env')) return '';
  return readPrivateEnvironmentFile(resolve(root, 'frontend/apps/web/.env.local'), true);
}

function readPrivateEnvironmentFile(path, optional) {
  const maximumBytes = 256 * 1024;
  let descriptor;
  try {
    descriptor = openSync(path, constants.O_RDONLY | constants.O_NOFOLLOW | constants.O_NONBLOCK);
    const state = fstatSync(descriptor);
    if (!state.isFile() || state.uid !== process.getuid() || state.nlink !== 1
      || (state.mode & 0o077) !== 0)
      refuse('preflight', 'private_file');
    if (state.size > maximumBytes) refuse('preflight', 'configuration');
    return readBoundedSource(descriptor, maximumBytes);
  } catch (error) {
    // Only absence is optional. O_NOFOLLOW also rejects dangling symlinks.
    if (optional && descriptor === undefined && error?.code === 'ENOENT') return '';
    if (error instanceof RealmError) throw error;
    refuse('preflight', error?.code === 'ELOOP' ? 'private_file' : 'configuration');
  }
  finally {
    if (descriptor !== undefined) {
      try { closeSync(descriptor); }
      catch { refuse('cleanup', 'cleanup'); }
    }
  }
}

// Read at most one byte beyond the cap even if a file grows after fstat.
function readBoundedSource(descriptor, maximumBytes) {
  const bytes = Buffer.alloc(maximumBytes + 1);
  let size = 0;
  while (size < bytes.length) {
    const count = readSync(descriptor, bytes, size, bytes.length - size, null);
    if (count === 0) break;
    size += count;
  }
  if (size > maximumBytes) refuse('preflight', 'configuration');
  return new TextDecoder('utf-8', { fatal: true, ignoreBOM: true }).decode(bytes.subarray(0, size));
}

// parseEnv trims fields, interprets comments and collapses duplicates. Require
// the exact line the paired launcher will consume, including any outer quotes.
export function exactAssignment(source, key, value, composing = false) {
  const lines = [...source.matchAll(new RegExp(String.raw`^[ \t]*(?:export[ \t]+)?${key}[ \t]*[=:].*$`, 'gm'))];
  if (value === undefined) return lines.length === 0;
  if (lines.length !== 1) return false;
  const line = lines[0][0];
  if (line === key + "='" + value + "'") return true;
  // Compose interpolates unquoted and double-quoted values. The compared
  // credential must be the one the provider sees, even on direct make dev.
  if (composing && key.startsWith('KEYCLOAK_') && /\$[A-Za-z_{$]/.test(value)) return false;
  return line === key + '=' + value || line === key + '="' + value + '"';
}

/** Only a selected private file can opt an existing project out of realm import. */
function retainedRealmProject(source, values) {
  const project = values.LEARNSTACK_RETAIN_IMPORTED_REALMS;
  const shared = Boolean(values.KEYCLOAK_DEMO_PASSWORD)
    && values.KEYCLOAK_DEMO_PASSWORD === values.KEYCLOAK_HUB_DEMO_PASSWORD;
  if (project === undefined && !shared) return undefined;
  const assignments = source.match(/^[ \t]*(?:export[ \t]+)?LEARNSTACK_RETAIN_IMPORTED_REALMS[ \t]*[=:].*$/gm);
  if (!shared || !project || !/^[a-z0-9][a-z0-9_-]{0,62}$/.test(project)
      || assignments?.length !== 1 || assignments[0] !== 'LEARNSTACK_RETAIN_IMPORTED_REALMS=' + project)
    refuse('preflight', 'configuration');
  return project;
}

export const realmImportKeys = Object.freeze([
  'KEYCLOAK_DEMO_PASSWORD', 'KEYCLOAK_HUB_DEMO_PASSWORD', 'KEYCLOAK_API_CLIENT_SECRET',
]);
const realmSecrets = [
  ...realmImportKeys, 'KEYCLOAK_ADMIN_PASSWORD', 'KEYCLOAK_WEB_CLIENT_SECRET',
  'KEYCLOAK_FEDERATION_ADMIN_SECRET', 'KEYCLOAK_ACCOUNT_REMOVAL_SECRET', 'IdentityEvents__ClientSecret',
];

/** Seed and direct Compose startup must agree before the first import.
 * Compose still reports missing required settings. Lifecycle commands
 * use placeholders and never enter this path. */
export function realmImportProject(source, values = parseEnv(source)) {
  const retained = retainedRealmProject(source, values);
  const composing = realmImportKeys.some(key => values[key] !== undefined);
  const seen = new Set();
  for (const key of realmSecrets) {
    const value = values[key];
    if (!exactAssignment(source, key, value, composing)) refuse('preflight', 'configuration');
    if (!value) continue;
    if (realmImportKeys.includes(key) && (value.length < 12 || value.includes('${') || Buffer.byteLength(value) > 256))
      refuse('preflight', 'configuration');
    if (retained && key === 'KEYCLOAK_HUB_DEMO_PASSWORD') continue;
    if (seen.has(value)) refuse('preflight', 'configuration');
    seen.add(value);
  }
  return retained;
}

function selectedFiles(mode, project, root, source, lifecycle) {
  const files = [resolve(root, 'infra/compose/dev.yml')];
  const retained = lifecycle ? undefined : realmImportProject(source);
  if (retained !== undefined) {
    if (mode !== 'dev' || project !== retained) refuse('preflight', 'configuration');
    files.push(resolve(root, 'infra/compose/retained-realms.yml'));
  }
  if (mode === 'e2e') files.push(resolve(root, 'infra/compose/e2e.yml'));
  return files;
}

/** Docker prerequisites only; the selected file owns service configuration. */
export function composeProcessEnvironment(environment = process.env) {
  const prerequisites = ['PATH', 'HOME', 'TMPDIR', 'APPDATA', 'USERPROFILE',
    'XDG_CONFIG_HOME', 'XDG_RUNTIME_DIR', 'DOCKER_CONFIG', 'DOCKER_CONTEXT',
    'DOCKER_HOST', 'DOCKER_TLS_VERIFY', 'DOCKER_CERT_PATH',
    'DOCKER_DEFAULT_PLATFORM', 'DOCKER_API_VERSION'];
  return Object.fromEntries(prerequisites.filter(key => environment[key] !== undefined)
    .map(key => [key, environment[key]]));
}

/** One explicit selection, shared by start, readiness, seeding and teardown. */
export function composeSelection(mode, environment = process.env, root = repositoryRoot, commandArgs = []) {
  if (!['dev', 'e2e'].includes(mode)) throw new ComposeSelectionError('mode');
  const project = environment.LEARNSTACK_COMPOSE_PROJECT ?? `learnstack-${mode}`;
  if (!/^[a-z0-9][a-z0-9_-]{0,62}$/.test(project)) throw new ComposeSelectionError('project');
  const file = resolve(root, environment.LEARNSTACK_COMPOSE_ENV_FILE ?? '.env');
  if (!existsSync(file))
    throw new ComposeSelectionError('missing');
  const source = readComposeEnvironmentFile(file);
  // Docker also reads its own controls from --env-file, after this process's
  // environment has been sanitized. Reject every supported assignment spelling.
  if (source.split(/[\r\n\u2028\u2029]/).some(line => /^\s*(?:export\s+)?COMPOSE_\w*\s*(?:[=:]|$)/i.test(line)))
    throw new ComposeSelectionError('reserved');
  // Compose reads selected configuration from the private file. It needs Docker
  // process prerequisites, not the caller's Keycloak, application or BFF secrets.
  const env = composeProcessEnvironment(environment);
  // Compose's process environment otherwise silently overrides --env-file.
  for (const match of source.matchAll(/^([A-Za-z_]\w*)=/gm)) delete env[match[1]];
  // This process-only value never reaches a container-creating command or the
  // private source. Full config output also remains strict.
  const lifecycle = lifecycleOnly(commandArgs);
  if (lifecycle) {
    env.KEYCLOAK_DEMO_PASSWORD = 'learnstack-lifecycle-placeholder';
    env.KEYCLOAK_HUB_DEMO_PASSWORD = 'learnstack-lifecycle-placeholder';
    env.KEYCLOAK_API_CLIENT_SECRET = 'learnstack-lifecycle-placeholder';
    env.KEYCLOAK_WEB_CLIENT_SECRET = 'learnstack-lifecycle-placeholder';
    env.KEYCLOAK_FEDERATION_ADMIN_SECRET = 'learnstack-lifecycle-placeholder';
    env.KEYCLOAK_ACCOUNT_REMOVAL_SECRET = 'learnstack-lifecycle-placeholder';
  }
  const files = selectedFiles(mode, project, root, source, lifecycle);
  return Object.freeze({
    mode,
    project,
    file,
    cwd: root,
    env: Object.freeze(env),
    args: Object.freeze([
      'compose',
      '--project-name',
      project,
      '--env-file',
      file,
      ...files.flatMap((value) => ['-f', value]),
    ]),
  });
}

if (import.meta.main) {
  try {
    const commandArgs = process.argv.slice(3);
    let selected = composeSelection(
      process.argv[2] === 'selected'
        ? (process.env.LEARNSTACK_COMPOSE_MODE ?? 'dev')
        : process.argv[2],
      process.env,
      repositoryRoot,
      commandArgs,
    );
    if (commandArgs.includes('up')) {
      const { developmentBackchannelConfiguration, initializeKeycloakTrust, keycloakTrustDigestVariable } = await import('./development-backchannel.mjs');
      const configuration = await developmentBackchannelConfiguration({ source: readComposeEnvironmentFile(selected.file) });
      const digest = await initializeKeycloakTrust({ configuration });
      selected = { ...selected, env: { ...selected.env, [keycloakTrustDigestVariable]: digest } };
    }
    const child = spawn(localTool('docker', selected.env), [...selected.args, ...commandArgs], {
      cwd: selected.cwd,
      env: selected.env,
      stdio: 'inherit',
    });
    child.on('error', () => {
      console.error('Compose command failed');
      process.exitCode = 1;
    });
    child.on('exit', (code) => {
      process.exitCode = code ?? 1;
    });
    for (const signal of ['SIGINT', 'SIGTERM']) process.on(signal, () => child.kill(signal));
  } catch (error) {
    console.error(error instanceof RealmError ? realmFailureNotice(error)
      : composeSelectionFailure(error) ?? 'Invalid Compose selection or missing private environment');
    process.exitCode = 1;
  }
}
