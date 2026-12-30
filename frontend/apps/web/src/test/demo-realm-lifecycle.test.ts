// @vitest-environment node
import { execFileSync, spawnSync } from 'node:child_process';
import { randomBytes } from 'node:crypto';
import {
  chmodSync,
  existsSync,
  mkdirSync,
  mkdtempSync,
  readFileSync,
  realpathSync,
  rmSync,
  writeFileSync,
} from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { parseEnv } from 'node:util';

import { afterEach, describe, expect, it } from 'vitest';

import {
  auditWitnessEnvironment,
  developmentSeederRuntimeEnvironment,
  validAuditWitnessKey,
} from '../../../../../scripts/demo-database.mjs';
import { demoFailureMessage } from '../../../../../scripts/demo.mjs';
import { developmentEnvironment } from '../../../../../scripts/development-env.mjs';
import { parseLocalEnvironment } from '../server/ingress';

function writePrivateFileSync(path: string, source: Parameters<typeof writeFileSync>[1]) {
  writeFileSync(path, source, { mode: 0o600 });
}

// Compare without disclosing private file contents in assertion failures.
function expectSamePrivateValue(actual: string, expected: string) {
  expect(Buffer.compare(Buffer.from(actual), Buffer.from(expected))).toBe(0);
}

// Model Compose's resolved environment from the selected private file.
const composeRealmFixture = `
import { parseEnv as parseFixture } from 'node:util';
import { readFileSync as readFixture } from 'node:fs';
function composeRealm(args) {
  const source = parseFixture(readFixture(args[args.indexOf('--env-file') + 1], 'utf8'));
  return {
    KC_BOOTSTRAP_ADMIN_USERNAME: source.KEYCLOAK_ADMIN,
    KC_BOOTSTRAP_ADMIN_PASSWORD: source.KEYCLOAK_ADMIN_PASSWORD,
    KEYCLOAK_WEB_CLIENT_SECRET: source.KEYCLOAK_WEB_CLIENT_SECRET,
    KEYCLOAK_FEDERATION_ADMIN_SECRET: source.KEYCLOAK_FEDERATION_ADMIN_SECRET,
    KEYCLOAK_ACCOUNT_REMOVAL_SECRET: source.KEYCLOAK_ACCOUNT_REMOVAL_SECRET,
    KEYCLOAK_DEMO_PASSWORD: source.KEYCLOAK_DEMO_PASSWORD,
    KEYCLOAK_HUB_DEMO_PASSWORD: source.KEYCLOAK_HUB_DEMO_PASSWORD,
    KEYCLOAK_API_CLIENT_SECRET: source.KEYCLOAK_API_CLIENT_SECRET,
  };
}
`;

const roots: string[] = [];
afterEach(() => {
  for (const root of roots.splice(0)) rmSync(root, { recursive: true, force: true });
});

function fixture() {
  const root = realpathSync(mkdtempSync(join(tmpdir(), 'learnstack-realm-lifecycle-')));
  roots.push(root);
  for (const directory of ['scripts', 'backend', 'bin', 'frontend/apps/web/.server'])
    mkdirSync(join(root, directory), { recursive: true });
  for (const name of [
    'demo',
    'seed',
    'seed-admin-origins',
    'compose',
    'demo-process',
    'demo-database',
    'migrate',
    'demo-observation',
    'public-runtime',
    'development-realm-owner',
    'local-tool',
    'development-realm-errors',
    'development-backchannel',
    'development-env',
  ])
    writeFileSync(
      join(root, `scripts/${name}.mjs`),
      readFileSync(new URL(`../../../../../scripts/${name}.mjs`, import.meta.url)),
    );
  for (const name of ['seed.sh', 'connection-string.awk'])
    writeFileSync(
      join(root, 'scripts', name),
      readFileSync(new URL(`../../../../../scripts/${name}`, import.meta.url)),
      { mode: name === 'seed.sh' ? 0o700 : 0o600 },
    );
  mkdirSync(join(root, 'frontend/apps/web/scripts'));
  mkdirSync(join(root, 'frontend/scripts'));
  // These fixtures own realm/configuration ordering and cleanup, not package
  // qualification. The separate install-hook suite executes the actual pnpm.
  writeFileSync(
    join(root, 'frontend/scripts/framework-installation.mjs'),
    `export function resolveQualifiedPnpm({ frontendRoot }) {
  if (frontendRoot !== ${JSON.stringify(join(root, 'frontend'))}) throw new Error('Unexpected framework workspace');
  return { command: process.execPath, args: ['qualified-manager.cjs'] };
}\n`,
  );
  writeFileSync(
    join(root, 'frontend/apps/web/scripts/stop-test-child.mjs'),
    readFileSync(new URL('../../scripts/stop-test-child.mjs', import.meta.url)),
  );
  writeFileSync(join(root, 'package.json'), '{"type":"module"}\n');
  writeFileSync(
    join(root, 'scripts/demo-http.mjs'),
    'export async function vacant() {}\nexport async function demoRequest() { throw new Error("Unexpected product request"); }\n',
  );
  writeFileSync(
    join(root, 'scripts/demo-source.mjs'),
    'export async function demoSource() { return { commit: "fixture", tree: "fixture" }; }\n',
  );
  writeFileSync(
    join(root, 'scripts/wait-compose.mjs'),
    `export function defaultServices() { return ['postgres', 'keycloak']; }
export async function waitCompose(selected, processes, signal, postgresOnly = false) {
  const f = globalThis.lifecycle;
  f.events.push(postgresOnly ? 'postgres-ready' : 'ready');
  if (f.selected === undefined) f.selected = selected;
  if (f.signal === undefined) f.signal = signal;
  f.selectionIdentity &&= f.selected === selected;
  f.signalIdentity &&= f.signal === signal;
}
`,
  );
  writeFileSync(
    join(root, 'scripts/reconcile-development-realm.mjs'),
    `import { RealmError } from './development-realm-errors.mjs';
export async function reconcileDevelopmentRealm({ selected, signal, seedIdentityFoundation }) {
  const f = globalThis.lifecycle;
  f.identityFoundationRequested = seedIdentityFoundation === true;
  f.events.push('realm-start');
  f.selectionIdentity &&= selected === f.selected;
  f.signalIdentity &&= signal === f.signal && signal instanceof AbortSignal;
  f.selectedDescription = { project: selected.project, file: selected.file, mode: selected.mode };
  if (f.scenario === 'reconcile-failure') throw f.realmFailure;
  if (f.scenario.startsWith('progress-') && f.scenario.includes('-failure'))
    throw new RealmError('plan', 'identity_conflict', f.preparationDispatched);
  if (f.scenario === 'cancel' || f.scenario.includes('-cancel')) {
    setTimeout(() => f.subject === 'demo' || f.entryCli ? process.kill(process.pid, 'SIGINT') : f.controller.abort(), 10);
    await new Promise(resolve => signal.addEventListener('abort', resolve, { once: true }));
    f.events.push('realm-cancel');
    await new Promise(resolve => setTimeout(resolve, 30));
    f.events.push('realm-joined');
    throw new RealmError(f.preparationDispatched ? 'prepare' : 'preflight', 'cancelled', f.preparationDispatched);
  }
  await new Promise(resolve => setTimeout(resolve, 30));
  f.events.push('realm-complete');
  return { mutations: f.preparationDispatched ? 1 : 0, ...(f.preparationDispatched ? { preparationDispatched: true } : {}) };
}
`,
  );
  writeFileSync(
    join(root, 'frontend/apps/web/.server/ingress.js'),
    `import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { parseEnv } from 'node:util';
export const parseLocalEnvironment = parseEnv;
export function loadLocalEnvironment(root) { return parseEnv(readFileSync(join(root, '.env'), 'utf8')); }
export function publicServerConfiguration(values) {
  return { apiOrigin: 'http://127.0.0.1:5080', secret: values.LEARNSTACK_PUBLIC_HOP_SECRET,
    certificate: values.LEARNSTACK_PUBLIC_TLS_CERT, privateKey: values.LEARNSTACK_PUBLIC_TLS_KEY };
}
`,
  );
  const canaries = [randomBytes(20).toString('hex'), randomBytes(20).toString('hex')];
  const federation = randomBytes(24).toString('hex');
  const removal = randomBytes(24).toString('hex');
  const keyRing = () =>
    JSON.stringify({ active: 'local', keys: { local: randomBytes(32).toString('base64') } });
  const values: Record<string, string> = {
    KEYCLOAK_DEMO_PASSWORD: randomBytes(24).toString('hex'),
    KEYCLOAK_HUB_DEMO_PASSWORD: randomBytes(24).toString('hex'),
    KEYCLOAK_API_CLIENT_SECRET: randomBytes(24).toString('hex'),
    DataExport__KeyRing: keyRing(),
    InvitationEmail__KeyRing: keyRing(),
    POSTGRES_DB: 'learnstack',
    POSTGRES_PASSWORD: 'fixture-postgres',
    KEYCLOAK_ADMIN: 'fixture-admin',
    KEYCLOAK_ADMIN_PASSWORD: canaries[0]!,
    KEYCLOAK_WEB_CLIENT_SECRET: canaries[1]!,
    KEYCLOAK_FEDERATION_ADMIN_SECRET: federation,
    Federation__ClientSecret: federation,
    KEYCLOAK_ACCOUNT_REMOVAL_SECRET: removal,
    AccountRemoval__ClientSecret: removal,
    DataExport__AuditWitnessKey: randomBytes(32).toString('base64'),
    IdentityEvents__ClientSecret: randomBytes(24).toString('hex'),
    Identity__AuthorityId: '01930000-0000-7000-8000-000000009001',
    Authentication__Tenant__Issuer: 'http://localhost:8080/realms/learnstack',
    LEARNSTACK_PUBLIC_API_ORIGIN: 'http://127.0.0.1:5080',
    LEARNSTACK_PUBLIC_HOP_SECRET: 'fixture-hop',
  };
  for (const [suffix, role, key] of [
    ['Migration', 'learnstack_migration', 'LEARNSTACK_MIGRATION_PW'],
    ['Default', 'learnstack_app', 'LEARNSTACK_APP_PW'],
    ['PlatformAdmin', 'learnstack_platform', 'LEARNSTACK_PLATFORM_PW'],
    ['OutboxDispatcher', 'learnstack_outbox_admin', 'LEARNSTACK_OUTBOX_PW'],
  ]) {
    const password = randomBytes(20).toString('hex');
    values[key!] = password;
    // The disposable fixture generates this credential at runtime; none is committed.
    values[`ConnectionStrings__${suffix}`] =
      `Host=localhost;Port=5432;Database=learnstack;Username=${role};Password=${password}`; // leakwatch:ignore
  }
  const source =
    Object.entries(values)
      .map(([key, value]) => `${key}=${value}`)
      .join('\n') + '\n';
  canaries.push(
    values.DataExport__AuditWitnessKey!,
    federation,
    removal,
    values.KEYCLOAK_DEMO_PASSWORD!,
    values.KEYCLOAK_HUB_DEMO_PASSWORD!,
    values.KEYCLOAK_API_CLIENT_SECRET!,
  );
  const template = [
    'KEYCLOAK_DEMO_PASSWORD',
    'KEYCLOAK_HUB_DEMO_PASSWORD',
    'KEYCLOAK_API_CLIENT_SECRET',
    'DataExport__KeyRing',
    'InvitationEmail__KeyRing',
    'DataExport__AuditWitnessKey',
    'KEYCLOAK_ACCOUNT_REMOVAL_SECRET',
  ].reduce((text, name) => text.replaceAll(values[name]!, ''), source);
  writePrivateFileSync(join(root, '.env.example'), template);
  const env = {
    PATH: `${join(root, 'bin')}:${process.env.PATH}`,
    HOME: root,
    NODE_ENV: 'test' as const,
    // This unrelated inherited secret must not enter ordinary child processes.
    Authentication__Bff__ClientSecret: randomBytes(20).toString('hex'),
    ConnectionStrings__OutboxDispatcher: 'ambient-dispatcher',
    DEBUG: '*',
  };
  for (const name of ['docker', 'dotnet'])
    writeFileSync(
      join(root, 'bin', name),
      `#!/bin/sh\nprintf unexpected >> '${join(root, 'actions')}'\nexit 19\n`,
      { mode: 0o700 },
    );
  return { root, env, values, source, template, canaries };
}

type Fixture = ReturnType<typeof fixture>;
type Result = {
  events: string[];
  failure: string;
  notice: string;
  preparationDispatched: boolean;
  exitCode?: number | null;
  selectionIdentity: boolean;
  signalIdentity: boolean;
  selectedDescription?: { project: string; file: string; mode: string };
  commands: Array<{
    command: string;
    args: string[];
    label: string;
    confined: boolean;
    prerequisitesPreserved: boolean;
    buildControls: boolean;
    dockerContext: string | null;
    dockerHome: string | null;
    timeout?: number;
  }>;
  migrationSelection: boolean;
  identityFoundationRequested: boolean;
};

function execute(
  f: Fixture,
  subject: 'seed' | 'demo',
  scenario = 'success',
  demoMode: 'local' | 'ci' = scenario === 'preflight' ? 'local' : 'ci',
  entryCli = false,
) {
  if (subject === 'demo' && scenario !== 'preflight') {
    execFileSync(
      'openssl',
      [
        'req',
        '-x509',
        '-newkey',
        'rsa:2048',
        '-nodes',
        '-keyout',
        join(f.root, 'key.pem'),
        '-out',
        join(f.root, 'cert.pem'),
        '-days',
        '1',
        '-subj',
        '/CN=localhost',
        '-addext',
        'subjectAltName=DNS:localhost',
      ],
      { stdio: 'ignore' },
    );
    if (demoMode === 'local')
      writePrivateFileSync(
        join(f.root, '.env'),
        f.source +
          `LEARNSTACK_PUBLIC_TLS_CERT=${join(f.root, 'cert.pem')}\nLEARNSTACK_PUBLIC_TLS_KEY=${join(f.root, 'key.pem')}\n`,
      );
  }
  const harness = join(f.root, 'scripts/fixture-harness.mjs');
  writeFileSync(
    harness,
    `import { copyFileSync, existsSync, readFileSync, writeFileSync } from 'node:fs';
import { createHash } from 'node:crypto';
import { join } from 'node:path';
import { DemoProcesses } from './demo-process.mjs';
import { composeSelection } from './compose.mjs';
import { RealmError, realmFailureNotice } from './development-realm-errors.mjs';
${composeRealmFixture}
const f = globalThis.lifecycle = { events: [], commands: [], scenario: ${JSON.stringify(scenario)},
  subject: ${JSON.stringify(subject)}, entryCli: ${JSON.stringify(entryCli)}, preparationDispatched: ${JSON.stringify(scenario.startsWith('progress-prepared-'))},
  selectionIdentity: true, signalIdentity: true, migrationSelection: false,
  controller: new AbortController(), seedFailure: new Error('seed refusal'),
  realmFailure: new Error('realm refusal'), boundary: new Error('renderer boundary') };
DemoProcesses.prototype.dispose = async function() {
  f.events.push('dispose');
  if (f.scenario.startsWith('progress-') && f.scenario.endsWith('-cleanup'))
    throw new Error('cleanup refusal', { cause: new Error(${JSON.stringify(f.canaries[0])}) });
};
DemoProcesses.prototype.daemon = function() { f.events.push('daemon'); throw new Error('Unexpected daemon'); };
DemoProcesses.prototype.run = async function(command, args, options = {}) {
  const env = options.env ?? {};
  const isCompose = command === 'docker' && args[0] === 'compose' && args.includes('--project-name');
  const startup = command === 'make' && args.includes('dev');
  const migration = command === 'make' && args.includes('migrate');
  const applicationSeed = command === 'dotnet' && args.length === 1
    && args[0].endsWith('/LearnStack.Tools.Seeder.dll');
  const allowed = new Set(['PATH', 'HOME', 'DOTNET_ROOT', 'TMPDIR', 'APPDATA',
    'HTTP_PROXY', 'HTTPS_PROXY', 'ALL_PROXY', 'NO_PROXY', 'http_proxy', 'https_proxy', 'all_proxy', 'no_proxy',
    'NODE_EXTRA_CA_CERTS', 'SSL_CERT_FILE', 'SSL_CERT_DIR',
    'NUGET_PACKAGES', 'NUGET_HTTP_CACHE_PATH', 'COREPACK_HOME', 'PNPM_HOME', 'XDG_CACHE_HOME',
    'NPM_CONFIG_CACHE', 'npm_config_cache', 'NPM_CONFIG_STORE_DIR', 'npm_config_store_dir',
    'DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER', 'MSBUILDDISABLENODEREUSE',
    ...(startup || migration || command === 'docker' ? ['USERPROFILE', 'XDG_CONFIG_HOME', 'XDG_RUNTIME_DIR', 'DOCKER_CONFIG', 'DOCKER_CONTEXT', 'DOCKER_HOST', 'DOCKER_TLS_VERIFY', 'DOCKER_CERT_PATH', 'DOCKER_DEFAULT_PLATFORM', 'DOCKER_API_VERSION'] : []),
    ...(startup || migration ? ['LEARNSTACK_COMPOSE_PROJECT', 'LEARNSTACK_COMPOSE_ENV_FILE', 'LEARNSTACK_COMPOSE_MODE'] : []),
    ...(migration ? ['ConnectionStrings__Migration', 'Identity__AuthorityId', 'Authentication__Tenant__Issuer', 'DataExport__AuditWitnessKey'] : []),
    ...(options.label === 'Contextual seed convergence' || options.label === 'Application seed convergence' ? ['ConnectionStrings__Default'] : [])]);
  const trustKey = 'LEARNSTACK_KEYCLOAK_TRUST_SHA256';
  const selectedDocker = command === 'docker' && (isCompose || options.label === 'Selected Docker context');
  if (selectedDocker) {
    const root = join(${JSON.stringify(f.root)}, '.data/keycloak-trust/callback-root.pem');
    const expected = existsSync(root) ? createHash('sha256').update(readFileSync(root)).digest('hex') : 'empty';
    if (env[trustKey] === expected) allowed.add(trustKey);
  }
  // The app seed is recognised by its real, argument-free Release DLL call too.
  if (applicationSeed) for (const key of ['ConnectionStrings__Default', 'Identity__AuthorityId',
    'Authentication__Tenant__Issuer', 'Deployment__Mode']) allowed.add(key);
  const runtimeIdentity = !applicationSeed || (env.Identity__AuthorityId === ${JSON.stringify(f.values.Identity__AuthorityId)}
    && env.Authentication__Tenant__Issuer === ${JSON.stringify(f.values.Authentication__Tenant__Issuer)}
    && env.Deployment__Mode === 'Development');
  f.commands.push({ command, args, label: options.label, timeout: options.timeout,
    buildControls: command !== 'dotnet' || (env.DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER === '1' && env.MSBUILDDISABLENODEREUSE === '1'),
    dockerContext: env.DOCKER_CONTEXT ?? null,
    dockerHome: env.HOME ?? null,
    prerequisitesPreserved: (command === 'docker' ? ['DOCKER_CONFIG', 'DOCKER_CONTEXT']
      : ['HTTP_PROXY', 'http_proxy', 'NUGET_PACKAGES'])
      .every(key => process.env[key] === undefined || env[key] === process.env[key]),
    confined: Object.keys(env).every(key => allowed.has(key)) && runtimeIdentity
      && (!migration || (env.DataExport__AuditWitnessKey?.length === 44
        && readFileSync(env.LEARNSTACK_COMPOSE_ENV_FILE, 'utf8').includes('DataExport__AuditWitnessKey=' + env.DataExport__AuditWitnessKey))) });
  if (migration) f.migrationSelection = env.LEARNSTACK_COMPOSE_PROJECT?.startsWith('learnstack-demo-')
    && env.LEARNSTACK_COMPOSE_ENV_FILE === join(${JSON.stringify(f.root)}, '.env')
    && env.LEARNSTACK_COMPOSE_MODE === 'e2e' && env.ConnectionStrings__Migration?.includes('Username=learnstack_migration');
  if (${JSON.stringify(subject)} === 'seed') {
    if (command === 'docker' && JSON.stringify(args) === JSON.stringify(['compose', 'version'])) f.events.push('compose-version');
    if (startup) f.events.push('stack-up');
    if (migration) f.events.push('migrate');
  }
  if (command === 'dotnet' && args.includes('--demo-manifest')) {
    if (existsSync('competing.env')) copyFileSync('competing.env', '.env');
    return JSON.stringify([{ host: 'localhost' }]);
  }
  if (command === 'docker' && args[0] === 'context')
    return JSON.stringify([{ Endpoints: { docker: { Host: f.scenario === 'remote-context'
      || (f.scenario === 'selected-remote-context' && env.DOCKER_CONTEXT === undefined)
      || (f.scenario === 'selected-remote-home' && env.HOME === undefined)
      ? 'tcp://remote.fixture.invalid:2375' : 'unix:///var/run/docker.sock' } } }]);
  if (command === 'openssl' && args[0] === 'req') {
    copyFileSync(join(${JSON.stringify(f.root)}, 'key.pem'), args[args.indexOf('-keyout') + 1]);
    copyFileSync(join(${JSON.stringify(f.root)}, 'cert.pem'), args[args.indexOf('-out') + 1]);
  }
  if (isCompose && args.includes('config')) {
    const environment = composeRealm(args);
    if (f.scenario === 'realm-model-drift') environment.KEYCLOAK_ACCOUNT_REMOVAL_SECRET = 'different';
    return JSON.stringify({ services: { postgres: {}, keycloak: { environment } } });
  }
  if (isCompose && args.includes('stop')) f.events.push('stop-keycloak');
  if (command === 'dotnet' && args.length === 1 && args[0].endsWith('/LearnStack.Tools.Seeder.dll')) {
    f.events.push('appseed');
    if (f.scenario === 'seed-failure') throw f.seedFailure;
    return 'seed-result: {"version":2,"freshTenantIds":[],"qualifiedOriginTenantIds":[]}\\n';
  }
  if (options.label === 'Locked frontend restore'
    && (command !== process.execPath || args.length !== 1
      || args[0] !== join(${JSON.stringify(f.root)}, 'frontend/scripts/install-frontend.mjs')))
    throw new Error('Unexpected frontend restore boundary');
  if (command === process.execPath && args[0] === 'qualified-manager.cjs' && args.at(-1) === 'build') {
    f.events.push('renderer'); throw f.boundary;
  }
  return '';
};
let failure = '', notice = '', preparationDispatched = false;
const report = () => ({ events: f.events, commands: f.commands, failure, notice, preparationDispatched,
  selectionIdentity: f.selectionIdentity, signalIdentity: f.signalIdentity,
  selectedDescription: f.selectedDescription, migrationSelection: f.migrationSelection,
  identityFoundationRequested: f.identityFoundationRequested });
if (${JSON.stringify(entryCli)}) {
  process.on('exit', () => writeFileSync(${JSON.stringify(join(f.root, 'entry-report'))}, JSON.stringify(report())));
} else {
console.log = () => {};
try {
  if (${JSON.stringify(subject)} === 'seed') {
    const { seedDevelopment } = await import('./seed.mjs');
    f.selected = composeSelection('dev', { ...process.env, LEARNSTACK_COMPOSE_PROJECT: 'owned-seed', LEARNSTACK_COMPOSE_ENV_FILE: 'selected.env' });
    f.signal = f.controller.signal;
    await seedDevelopment({ selected: f.selected, signal: f.signal });
  } else {
    const { startDemo } = await import('./demo.mjs');
    await startDemo(${JSON.stringify(demoMode)});
  }
} catch (error) {
  failure = error.message;
  notice = ${JSON.stringify(subject)} === 'demo' ? (await import('./demo.mjs')).demoFailureMessage(error) : realmFailureNotice(error);
  preparationDispatched = error instanceof RealmError && error.preparationDispatched === true;
}
process.stdout.write(JSON.stringify(report()));
}
`,
  );
  const environment: NodeJS.ProcessEnv = { ...f.env };
  if (subject === 'demo') delete environment.ConnectionStrings__OutboxDispatcher;
  if (entryCli && subject === 'seed')
    Object.assign(environment, {
      LEARNSTACK_COMPOSE_PROJECT: 'owned-seed',
      LEARNSTACK_COMPOSE_ENV_FILE: 'selected.env',
    });
  const execution = spawnSync(
    process.execPath,
    entryCli
      ? [
          '--import',
          harness,
          join(f.root, `scripts/${subject}.mjs`),
          ...(subject === 'demo' ? [demoMode] : []),
        ]
      : [harness],
    { cwd: f.root, env: environment, encoding: 'utf8', timeout: 10000 },
  );
  expect(execution.error).toBeUndefined();
  if (!entryCli) expect(execution.status, execution.stderr).toBe(0);
  expect(execution.signal).toBeNull();
  for (const canary of f.canaries) {
    expect(execution.stdout).not.toContain(canary);
    expect(execution.stderr).not.toContain(canary);
  }
  if (entryCli)
    return {
      ...(JSON.parse(readFileSync(join(f.root, 'entry-report'), 'utf8')) as Result),
      failure: execution.stderr.trim(),
      notice: execution.stderr.trim(),
      exitCode: execution.status,
    };
  return JSON.parse(execution.stdout) as Result;
}

type BoundaryEvent = {
  stage: string;
  confined: boolean;
  selected: boolean;
  parentPrivate?: boolean;
};

function makeSeedFixture() {
  const f = fixture();
  const selectedFile = join(f.root, 'selected.env');
  const events = join(f.root, 'boundary-events');
  const project = 'owned-seed-boundary';
  const dockerConfiguration = join(f.root, 'docker-config');
  writeFileSync(
    join(f.root, 'Makefile'),
    readFileSync(new URL('../../../../../Makefile', import.meta.url)),
  );
  for (const name of ['wait-compose', 'demo-http'])
    writeFileSync(
      join(f.root, `scripts/${name}.mjs`),
      readFileSync(new URL(`../../../../../scripts/${name}.mjs`, import.meta.url)),
    );
  mkdirSync(
    join(
      f.root,
      'backend/src/Modules/Tenancy/LearnStack.Modules.Tenancy.Infrastructure/Persistence/Migrations',
    ),
    { recursive: true },
  );
  const decoys = [randomBytes(20).toString('hex'), randomBytes(20).toString('hex')];
  f.canaries.push(...decoys);
  const defaultSource = f.source
    .replace(f.values.KEYCLOAK_ADMIN_PASSWORD!, decoys[0]!)
    .replace(f.values.KEYCLOAK_WEB_CLIENT_SECRET!, decoys[1]!)
    .replaceAll('Host=localhost', 'Host=127.0.0.1');
  writePrivateFileSync(join(f.root, '.env'), defaultSource);
  writePrivateFileSync(selectedFile, f.source);
  // These are command-wiring controls. The real provider proofs own Docker and .NET behavior.
  writeFileSync(
    join(f.root, 'scripts/boundary-observer.mjs'),
    `import { appendFileSync, existsSync, readFileSync } from 'node:fs';
import { createHash } from 'node:crypto';
import { parseEnv } from 'node:util';
export const values = parseEnv(readFileSync(${JSON.stringify(selectedFile)}, 'utf8'));
export function record(stage, connection, selected = true, dockerTrust = false) {
  const permitted = connection === undefined ? undefined : 'ConnectionStrings__' + connection;
  const root = ${JSON.stringify(join(f.root, '.data/keycloak-trust/callback-root.pem'))};
  const expectedTrust = existsSync(root) ? createHash('sha256').update(readFileSync(root)).digest('hex') : 'empty';
  const confined = Object.keys(process.env).every(key =>
    !/keycloak|connectionstrings|_pw$|password|bff|debug|private|dataexport/i.test(key) || key === permitted
    || (stage === 'authority-install' && key === 'DataExport__AuditWitnessKey')
    || (dockerTrust && selected && ['stack-up', 'readiness-config'].includes(stage)
      && key === 'LEARNSTACK_KEYCLOAK_TRUST_SHA256' && process.env[key] === expectedTrust));
  const connectionMatches = permitted === undefined || process.env[permitted] === values[permitted];
  const metadataMatches = connection !== 'Migration' || stage === 'authority-install' || (
    process.env.LEARNSTACK_COMPOSE_PROJECT === ${JSON.stringify(project)}
    && process.env.LEARNSTACK_COMPOSE_ENV_FILE === ${JSON.stringify(selectedFile)}
    && process.env.LEARNSTACK_COMPOSE_MODE === 'e2e');
  const needsDocker = ['compose-version', 'realm-config', 'stack-up', 'postgres-readiness', 'readiness-config',
    'readiness-status', 'migration-tools', 'migration-build', 'migration-ef'].includes(stage);
  const dockerMatches = !needsDocker || (process.env.DOCKER_CONTEXT === 'fixture-context'
    && process.env.DOCKER_HOST === 'unix:///fixture/docker.sock'
    && process.env.DOCKER_CONFIG === ${JSON.stringify(dockerConfiguration)});
  appendFileSync(${JSON.stringify(events)}, JSON.stringify({ stage, confined,
    selected: selected && connectionMatches && metadataMatches && dockerMatches }) + '\\n');
}
`,
  );
  const preload = join(f.root, 'scripts/boundary-discovery.mjs');
  writeFileSync(
    preload,
    `globalThis.fetch = async function(input) {
  const url = String(input);
  if (!/^http:\\/\\/localhost:8080\\/realms\\/(learnstack|learnstack-hub)\\/\\.well-known\\/openid-configuration$/.test(url)) throw new Error('Unexpected fixture request');
  return new Response(JSON.stringify({ issuer: url.slice(0, url.indexOf('/.well-known/')) }));
};
`,
  );
  writeFileSync(
    join(f.root, 'bin/node'),
    `#!${process.execPath}
import { spawnSync } from 'node:child_process';
import { record } from '../scripts/boundary-observer.mjs';
const args = process.argv.slice(2);
if (args[0] === 'scripts/wait-compose.mjs') record('postgres-readiness', 'Migration');
const child = spawnSync(${JSON.stringify(process.execPath)}, ['--import', ${JSON.stringify(preload)}, ...args], { stdio: 'inherit', env: process.env });
process.exit(child.status ?? 19);
`,
    { mode: 0o700 },
  );
  writeFileSync(
    join(f.root, 'bin/docker'),
    `#!${process.execPath}
import { record } from '../scripts/boundary-observer.mjs';
${composeRealmFixture}
const args = process.argv.slice(2);
if (JSON.stringify(args) === JSON.stringify(['compose', 'version'])) {
  record('compose-version');
} else if (JSON.stringify(args) === JSON.stringify(['context', 'inspect'])) {
  process.stdout.write(JSON.stringify([{ Endpoints: { docker: { Host: 'unix:///fixture/docker.sock' } } }]));
} else {
  const selected = args[0] === 'compose' && args[args.indexOf('--project-name') + 1] === ${JSON.stringify(project)}
    && args[args.indexOf('--env-file') + 1] === ${JSON.stringify(selectedFile)}
    && args.filter(arg => arg === '-f').length === 2;
  const names = ['postgres', 'keycloak', 'one', 'two', 'three', 'four', 'five'];
  if (args.includes('up') && args.at(-1) === '-d') record('stack-up', undefined, selected, true);
  else if (args.includes('config') && args.at(-1) === '--format=json') {
    record('realm-config', undefined, selected);
    process.stdout.write(JSON.stringify({ services: { keycloak: { environment: composeRealm(args) } } }));
  }
  else if (args.includes('config') && args.at(-1) === 'json') {
    record('readiness-config', undefined, selected, true);
    process.stdout.write(JSON.stringify({ services: Object.fromEntries(names.map(name => [name, {}])) }));
  } else if (args.includes('ps') && args.at(-1) === 'json') {
    record('readiness-status', undefined, selected);
    process.stdout.write(JSON.stringify(names.map(Service => ({ Service, State: 'running' }))));
  } else process.exit(19);
}
`,
    { mode: 0o700 },
  );
  writeFileSync(
    join(f.root, 'bin/dotnet'),
    `#!${process.execPath}
import { record, values } from '../scripts/boundary-observer.mjs';
const args = process.argv.slice(2);
if (process.env.DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER !== '1' || process.env.MSBUILDDISABLENODEREUSE !== '1') process.exit(19);
if (args.length === 1 && args[0].endsWith('/LearnStack.Tools.IdentityAuthorityInstaller.dll')) {
  record('authority-install', 'Migration', process.env.Identity__AuthorityId === values.Identity__AuthorityId
    && process.env.DataExport__AuditWitnessKey === values.DataExport__AuditWitnessKey
    && process.env.Authentication__Tenant__Issuer === values.Authentication__Tenant__Issuer);
  process.exit(0);
}
if (process.cwd() !== ${JSON.stringify(join(f.root, 'backend'))}) process.exit(19);
if (JSON.stringify(args) === JSON.stringify(['tool', 'restore'])) record('migration-tools');
else if (JSON.stringify(args) === JSON.stringify(['build', 'src/LearnStack.Api', '--configuration', 'Release', '--nologo', '--disable-build-servers'])) record('migration-build');
else if (JSON.stringify(args) === JSON.stringify(['build', 'src/LearnStack.Tools.IdentityAuthorityInstaller', '--configuration', 'Release', '--nologo', '--disable-build-servers'])) record('authority-build');
else if (args[0] === 'ef' && args[1] === 'database' && args[2] === 'update') record('migration-ef', 'Migration', !args.includes('--connection') && !args.some(arg => arg.includes('Password=')));
else if (JSON.stringify(args) === JSON.stringify(['build', 'src/LearnStack.Tools.Seeder', '--configuration', 'Release', '--nologo', '--disable-build-servers'])) record('seeder-build');
else if (args.length === 1 && args[0] === ${JSON.stringify(join(f.root, 'backend/src/LearnStack.Tools.Seeder/bin/Release/net10.0/LearnStack.Tools.Seeder.dll'))}) {
  record('appseed', 'Default');
  process.stdout.write('seed-result: {"version":2,"freshTenantIds":[],"qualifiedOriginTenantIds":[]}\\n');
}
else process.exit(19);
`,
    { mode: 0o700 },
  );
  writeFileSync(
    join(f.root, 'scripts/reconcile-development-realm.mjs'),
    `import { appendFileSync, readFileSync } from 'node:fs';
import { realmEnvironment } from './development-realm-owner.mjs';
export async function reconcileDevelopmentRealm({ selected, signal, seedIdentityFoundation }) {
  const values = realmEnvironment(readFileSync(selected.file, 'utf8'));
  const parentPrivate = Object.entries(values).every(([key, value]) => process.env[key] === value);
  const selectedSource = selected.file === ${JSON.stringify(selectedFile)} && selected.project === ${JSON.stringify(project)}
    && selected.mode === 'e2e' && signal instanceof AbortSignal && seedIdentityFoundation === true;
  appendFileSync(${JSON.stringify(events)}, JSON.stringify({ stage: 'realm', confined: true,
    selected: selectedSource, parentPrivate }) + '\\n');
  return { mutations: 0 };
}
`,
  );
  const environment = {
    ...f.env,
    KEYCLOAK_ADMIN: f.values.KEYCLOAK_ADMIN!,
    KEYCLOAK_DEMO_PASSWORD: f.values.KEYCLOAK_DEMO_PASSWORD!,
    KEYCLOAK_HUB_DEMO_PASSWORD: f.values.KEYCLOAK_HUB_DEMO_PASSWORD!,
    KEYCLOAK_API_CLIENT_SECRET: f.values.KEYCLOAK_API_CLIENT_SECRET!,
    KEYCLOAK_ADMIN_PASSWORD: f.values.KEYCLOAK_ADMIN_PASSWORD!,
    KEYCLOAK_WEB_CLIENT_SECRET: f.values.KEYCLOAK_WEB_CLIENT_SECRET!,
    ConnectionStrings__Migration: f.values.ConnectionStrings__Migration!,
    ConnectionStrings__Default: f.values.ConnectionStrings__Default!,
    LEARNSTACK_COMPOSE_PROJECT: project,
    LEARNSTACK_COMPOSE_ENV_FILE: selectedFile,
    LEARNSTACK_COMPOSE_MODE: 'e2e',
    DOCKER_CONTEXT: 'fixture-context',
    DOCKER_HOST: 'unix:///fixture/docker.sock',
    DOCKER_CONFIG: dockerConfiguration,
    UNRELATED_PRIVATE_VALUE: randomBytes(20).toString('hex'),
    LEARNSTACK_KEYCLOAK_TRUST_SHA256: 'forged-caller-trust-digest',
    DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER: '0',
    MSBUILDDISABLENODEREUSE: '0',
  };
  const sensitiveValues = [
    ...f.canaries,
    environment.Authentication__Bff__ClientSecret,
    environment.UNRELATED_PRIVATE_VALUE,
    ...Object.entries(f.values)
      .filter(([key]) => key.startsWith('ConnectionStrings__'))
      .map(([, value]) => value),
  ];
  return {
    root: f.root,
    environment,
    selectedFile,
    sensitiveValues,
    run(expectSuccess = true) {
      writeFileSync(events, '');
      const execution = spawnSync('make', ['seed'], {
        cwd: f.root,
        env: environment,
        encoding: 'utf8',
        timeout: 15000,
      });
      expect(
        sensitiveValues.some(
          (value) => execution.stdout.includes(value) || execution.stderr.includes(value),
        ),
      ).toBe(false);
      expect(execution.error).toBeUndefined();
      if (expectSuccess) expect(execution.status).toBe(0);
      else expect(execution.status).not.toBe(0);
      expectSamePrivateValue(readFileSync(join(f.root, '.env'), 'utf8'), defaultSource);
      expectSamePrivateValue(readFileSync(selectedFile, 'utf8'), f.source);
      return readFileSync(events, 'utf8')
        .trim()
        .split('\n')
        .map((line) => JSON.parse(line) as BoundaryEvent);
    },
  };
}

type ReadinessCleanupResult = {
  readinessReason: string;
  cleanupRefused: boolean;
  observedDocker: boolean;
  readinessTimeouts: number[];
  sameOwner: boolean;
  childSurvivesOwnerCleanup: boolean;
  otherOwnedGroupSurvivesOwnerCleanup: boolean;
  heartbeatContinuesAfterCleanup: boolean;
  nestedCleanupStarted: boolean;
};

function readinessCleanupFixture(kind: 'cancelled' | 'deadline') {
  const f = makeSeedFixture();
  const marker = join(f.root, 'owned-docker.json');
  const heartbeat = join(f.root, 'heartbeat');
  const nestedCleanup = join(f.root, 'nested-cleanup');
  const nestedRelease = join(f.root, 'release-nested-cleanup');
  const cleanupComplete = join(f.root, 'fixture-cleanup-complete');
  const dockerRetired = join(f.root, 'docker-retired');
  const dockerRelease = join(f.root, 'release-owned-docker');
  const ownership = randomBytes(16).toString('hex');
  writeFileSync(
    join(f.root, 'bin/docker'),
    `#!${process.execPath}
import { appendFileSync, existsSync, readFileSync, writeFileSync } from 'node:fs';
${composeRealmFixture}
const args = process.argv.slice(2);
if (args.includes('config') && args.at(-1) === '--format=json') {
  process.stdout.write(JSON.stringify({ services: { keycloak: { environment: composeRealm(args) } } }));
} else if (args.includes('config')) {
  process.on('SIGTERM', () => {});
  writeFileSync(${JSON.stringify(marker)}, JSON.stringify({ pid: process.pid, ownership: ${JSON.stringify(ownership)} }));
  writeFileSync(${JSON.stringify(heartbeat)}, '.');
  setInterval(() => {
    if (existsSync(${JSON.stringify(dockerRelease)})
        && readFileSync(${JSON.stringify(dockerRelease)}, 'utf8') === ${JSON.stringify(ownership)})
      process.exit(0);
    appendFileSync(${JSON.stringify(heartbeat)}, '.');
  }, 20);
} else if (args[0] === 'context') {
  process.stdout.write(JSON.stringify([{ Endpoints: { docker: { Host: 'unix:///fixture/docker.sock' } } }]));
} else if (args.includes('up') || JSON.stringify(args) === JSON.stringify(['compose', 'version'])) process.exit(0);
else process.exit(19);
`,
    { mode: 0o700 },
  );
  const stopHelper = join(f.root, 'frontend/apps/web/scripts/stop-test-child.mjs');
  writeFileSync(
    join(f.root, 'frontend/apps/web/scripts/stop-test-child-actual.mjs'),
    readFileSync(stopHelper),
  );
  // Hold only the nested CLI cleanup to expose competing owners deterministically.
  // The seed owner still executes the unchanged native stop helper and deadlines.
  writeFileSync(
    stopHelper,
    `import { existsSync, readFileSync, writeFileSync } from 'node:fs';
import { stopTestChild as actualStop } from './stop-test-child-actual.mjs';
export { assertUnforcedTestChildStop, stopProductionRuntimeOwner } from './stop-test-child-actual.mjs';
export async function stopTestChild(child) {
  if (process.argv[1]?.endsWith('/wait-compose.mjs')) {
    writeFileSync(${JSON.stringify(nestedCleanup)}, 'started');
    while (!existsSync(${JSON.stringify(nestedRelease)}))
      await new Promise(resolve => setTimeout(resolve, 10));
  }
  const stopped = await actualStop(child);
  if (existsSync(${JSON.stringify(marker)})) {
    const value = JSON.parse(readFileSync(${JSON.stringify(marker)}, 'utf8'));
    if (value.ownership === ${JSON.stringify(ownership)} && value.pid === child.pid)
      writeFileSync(${JSON.stringify(dockerRetired)}, 'retired');
  }
  return stopped;
}
`,
  );
  const driver = join(f.root, 'scripts/readiness-cleanup-driver.mjs');
  writeFileSync(
    driver,
    `import { existsSync, readFileSync, writeFileSync } from 'node:fs';
import { composeSelection } from './compose.mjs';
import { DemoProcesses } from './demo-process.mjs';
import { seedDevelopment } from './seed.mjs';
import { stopTestChild } from '../frontend/apps/web/scripts/stop-test-child.mjs';
console.log = () => {};
const controller = new AbortController();
const tracked = [];
const retiredGroups = new Set();
const nativeKill = process.kill.bind(process);
// Observe the native helper's absence witness before any saved PID can recycle.
// The fixture also fails if a later observer or cleanup reuses that retired handle.
process.kill = (pid, signal) => {
  if (pid < 0 && retiredGroups.has(-pid)) throw new Error('Fixture group is already retired');
  try { return nativeKill(pid, signal); }
  catch (error) {
    if (error.code === 'ESRCH' && pid < 0 && tracked.some(child => child.pid === -pid)) retiredGroups.add(-pid);
    throw error;
  }
};
const start = DemoProcesses.prototype.start;
DemoProcesses.prototype.start = function(...args) {
  const running = start.apply(this, args);
  tracked.push(running.child);
  return running;
};
const run = DemoProcesses.prototype.run;
const readinessTimeouts = [];
const readinessDeadlines = [];
let readinessReason = '';
let seedOwner;
let sameOwner = true;
DemoProcesses.prototype.run = function(command, args, options = {}) {
  const observeReadiness = operation => options.label !== 'Compose readiness' ? operation : operation.catch(error => {
    readinessReason = error.reason ?? 'unexpected';
    throw error;
  });
  if (options.label === 'Docker Compose prerequisite') seedOwner = this;
  if (options.label === 'Compose readiness') {
    readinessTimeouts.push(options.timeout);
    sameOwner &&= this === seedOwner;
    if (${JSON.stringify(kind)} === 'deadline') {
      const deadline = new AbortController();
      readinessDeadlines.push(deadline);
      const timeout = AbortSignal.timeout;
      AbortSignal.timeout = milliseconds => milliseconds === options.timeout
        ? deadline.signal : timeout(milliseconds);
      try { return observeReadiness(run.call(this, command, args, options)); }
      finally { AbortSignal.timeout = timeout; }
    }
  }
  return observeReadiness(run.call(this, command, args, options));
};
// The kernel may report EPERM during retirement on Darwin. Presence is
// uncertain until ESRCH. Keep polling within the same retirement deadline.
const alive = pid => {
  try { process.kill(pid, 0); return true; }
  catch (error) {
    if (error.code === 'ESRCH') return false;
    if (error.code === 'EPERM') return true;
    throw error;
  }
};
let retired = false;
const ownedDockerAlive = pid => {
  retired ||= existsSync(${JSON.stringify(dockerRetired)});
  if (retired) return false;
  if (alive(pid)) return true;
  retired = true;
  writeFileSync(${JSON.stringify(dockerRetired)}, 'retired');
  return false;
};
const ownedPid = () => {
  if (!existsSync(${JSON.stringify(marker)})) return undefined;
  const value = JSON.parse(readFileSync(${JSON.stringify(marker)}, 'utf8'));
  if (value.ownership !== ${JSON.stringify(ownership)} || !Number.isSafeInteger(value.pid) || value.pid <= 0) throw new Error('Invalid fixture ownership');
  return value.pid;
};
let cancelled = false;
const poll = setInterval(() => {
  if (existsSync(${JSON.stringify(marker)}) && !cancelled) {
    cancelled = true;
    if (${JSON.stringify(kind)} === 'cancelled') controller.abort();
    else for (const deadline of readinessDeadlines) deadline.abort();
  }
}, 10);
const watchdog = setTimeout(() => controller.abort(), 9000);
let result;
try {
  let cleanupRefused = false;
  try { await seedDevelopment({ selected: composeSelection('e2e'), signal: controller.signal }); }
  catch (error) {
    cleanupRefused = error instanceof AggregateError
      && error.message === 'Owned process cleanup failed; private files retained';
    if (!cleanupRefused) throw error;
  }
  clearInterval(poll);
  clearTimeout(watchdog);
  const pid = ownedPid();
  const childSurvived = pid !== undefined && ownedDockerAlive(pid);
  const trackedGroupAlive = () => tracked.some(child => child.pid !== undefined
    && !retiredGroups.has(child.pid) && alive(-child.pid));
  const groupSurvived = trackedGroupAlive();
  const before = existsSync(${JSON.stringify(heartbeat)}) ? readFileSync(${JSON.stringify(heartbeat)}, 'utf8') : '';
  await new Promise(resolve => setTimeout(resolve, 300));
  const after = existsSync(${JSON.stringify(heartbeat)}) ? readFileSync(${JSON.stringify(heartbeat)}, 'utf8') : '';
  result = { readinessReason, cleanupRefused, observedDocker: pid !== undefined, readinessTimeouts, sameOwner,
    childSurvivesOwnerCleanup: childSurvived || (pid !== undefined && ownedDockerAlive(pid)),
    otherOwnedGroupSurvivesOwnerCleanup: groupSurvived || trackedGroupAlive(), heartbeatContinuesAfterCleanup: before !== after,
    nestedCleanupStarted: existsSync(${JSON.stringify(nestedCleanup)}) };
} finally {
  clearInterval(poll);
  clearTimeout(watchdog);
  writeFileSync(${JSON.stringify(nestedRelease)}, 'release');
  // An observed leaderless group remains uncertain. Release only this fixture's
  // nonce-bound inert Docker work; never signal a saved group after leader loss.
  const stopped = await Promise.allSettled(tracked.map(child => stopTestChild(child)));
  if (stopped.some(item => item.status === 'rejected')) {
    if (!existsSync(${JSON.stringify(nestedCleanup)}) || stopped.some(item => item.status === 'rejected'
        && item.reason?.message !== 'Owned fixture process group did not stop'))
      throw new Error('Unexpected fixture stop refusal');
  }
  writeFileSync(${JSON.stringify(dockerRelease)}, ${JSON.stringify(ownership)});
  const retirementDeadline = Date.now() + 3000;
  const pid = ownedPid();
  if (pid !== undefined && ownedDockerAlive(pid)) {
    while (ownedDockerAlive(pid)) {
      if (Date.now() >= retirementDeadline) throw new Error('Fixture Docker did not stop');
      await new Promise(resolve => setTimeout(resolve, 20));
    }
  }
  for (const child of tracked) {
    while (child.pid !== undefined && !retiredGroups.has(child.pid)) {
      if (!alive(-child.pid)) break;
      if (Date.now() >= retirementDeadline) throw new Error('Fixture group did not stop');
      await new Promise(resolve => setTimeout(resolve, 20));
    }
  }
  writeFileSync(${JSON.stringify(cleanupComplete)}, 'complete');
  process.kill = nativeKill;
}
process.stdout.write(JSON.stringify(result));
`,
  );
  async function cleanupOrphanedDocker() {
    writeFileSync(nestedRelease, 'release');
    if (existsSync(cleanupComplete) || existsSync(dockerRetired) || !existsSync(marker)) return;
    const value = JSON.parse(readFileSync(marker, 'utf8')) as {
      pid: number;
      ownership: string;
    };
    if (value.ownership !== ownership || !Number.isSafeInteger(value.pid) || value.pid <= 0)
      throw new Error('Invalid fixture ownership');
    let retired = false;
    const groupAlive = () => {
      if (retired) return false;
      try {
        process.kill(-value.pid, 0);
        return true;
      } catch (error) {
        if ((error as NodeJS.ErrnoException).code === 'EPERM') return true;
        if ((error as NodeJS.ErrnoException).code !== 'ESRCH') throw error;
        retired = true;
        writeFileSync(dockerRetired, 'retired');
        return false;
      }
    };
    writeFileSync(dockerRelease, ownership);
    const deadline = Date.now() + 3000;
    while (groupAlive()) {
      if (Date.now() >= deadline) throw new Error('Fixture Docker did not stop');
      await new Promise((resolve) => setTimeout(resolve, 20));
    }
  }
  return {
    async run() {
      for (const path of [
        marker,
        heartbeat,
        nestedCleanup,
        nestedRelease,
        cleanupComplete,
        dockerRetired,
        dockerRelease,
      ])
        rmSync(path, { force: true });
      let execution;
      try {
        execution = spawnSync(process.execPath, [driver], {
          cwd: f.root,
          env: f.environment,
          encoding: 'utf8',
          // Leave room for the 9s abort watchdog, both 5s shutdown
          // phases, and the final 3s retirement observation.
          timeout: 25000,
        });
      } finally {
        // A failed driver cannot leave its one recorded fixture group behind.
        await cleanupOrphanedDocker();
      }
      expect(
        f.sensitiveValues.some(
          (value) => execution.stdout.includes(value) || execution.stderr.includes(value),
        ),
      ).toBe(false);
      expect(execution.error).toBeUndefined();
      expect(execution.stderr).toBe('');
      expect(execution.status).toBe(0);
      expect(existsSync(cleanupComplete)).toBe(true);
      return JSON.parse(execution.stdout) as ReadinessCleanupResult;
    },
    plantNestedReadiness() {
      const path = join(f.root, 'scripts/seed.mjs');
      const source = readFileSync(path, 'utf8');
      const direct = '    await waitCompose(selected, processes, signal, true);';
      expect(source.split(direct)).toHaveLength(2);
      writeFileSync(
        path,
        source.replace(
          direct,
          `    await processes.run('make', ['wait-postgres'], {
      cwd: repositoryRoot, env: selectedPrerequisites, label: 'Compose readiness', timeout: 15000,
    });`,
        ),
      );
    },
  };
}

describe('shared realm handoff lifecycle', () => {
  it.each(['success', 'seed-failure', 'reconcile-failure', 'cancel'] as const)(
    'awaits the local demo %s handoff and joins cancellation before cleanup',
    (scenario) => {
      const f = fixture();
      const result = execute(f, 'demo', scenario, 'local');
      expect(result.failure).toBe(
        {
          success: 'renderer boundary',
          'seed-failure': 'seed refusal',
          'reconcile-failure': 'realm refusal',
          cancel: 'demo: setup cancelled',
        }[scenario],
      );
      const expected = ['postgres-ready', 'ready', 'appseed'];
      if (scenario !== 'seed-failure') expected.push('realm-start');
      if (scenario === 'success') expected.push('realm-complete', 'renderer');
      if (scenario === 'cancel') expected.push('realm-cancel', 'realm-joined');
      expect(result.events).toEqual([...expected, 'dispose']);
      expect(result.events).not.toContain('stop-keycloak');
      expect(result.events).not.toContain('daemon');
      expect(result.selectionIdentity).toBe(true);
      expect(result.signalIdentity).toBe(true);
      if (scenario !== 'seed-failure')
        expect(result.selectedDescription).toEqual({
          project: 'learnstack-dev',
          file: join(f.root, '.env'),
          mode: 'dev',
        });
      expect(result.commands.every((command) => command.confined)).toBe(true);
      expect(existsSync(join(f.root, '.env'))).toBe(true);
    },
  );

  it.each(['cancel', 'deadline', 'cancel-cleanup-failure'] as const)(
    'reports actual demo CLI setup %s with closed reasons after joined cleanup',
    (scenario) => {
      const f = fixture();
      const events = join(f.root, 'setup-events');
      const preload = join(f.root, 'scripts/setup-control.mjs');
      writePrivateFileSync(
        preload,
        `import { appendFileSync } from 'node:fs';
import { DemoCommandError, DemoProcesses } from './demo-process.mjs';
const record = value => appendFileSync(${JSON.stringify(events)}, value + '\\n');
DemoProcesses.prototype.run = async function(command, args, options) {
  record('setup');
  if (${JSON.stringify(scenario)} === 'deadline')
    throw new DemoCommandError(options.label, new Error(${JSON.stringify(f.canaries[0])}), undefined, { reason: 'deadline' });
  process.kill(process.pid, 'SIGINT');
  await new Promise(resolve => setTimeout(resolve, 10));
  this.assertActive();
};
DemoProcesses.prototype.dispose = async function() {
  await new Promise(resolve => setTimeout(resolve, 20));
  record('joined');
  if (${JSON.stringify(scenario)} === 'cancel-cleanup-failure') throw new Error(${JSON.stringify(f.canaries[1])});
};
`,
      );
      const result = spawnSync(
        process.execPath,
        ['--import', preload, join(f.root, 'scripts/demo.mjs'), 'local'],
        {
          cwd: f.root,
          env: f.env,
          encoding: 'utf8',
          timeout: 5000,
        },
      );
      expect(result.error).toBeUndefined();
      expect(result.signal).toBeNull();
      expect(result.status).toBe(scenario === 'cancel' ? 130 : 1);
      expect(result.stderr).toBe(
        {
          cancel: 'demo: setup cancelled\n',
          deadline: 'demo: Required node failed (deadline)\n',
          'cancel-cleanup-failure':
            'demo: Cleanup could not be confirmed; owned private files retained failed (cleanup)\n',
        }[scenario],
      );
      expect(readFileSync(events, 'utf8')).toBe('setup\njoined\n');
      expect(existsSync(join(f.root, '.data/demo.lock'))).toBe(
        scenario === 'cancel-cleanup-failure',
      );
      for (const canary of f.canaries) {
        expect(result.stdout).not.toContain(canary);
        expect(result.stderr).not.toContain(canary);
      }
    },
    10_000,
  );

  it.each(['cancelled', 'deadline'] as const)(
    'joins readiness Docker after %s and rejects a nested readiness owner',
    async (kind) => {
      const f = readinessCleanupFixture(kind);
      const stopped = (result: ReadinessCleanupResult) =>
        !result.childSurvivesOwnerCleanup &&
        !result.otherOwnedGroupSurvivesOwnerCleanup &&
        !result.heartbeatContinuesAfterCleanup;
      const clean = await f.run();
      expect(clean.readinessReason).toBe(kind);
      expect(clean.cleanupRefused).toBe(true);
      expect(clean.observedDocker).toBe(true);
      expect(clean.readinessTimeouts).toEqual([15000]);
      expect(clean.sameOwner).toBe(true);
      expect(clean.nestedCleanupStarted).toBe(false);
      expect(clean.otherOwnedGroupSurvivesOwnerCleanup).toBe(false);
      expect(stopped(clean)).toBe(true);

      f.plantNestedReadiness();
      const nested = await f.run();
      expect(nested.readinessReason).toBe(kind);
      expect(nested.cleanupRefused).toBe(true);
      expect(nested.observedDocker).toBe(true);
      expect(nested.readinessTimeouts).toEqual([15000]);
      expect(nested.nestedCleanupStarted).toBe(true);
      // The deliberately nested topology now retains its leaderless group;
      // refusing a stale group signal must not make this dirty twin look clean.
      expect(nested.otherOwnedGroupSurvivesOwnerCleanup).toBe(true);
      expect(stopped(nested)).toBe(false);
      expect(nested.childSurvivesOwnerCleanup).toBe(true);
      expect(nested.heartbeatContinuesAfterCleanup).toBe(true);
    },
    60000,
  );

  it('confines actual make seed preparation and rejects the old prerequisite topology', () => {
    const f = makeSeedFixture();
    const confined = (events: BoundaryEvent[]) => events.every((event) => event.confined);
    const events = f.run();
    expect(events.map((event) => event.stage)).toEqual([
      'compose-version',
      'realm-config',
      'stack-up',
      'readiness-config',
      'readiness-status',
      'migration-tools',
      'migration-build',
      'authority-build',
      'migration-ef',
      'authority-install',
      'readiness-config',
      'readiness-status',
      'seeder-build',
      'appseed',
      'realm',
    ]);
    expect(confined(events)).toBe(true);
    expect(events.every((event) => event.selected)).toBe(true);
    expect(events.at(-1)?.parentPrivate).toBe(true);

    const docker = join(f.root, 'bin/docker');
    const dockerSource = readFileSync(docker, 'utf8');
    const forgedTrust = dockerSource.replace(
      "record('stack-up', undefined, selected, true)",
      "(process.env.LEARNSTACK_KEYCLOAK_TRUST_SHA256 = 'forged-child-trust-digest', record('stack-up', undefined, selected, true))",
    );
    expect(forgedTrust).not.toBe(dockerSource);
    writeFileSync(docker, forgedTrust);
    expect(f.run().find((event) => event.stage === 'stack-up')?.confined).toBe(false);
    writeFileSync(docker, dockerSource);

    const dotnet = join(f.root, 'bin/dotnet');
    const dotnetSource = readFileSync(dotnet, 'utf8');
    const leakedTrust = dotnetSource.replace(
      "record('seeder-build')",
      "(process.env.LEARNSTACK_KEYCLOAK_TRUST_SHA256 = 'empty', record('seeder-build'))",
    );
    expect(leakedTrust).not.toBe(dotnetSource);
    writeFileSync(dotnet, leakedTrust);
    expect(f.run().find((event) => event.stage === 'seeder-build')?.confined).toBe(false);
    writeFileSync(dotnet, dotnetSource);

    const makefile = join(f.root, 'Makefile');
    const source = readFileSync(makefile, 'utf8');
    const planted = source.replace(
      /^seed: \.env(?=\s*##)/m,
      'seed: .env dev wait-postgres migrate',
    );
    expect(planted).not.toBe(source);
    writeFileSync(makefile, planted);
    const inherited = f.run(false);
    expect(confined(inherited)).toBe(false);
    expect(inherited.some((event) => event.stage.startsWith('migration-'))).toBe(false);
    expect(
      inherited
        .filter((event) =>
          ['migration-build', 'migration-ef', 'postgres-readiness'].includes(event.stage),
        )
        .some((event) => !event.confined),
    ).toBe(true);
  }, 45000);

  it('uses the caller selection and signal through readiness, fresh seed and awaited reconciliation', () => {
    const f = fixture();
    writePrivateFileSync(join(f.root, 'selected.env'), f.source);
    const result = execute(f, 'seed');
    expect(result.failure).toBe('');
    expect(result.events).toEqual([
      'compose-version',
      'stack-up',
      'postgres-ready',
      'migrate',
      'ready',
      'appseed',
      'realm-start',
      'realm-complete',
      'dispose',
    ]);
    expect(result.commands.slice(0, 5).map(({ command, args }) => ({ command, args }))).toEqual([
      { command: 'docker', args: ['compose', 'version'] },
      { command: 'docker', args: ['context', 'inspect'] },
      { command: 'docker', args: expect.arrayContaining(['config', '--format=json']) },
      { command: 'make', args: ['dev'] },
      { command: 'make', args: ['migrate'] },
    ]);
    expect(result.commands.slice(0, 5).map(({ timeout }) => timeout)).toEqual([
      5000, 5000, 15000, 600000, 300000,
    ]);
    expect(result.selectionIdentity).toBe(true);
    expect(result.signalIdentity).toBe(true);
    expect(result.identityFoundationRequested).toBe(true);
    expect(result.selectedDescription).toEqual({
      project: 'owned-seed',
      file: join(f.root, 'selected.env'),
      mode: 'dev',
    });
    expect(result.commands.every((command) => command.confined)).toBe(true);
    expect(readFileSync(join(f.root, 'selected.env'), 'utf8')).toBe(f.source);
  });

  it.each(['seed-failure', 'reconcile-failure'])(
    'halts the seed owner on %s and disposes its children',
    (scenario) => {
      const f = fixture();
      writePrivateFileSync(join(f.root, 'selected.env'), f.source);
      const result = execute(f, 'seed', scenario);
      expect(result.failure).toBe(scenario === 'seed-failure' ? 'seed refusal' : 'realm refusal');
      expect(result.events).toEqual(
        scenario === 'seed-failure'
          ? [
              'compose-version',
              'stack-up',
              'postgres-ready',
              'migrate',
              'ready',
              'appseed',
              'dispose',
            ]
          : [
              'compose-version',
              'stack-up',
              'postgres-ready',
              'migrate',
              'ready',
              'appseed',
              'realm-start',
              'dispose',
            ],
      );
    },
  );

  it('joins a cancelled reconciliation before disposing the seed process owner', () => {
    const f = fixture();
    writePrivateFileSync(join(f.root, 'selected.env'), f.source);
    const result = execute(f, 'seed', 'cancel');
    expect(result.failure).toBe('realm: preflight/cancelled');
    expect(result.events).toEqual([
      'compose-version',
      'stack-up',
      'postgres-ready',
      'migrate',
      'ready',
      'appseed',
      'realm-start',
      'realm-cancel',
      'realm-joined',
      'dispose',
    ]);
  });

  it('awaits reconciliation after app seed and before CI stops Keycloak or launches API/web', () => {
    const f = fixture();
    Object.assign(f.env, {
      HTTP_PROXY: 'http://upper.fixture.invalid',
      http_proxy: 'http://lower.fixture.invalid',
      NUGET_PACKAGES: join(f.root, 'nuget-cache'),
      DOCKER_CONFIG: join(f.root, 'docker-config'),
      DOCKER_CONTEXT: 'owned-fixture-context',
      DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER: '0',
      MSBUILDDISABLENODEREUSE: '0',
    });
    const result = execute(f, 'demo');
    expect(result.failure).toBe('renderer boundary');
    expect(result.events.filter((event) => event !== 'dispose')).toEqual([
      'postgres-ready',
      'ready',
      'appseed',
      'realm-start',
      'realm-complete',
      'stop-keycloak',
      'renderer',
    ]);
    expect(result.events.filter((event) => event === 'dispose')).toHaveLength(2);
    expect(result.selectionIdentity).toBe(true);
    expect(result.signalIdentity).toBe(true);
    expect(result.selectedDescription).toMatchObject({ file: join(f.root, '.env'), mode: 'e2e' });
    expect(result.selectedDescription!.project).toMatch(/^learnstack-demo-[a-f0-9]+$/);
    expect(result.commands.every((command) => command.confined)).toBe(true);
    expect(result.commands.every((command) => command.prerequisitesPreserved)).toBe(true);
    expect(result.commands.every((command) => command.buildControls)).toBe(true);
    expect(result.commands.find(({ label }) => label === 'Backend restore')).toMatchObject({
      command: 'dotnet',
      args: ['restore', 'LearnStack.slnx', '--disable-build-servers'],
    });
    expect(result.commands.find(({ label }) => label === 'Seeder build')).toMatchObject({
      command: 'dotnet',
      args: [
        'build',
        'src/LearnStack.Tools.Seeder',
        '--configuration',
        'Release',
        '--no-restore',
        '--nologo',
        '--disable-build-servers',
      ],
    });
    expect(result.commands.find(({ label }) => label === 'Required docker')).toMatchObject({
      command: 'docker',
      args: ['compose', 'version'],
      prerequisitesPreserved: true,
    });
    expect(result.commands.find(({ label }) => label === 'Locked frontend restore')).toMatchObject({
      command: process.execPath,
      args: [join(f.root, 'frontend/scripts/install-frontend.mjs')],
    });
    expect(
      result.commands.find(({ label }) => label === 'Production renderer build'),
    ).toMatchObject({
      command: process.execPath,
      args: ['qualified-manager.cjs', '--filter', '@learnstack/web', 'build'],
    });
    expect(result.migrationSelection).toBe(true);
    expect(result.identityFoundationRequested).toBe(true);
    expect(existsSync(join(f.root, '.env'))).toBe(false);
  });

  it.each(['seed-failure', 'reconcile-failure'])(
    'halts the CI demo before stop/start on %s',
    (scenario) => {
      const f = fixture();
      const result = execute(f, 'demo', scenario);
      expect(result.failure).toBe(scenario === 'seed-failure' ? 'seed refusal' : 'realm refusal');
      expect(result.events).not.toContain('stop-keycloak');
      expect(result.events).not.toContain('renderer');
      expect(result.events).not.toContain('daemon');
      expect(result.events).not.toContain('realm-complete');
      if (scenario === 'seed-failure') expect(result.events).not.toContain('realm-start');
      expect(existsSync(join(f.root, '.env'))).toBe(false);
    },
  );

  it.each(['local', 'remote'])(
    'checks the selected Docker environment when the private file removes an ambient context and the default is %s',
    (endpoint) => {
      const f = fixture();
      Object.assign(f.env, { DOCKER_CONTEXT: 'owned-fixture-context' });
      writeFileSync(
        join(f.root, '.env.example'),
        f.template + 'DOCKER_CONTEXT=owned-fixture-context\n',
      );
      const result = execute(f, 'demo', `selected-${endpoint}-context`);
      const inspections = result.commands.filter(
        ({ command, args }) => command === 'docker' && args[0] === 'context',
      );
      expect(inspections.map(({ dockerContext }) => dockerContext)).toEqual([
        'owned-fixture-context',
        null,
      ]);
      const selectedCommands = result.commands.filter(({ args }) =>
        args.includes('--project-name'),
      );
      if (endpoint === 'remote') {
        expect(result.failure).toBe('realm: preflight/configuration');
        expect(selectedCommands).toEqual([]);
        expect(result.events).toEqual(['dispose']);
      } else {
        expect(result.failure).toBe('renderer boundary');
        expect(selectedCommands.some(({ args }) => args.includes('up'))).toBe(true);
        expect(selectedCommands.every(({ dockerContext }) => dockerContext === null)).toBe(true);
        expect(result.commands.indexOf(inspections[1]!)).toBeLessThan(
          result.commands.indexOf(selectedCommands[0]!),
        );
      }
      expect(existsSync(join(f.root, '.env'))).toBe(false);
    },
  );
});

describe('private configuration refuses launch before commands', () => {
  it('generates independent witness keys and confines each to the selected deployment', () => {
    const template = readFileSync(new URL('../../../../../.env.example', import.meta.url), 'utf8');
    const source = developmentEnvironment(template);
    const values = parseLocalEnvironment(source);
    const key = values.DataExport__AuditWitnessKey!;
    expect(validAuditWitnessKey(key)).toBe(true);
    const next = parseEnv(developmentEnvironment(template)).DataExport__AuditWitnessKey!;
    expect(Buffer.compare(Buffer.from(key), Buffer.from(next))).not.toBe(0);
    expect(
      Buffer.from(key, 'base64').equals(
        Buffer.from(values.AccountRemoval__ClientSecret!, 'base64url'),
      ),
    ).toBe(false);
    expectSamePrivateValue(
      auditWitnessEnvironment(source, values, {}).DataExport__AuditWitnessKey,
      key,
    );
    expect(() => developmentEnvironment(source)).toThrow();
    expect(() => auditWitnessEnvironment(template, parseEnv(template), {})).toThrow();
    expect(() =>
      auditWitnessEnvironment(source + '\nexport DataExport__AuditWitnessKey=' + key, values, {}),
    ).toThrow();
    expect(validAuditWitnessKey(key.slice(0, -2) + 'B=')).toBe(false);
    expect(validAuditWitnessKey(Buffer.alloc(33).toString('base64'))).toBe(false);
    expect(developmentSeederRuntimeEnvironment(values, values)).not.toHaveProperty(
      'DataExport__AuditWitnessKey',
    );
  });

  it.each([
    'missing',
    'invalid',
    'ambient conflict',
    'active reuse',
    'retained reuse',
    'ambient ring reuse',
  ])(
    'rejects witness %s before local demo or seed performs any command or file preparation',
    (kind) => {
      const f = fixture();
      const key = f.values.DataExport__AuditWitnessKey!;
      let source = f.source;
      if (kind === 'missing') source = source.replace(`DataExport__AuditWitnessKey=${key}\n`, '');
      if (kind === 'invalid') source = source.replace(key, key.slice(0, -1));
      if (kind === 'ambient conflict')
        Object.assign(f.env, { DataExport__AuditWitnessKey: randomBytes(32).toString('base64') });
      if (kind.endsWith('reuse')) {
        const ring = JSON.stringify({
          active: 'current',
          keys: {
            current: kind === 'active reuse' ? key : randomBytes(32).toString('base64'),
            old: kind === 'active reuse' ? randomBytes(32).toString('base64') : ' ' + key,
          },
        });
        if (kind === 'ambient ring reuse') Object.assign(f.env, { DataExport__KeyRing: ring });
        else source += `DataExport__KeyRing='${ring}'\n`;
      }
      // Even the role parser must wait for custody preflight.
      writeFileSync(join(f.root, 'bin/awk'), '#!/bin/sh\ntouch actions\nexit 17\n', {
        mode: 0o700,
      });
      for (const subject of ['seed', 'demo'] as const) {
        const file = join(f.root, subject === 'seed' ? 'selected.env' : '.env');
        writePrivateFileSync(file, source);
        const result = execute(f, subject, 'preflight', 'local', true);
        expect(result.exitCode).toBe(1);
        expect(result.commands).toEqual([]);
        expect(existsSync(join(f.root, 'actions'))).toBe(false);
        expect(existsSync(join(f.root, '.data'))).toBe(false);
        expectSamePrivateValue(readFileSync(file, 'utf8'), source);
      }
    },
  );

  it.each(['web witness', 'ambient witness', 'invalid ring'])(
    'refuses a fresh local demo with %s before creating the root environment or running setup',
    (kind) => {
      const f = fixture();
      const key = randomBytes(32).toString('base64');
      if (kind === 'web witness')
        writePrivateFileSync(
          join(f.root, 'frontend/apps/web/.env.local'),
          `DataExport__AuditWitnessKey=${key}\n`,
        );
      if (kind === 'ambient witness') Object.assign(f.env, { DataExport__AuditWitnessKey: key });
      if (kind === 'invalid ring') Object.assign(f.env, { DataExport__KeyRing: '{}' });
      const result = execute(f, 'demo', 'preflight', 'local', true);
      expect(result.exitCode).toBe(1);
      expect(result.commands).toEqual([]);
      expect(existsSync(join(f.root, '.data'))).toBe(false);
      expect(existsSync(join(f.root, '.env'))).toBe(false);
    },
  );

  it.each(['witness conflict', 'retained reuse'])(
    'rejects a web projection with %s before demo preparation',
    (kind) => {
      const f = fixture();
      const file = join(f.root, '.env');
      writePrivateFileSync(file, f.source);
      const ring = JSON.stringify({
        active: 'current',
        keys: {
          current: randomBytes(32).toString('base64'),
          old: f.values.DataExport__AuditWitnessKey,
        },
      });
      writePrivateFileSync(
        join(f.root, 'frontend/apps/web/.env.local'),
        kind === 'witness conflict'
          ? `DataExport__AuditWitnessKey=${randomBytes(32).toString('base64')}\n`
          : `DataExport__KeyRing='${ring}'\n`,
      );
      const result = execute(f, 'demo', 'preflight', 'local', true);
      expect(result.exitCode).toBe(1);
      expect(result.commands).toEqual([]);
      expect(existsSync(join(f.root, '.data'))).toBe(false);
      expectSamePrivateValue(readFileSync(file, 'utf8'), f.source);
    },
  );

  it.each(['retained reuse', 'witness conflict', 'fresh witness conflict'])(
    'refuses a local API projection with %s before make seed runs any setup command or writes',
    (kind) => {
      const f = fixture();
      const file = join(f.root, '.env');
      const web = join(f.root, 'frontend/apps/web/.env.local');
      const ring = JSON.stringify({
        active: 'current',
        keys: {
          current: randomBytes(32).toString('base64'),
          old: f.values.DataExport__AuditWitnessKey,
        },
      });
      const projection =
        kind === 'retained reuse'
          ? `DataExport__KeyRing='${ring}'\n`
          : `DataExport__AuditWitnessKey=${randomBytes(32).toString('base64')}\n`;
      if (kind !== 'fresh witness conflict') writePrivateFileSync(file, f.source);
      writePrivateFileSync(web, projection);
      writeFileSync(
        join(f.root, 'Makefile'),
        readFileSync(new URL('../../../../../Makefile', import.meta.url)),
      );
      writeFileSync(join(f.root, 'bin/awk'), '#!/bin/sh\ntouch actions\nexit 17\n', {
        mode: 0o700,
      });
      const result = spawnSync('make', ['seed'], {
        cwd: f.root,
        env: f.env,
        encoding: 'utf8',
        timeout: 5000,
      });
      expect(result.error).toBeUndefined();
      expect(result.status).not.toBe(0);
      expect(result.stderr).toContain('realm: preflight/configuration');
      for (const value of [...f.canaries, projection, ring])
        expect(result.stdout + result.stderr).not.toContain(value);
      expect(existsSync(join(f.root, 'actions'))).toBe(false);
      expect(existsSync(join(f.root, '.data'))).toBe(false);
      if (kind === 'fresh witness conflict') expect(existsSync(file)).toBe(false);
      else expectSamePrivateValue(readFileSync(file, 'utf8'), f.source);
      expectSamePrivateValue(readFileSync(web, 'utf8'), projection);
    },
    10_000,
  );

  it.each(
    [
      'missing',
      'short',
      'whitespace',
      'oversized',
      'duplicate',
      'alias',
      'web reuse',
      'admin reuse',
      'ambient mismatch',
    ].flatMap((kind) => ['seed', 'demo-local', 'demo-ci'].map((entry) => ({ kind, entry }))),
  )(
    'refuses reader secret $kind at the actual $entry CLI before stack/migration/seed work',
    ({ kind, entry }) => {
      const f = fixture();
      // Copy the committed example only; the operator's private configuration is never read.
      const template = readFileSync(
        new URL('../../../../../.env.example', import.meta.url),
        'utf8',
      );
      let source = entry === 'demo-ci' ? template : developmentEnvironment(template);
      const values = parseEnv(source);
      const key = 'IdentityEvents__ClientSecret';
      const assignment = `${key}=${values[key]}\n`;
      if (kind === 'missing') source = source.replace(assignment, '');
      if (kind === 'short') source = source.replace(assignment, `${key}=short\n`);
      if (kind === 'whitespace')
        source = source.replace(assignment, `${key}="${' '.repeat(16)}"\n`);
      if (kind === 'oversized') source = source.replace(assignment, `${key}=${'x'.repeat(4097)}\n`);
      if (kind === 'duplicate') source += assignment;
      if (kind === 'alias') source = source.replace(assignment, `export ${assignment}`);
      if (kind === 'web reuse')
        source = source.replace(assignment, `${key}=${values.KEYCLOAK_WEB_CLIENT_SECRET}\n`);
      if (kind === 'admin reuse')
        source = source.replace(assignment, `${key}=${values.KEYCLOAK_ADMIN_PASSWORD}\n`);
      if (kind === 'ambient mismatch')
        Object.assign(f.env, { [key]: randomBytes(24).toString('hex') });
      const file = join(
        f.root,
        entry === 'seed' ? 'selected.env' : entry === 'demo-ci' ? '.env.example' : '.env',
      );
      writePrivateFileSync(file, source);
      const result = execute(
        f,
        entry === 'seed' ? 'seed' : 'demo',
        entry === 'demo-ci' ? 'ci-preflight' : 'preflight',
        entry === 'demo-ci' ? 'ci' : 'local',
        true,
      );
      expect(result.exitCode).toBe(1);
      expect(result.notice).toBe('realm: preflight/configuration');
      for (const event of [
        'stack-up',
        'postgres-ready',
        'migrate',
        'appseed',
        'realm-start',
        'daemon',
      ])
        expect(result.events).not.toContain(event);
      expect(
        result.commands.some(
          ({ args }) => args.includes('--project-name') || args.includes('migrate'),
        ),
      ).toBe(false);
      if (entry !== 'demo-ci') expect(result.commands).toEqual([]);
      expect(existsSync(join(f.root, 'actions'))).toBe(false);
      expect(readFileSync(file, 'utf8')).toBe(source);
      if (entry === 'demo-ci') expect(existsSync(join(f.root, '.env'))).toBe(false);
      if (entry === 'seed') {
        for (const args of [[], ['--validate-config']]) {
          const shell = spawnSync('bash', [join(f.root, 'scripts/seed.sh'), ...args], {
            cwd: f.root,
            env: { ...f.env, LEARNSTACK_COMPOSE_ENV_FILE: file },
            encoding: 'utf8',
            timeout: 5000,
          });
          expect(shell.error).toBeUndefined();
          expect(shell.status).toBe(1);
          expect(shell.signal).toBeNull();
          expect(shell.stdout).toBe('');
          expect(shell.stderr).toBe('realm: preflight/configuration\n');
          expect(existsSync(join(f.root, 'actions'))).toBe(false);
          expect(readFileSync(file, 'utf8')).toBe(source);
        }
      }
    },
    10_000,
  );

  for (const [label, auxiliary] of [
    [
      'both empty',
      'ConnectionStrings__IdentityAuthorization=\nConnectionStrings__AuthorizationEvidence=\n',
    ],
    ['authorization empty', 'ConnectionStrings__IdentityAuthorization=\n'],
    ['evidence empty', 'ConnectionStrings__AuthorizationEvidence=\n'],
    ['authorization only', 'ConnectionStrings__IdentityAuthorization=private-pair-canary\n'],
    ['evidence only', 'ConnectionStrings__AuthorizationEvidence=private-pair-canary\n'],
  ]) {
    it.each(['seed', 'demo-local', 'demo-ci'] as const)(
      `refuses ${label} auxiliary sources before %s starts or migrates a stack`,
      (entry) => {
        const f = fixture();
        f.source += auxiliary;
        writePrivateFileSync(join(f.root, '.env.example'), f.template + auxiliary);
        if (entry === 'seed') writePrivateFileSync(join(f.root, 'selected.env'), f.source);
        const result = execute(
          f,
          entry === 'seed' ? 'seed' : 'demo',
          'success',
          entry === 'demo-local' ? 'local' : 'ci',
        );
        expect(result.failure).toBe('Local demo database configuration is invalid');
        for (const event of ['stack-up', 'migrate', 'appseed', 'realm-start', 'daemon'])
          expect(result.events).not.toContain(event);
        expect(
          result.commands.some(({ args }) => args.includes('up') || args.includes('migrate')),
        ).toBe(false);
        expect(JSON.stringify(result)).not.toContain('private-pair-canary');
      },
    );
  }

  it.each(['seed', 'demo'] as const)(
    'refuses a shared private file before %s commands without repairing it',
    (subject) => {
      const f = fixture();
      const file = join(f.root, subject === 'seed' ? 'selected.env' : '.env');
      writePrivateFileSync(file, f.source);
      chmodSync(file, 0o644);
      const result = execute(f, subject, 'preflight');
      expect(result.failure).toBe('realm: preflight/private_file');
      expect(result.commands).toEqual([]);
      expect(readFileSync(file, 'utf8')).toBe(f.source);
    },
  );

  it.each(['seed', 'demo'] as const)(
    'refuses a remote Docker context before %s starts or migrates a stack',
    (subject) => {
      const f = fixture();
      if (subject === 'seed') writePrivateFileSync(join(f.root, 'selected.env'), f.source);
      const result = execute(f, subject, 'remote-context');
      expect(result.failure).toBe('realm: preflight/configuration');
      expect(
        result.commands
          .filter(({ command }) =>
            ['make', 'dotnet', 'pnpm', 'node', process.execPath].includes(command),
          )
          .every(({ args }) => args.includes('--version')),
      ).toBe(true);
      expect(
        result.commands.some(({ label }) => /startup|migrations|seed convergence/i.test(label)),
      ).toBe(false);
      expect(result.events).not.toContain('stack-up');
      expect(result.events).not.toContain('migrate');
      expect(result.events).not.toContain('appseed');
    },
  );

  const keys = [
    'KEYCLOAK_ADMIN',
    'KEYCLOAK_ADMIN_PASSWORD',
    'KEYCLOAK_WEB_CLIENT_SECRET',
    'KEYCLOAK_FEDERATION_ADMIN_SECRET',
    'KEYCLOAK_ACCOUNT_REMOVAL_SECRET',
  ];
  it('checks the selected Docker environment without reintroducing an inherited HOME', () => {
    const f = fixture();
    writePrivateFileSync(join(f.root, 'selected.env'), f.source + `HOME=${f.env.HOME}\n`);
    const result = execute(f, 'seed', 'selected-remote-home');
    expect(result.failure).toBe('realm: preflight/configuration');
    const inspection = result.commands.find(
      ({ command, args }) => command === 'docker' && args[0] === 'context',
    );
    expect(inspection?.dockerHome).toBeNull();
    expect(result.events).not.toContain('stack-up');
    expect(result.events).not.toContain('migrate');
    expect(result.events).not.toContain('appseed');
  });

  it.each(
    ['Migration', 'Default'].flatMap((suffix) =>
      ['missing', 'ambient mismatch'].map((kind) => ({ suffix, kind })),
    ),
  )('refuses owner $suffix $kind before preparation or readiness', ({ suffix, kind }) => {
    const f = fixture();
    const key = `ConnectionStrings__${suffix}`;
    let source = f.source;
    if (kind === 'missing') source = source.replace(`${key}=${f.values[key]}\n`, '');
    else Object.assign(f.env, { [key]: randomBytes(20).toString('hex') });
    writePrivateFileSync(join(f.root, 'selected.env'), source);
    const result = execute(f, 'seed');
    expect(result.failure).toBe('realm: preflight/configuration');
    expect(result.commands).toEqual([]);
    expect(result.events).toEqual([]);
  });

  it('keeps private owner preflight ahead of database disagreement and every command', () => {
    const f = fixture();
    writePrivateFileSync(
      join(f.root, 'selected.env'),
      f.source.replace(`KEYCLOAK_WEB_CLIENT_SECRET=${f.values.KEYCLOAK_WEB_CLIENT_SECRET}\n`, ''),
    );
    Object.assign(f.env, { ConnectionStrings__Migration: randomBytes(20).toString('hex') });
    const result = execute(f, 'seed');
    expect(result.failure).toBe('realm: preflight/missing_web_secret');
    expect(result.commands).toEqual([]);
    expect(result.events).toEqual([]);
  });

  it('keeps the fixed application-role refusal ahead of private configuration preflight', () => {
    const f = fixture();
    const source = f.source
      .replace('Username=learnstack_app', 'Username=learnstack_platform')
      .replace(`KEYCLOAK_WEB_CLIENT_SECRET=${f.values.KEYCLOAK_WEB_CLIENT_SECRET}\n`, '');
    writePrivateFileSync(join(f.root, '.env'), source);
    for (const args of [['--validate-config'], []]) {
      const execution = spawnSync('bash', [join(f.root, 'scripts/seed.sh'), ...args], {
        cwd: f.root,
        env: f.env,
        encoding: 'utf8',
        timeout: 5000,
      });
      expect(execution.status).not.toBe(0);
      expect(execution.stderr).toBe(
        'seed: ConnectionStrings__Default must name learnstack_app; credentials were not used.\n',
      );
      expect(existsSync(join(f.root, 'actions'))).toBe(false);
      expect(readFileSync(join(f.root, '.env'), 'utf8')).toBe(source);
    }
  }, 10_000);

  it('validates the generated CI private environment before selected-stack commands', () => {
    const f = fixture();
    writeFileSync(
      join(f.root, '.env.example'),
      f.template.replace(`KEYCLOAK_WEB_CLIENT_SECRET=${f.values.KEYCLOAK_WEB_CLIENT_SECRET}\n`, ''),
    );
    const result = execute(f, 'demo', 'ci-preflight');
    expect(result.failure).toBe('realm: preflight/missing_web_secret');
    expect(result.commands.some((command) => command.args.includes('--project-name'))).toBe(false);
    expect(result.events).toEqual(['dispose']);
    expect(existsSync(join(f.root, '.env'))).toBe(false);
  });

  it.each(
    keys.flatMap((key) =>
      ['missing', 'duplicate', 'alias', 'ambient mismatch'].map((kind) => ({ key, kind })),
    ),
  )(
    'refuses $key $kind in shell validation, normal seed and local demo without rewriting or leaking it',
    ({ key, kind }) => {
      const f = fixture();
      let source = f.source;
      const assignment = `${key}=${f.values[key]}\n`;
      if (kind === 'missing') source = source.replace(assignment, '');
      if (kind === 'duplicate') source += assignment;
      if (kind === 'alias') source = source.replace(assignment, `export ${assignment}`);
      if (kind === 'ambient mismatch')
        Object.assign(f.env, { [key]: randomBytes(20).toString('hex') });
      writePrivateFileSync(join(f.root, '.env'), source);
      for (const args of [['--validate-config'], []]) {
        const execution = spawnSync('bash', [join(f.root, 'scripts/seed.sh'), ...args], {
          cwd: f.root,
          env: f.env,
          encoding: 'utf8',
          timeout: 5000,
        });
        expect(execution.error).toBeUndefined();
        expect(execution.status).not.toBe(0);
        expect(execution.stderr).toContain('realm: preflight/');
        expect(existsSync(join(f.root, 'actions'))).toBe(false);
        expect(readFileSync(join(f.root, '.env'), 'utf8')).toBe(source);
        for (const canary of f.canaries) {
          expect(execution.stdout).not.toContain(canary);
          expect(execution.stderr).not.toContain(canary);
        }
      }
      const result = execute(f, 'demo', 'preflight');
      expect(result.failure).toMatch(
        /^realm: preflight\/(?:configuration|missing_web_secret|missing_federation_secret|missing_account_removal_secret)$/,
      );
      expect(result.commands).toEqual([]);
      expect(readFileSync(join(f.root, '.env'), 'utf8')).toBe(source);
    },
    10_000,
  );

  it.each(['Federation__ClientSecret', 'AccountRemoval__ClientSecret'])(
    'refuses a mismatched %s in validation, seed and local demo before stack startup',
    (key) => {
      const f = fixture();
      const mismatch = randomBytes(24).toString('hex');
      f.canaries.push(mismatch);
      const source = f.source.replace(`${key}=${f.values[key]}`, `${key}=${mismatch}`);
      for (const subject of ['seed', 'demo'] as const) {
        const file = join(f.root, subject === 'seed' ? 'selected.env' : '.env');
        writePrivateFileSync(file, source);
        const result = execute(f, subject, 'preflight', 'local', true);
        expect(result.exitCode).toBe(1);
        expect(result.notice).toBe('realm: preflight/configuration');
        expect(result.commands).toEqual([]);
        expectSamePrivateValue(readFileSync(file, 'utf8'), source);
      }
      const validation = spawnSync('bash', ['scripts/seed.sh', '--validate-config'], {
        cwd: f.root,
        env: f.env,
        encoding: 'utf8',
        timeout: 5000,
      });
      expect(validation.status).toBe(1);
      expect(validation.stdout).toBe('');
      expect(validation.stderr).toBe('realm: preflight/configuration\n');
      expect(existsSync(join(f.root, 'actions'))).toBe(false);
      expect(existsSync(join(f.root, '.data'))).toBe(false);
    },
    15_000,
  );

  it.each(['seed', 'demo'] as const)(
    'refuses a changed effective Keycloak client credential before %s stack startup',
    (subject) => {
      const f = fixture();
      if (subject === 'seed') writePrivateFileSync(join(f.root, 'selected.env'), f.source);
      const result = execute(f, subject, 'realm-model-drift');
      expect(result.failure).toBe('realm: preflight/configuration');
      expect(result.commands.at(-1)?.args).toContain('config');
      expect(result.events).not.toContain('stack-up');
      expect(result.events).not.toContain('migrate');
    },
    15_000,
  );

  it('preserves the raw private file when paired API credentials contain malformed UTF-8', () => {
    const f = fixture();
    const path = join(f.root, '.env');
    const original = Buffer.from(f.source);
    const secret = f.values.AccountRemoval__ClientSecret!;
    for (const key of ['KEYCLOAK_ACCOUNT_REMOVAL_SECRET', 'AccountRemoval__ClientSecret']) {
      const offset = original.indexOf(key + '=' + secret);
      expect(offset).toBeGreaterThanOrEqual(0);
      original[offset + key.length + 1] = 0xff;
    }
    writeFileSync(path, original, { mode: 0o600 });
    const result = execute(f, 'demo', 'preflight');
    expect(result.failure).toBe('realm: preflight/configuration');
    expect(result.commands).toEqual([]);
    expect(readFileSync(path).equals(original)).toBe(true);
  }, 15_000);

  it.each(['DataExport__KeyRing', 'InvitationEmail__KeyRing'])(
    'refuses an existing file without %s before local demo work',
    (name) => {
      const f = fixture();
      const source = f.source.replace(name + '=' + f.values[name] + '\n', '');
      const file = join(f.root, '.env');
      writePrivateFileSync(file, source);
      const result = execute(f, 'demo', 'preflight');
      expect(result.failure).toBe('Local demo database configuration is invalid');
      expect(result.commands).toEqual([]);
      expectSamePrivateValue(readFileSync(file, 'utf8'), source);
    },
    15_000,
  );

  it('rejects matching 257-byte API credentials before private file preparation', () => {
    const f = fixture();
    const value = 'é'.repeat(128) + 'x';
    f.canaries.push(value);
    const source = f.source.replaceAll(f.values.AccountRemoval__ClientSecret!, value);
    writePrivateFileSync(join(f.root, '.env'), source);
    const result = execute(f, 'demo', 'preflight');
    expect(result.failure).toBe('realm: preflight/configuration');
    expect(result.commands).toEqual([]);
    expect(existsSync(join(f.root, '.data'))).toBe(false);
    expectSamePrivateValue(readFileSync(join(f.root, '.env'), 'utf8'), source);
  }, 15_000);

  it.each(['comment', 'duplicate', 'projection', 'ambient', 'import reuse'])(
    'checks %s disagreement before local preparation and offline validation',
    (kind) => {
      const f = fixture();
      const key = 'AccountRemoval__ClientSecret';
      const entry = key + '=' + f.values[key];
      const other = randomBytes(24).toString('hex');
      f.canaries.push(other);
      let source = f.source;
      if (kind === 'comment') source = source.replace(entry, entry + ' # comment');
      if (kind === 'duplicate') source = key + '=' + other + '\n' + source;
      if (kind === 'projection')
        writePrivateFileSync(join(f.root, 'frontend/apps/web/.env.local'), key + '=' + other);
      if (kind === 'ambient') Object.assign(f.env, { [key]: other });
      if (kind === 'import reuse')
        source = source.replaceAll(f.values[key]!, f.values.KEYCLOAK_HUB_DEMO_PASSWORD!);
      writePrivateFileSync(join(f.root, '.env'), source);
      const result = execute(f, 'demo', 'preflight');
      expect(result.failure).toBe('realm: preflight/configuration');
      expect(result.commands).toEqual([]);
      const validation = spawnSync('bash', ['scripts/seed.sh', '--validate-config'], {
        cwd: f.root,
        env: f.env,
        encoding: 'utf8',
        timeout: 5000,
      });
      expect(validation.status).toBe(1);
      expect(validation.stdout).toBe('');
      expect(validation.stderr).toBe('realm: preflight/configuration\n');
      expect(existsSync(join(f.root, '.data'))).toBe(false);
      expectSamePrivateValue(readFileSync(join(f.root, '.env'), 'utf8'), source);
    },
    15_000,
  );

  it('checks generated realm credentials before cold seed or demo writes a private file', () => {
    const f = fixture();
    const template = join(f.root, '.env.example');
    const target = join(f.root, '.env');
    const mismatch = randomBytes(24).toString('hex');
    f.canaries.push(mismatch);
    writePrivateFileSync(
      template,
      f.template.replace(
        `Federation__ClientSecret=${f.values.Federation__ClientSecret}`,
        `Federation__ClientSecret=${mismatch}`,
      ),
    );
    writeFileSync(
      join(f.root, 'Makefile'),
      readFileSync(new URL('../../../../../Makefile', import.meta.url)),
    );
    const validate = () =>
      spawnSync('make', ['seed-config'], {
        cwd: f.root,
        env: f.env,
        encoding: 'utf8',
        timeout: 5000,
      });
    const refused = validate();
    expect(refused.status).not.toBe(0);
    expect(refused.stderr).toContain('realm: preflight/configuration');
    for (const canary of f.canaries) expect(refused.stdout + refused.stderr).not.toContain(canary);
    expect(existsSync(target)).toBe(false);
    for (const mode of ['local', 'ci'] as const) {
      const result = execute(f, 'demo', 'preflight', mode, true);
      expect(result.exitCode).toBe(1);
      expect(result.notice).toBe('realm: preflight/configuration');
      if (mode === 'local') expect(result.commands).toEqual([]);
      expect(result.commands.some(({ args }) => args.includes('--project-name'))).toBe(false);
      expect(existsSync(target)).toBe(false);
    }
    writePrivateFileSync(template, f.template);
    expect(validate().status).toBe(0);
    const generated = parseEnv(readFileSync(target, 'utf8'));
    expect(Boolean(generated.KEYCLOAK_ACCOUNT_REMOVAL_SECRET)).toBe(true);
    expectSamePrivateValue(
      generated.KEYCLOAK_ACCOUNT_REMOVAL_SECRET!,
      generated.AccountRemoval__ClientSecret!,
    );
    expect(existsSync(join(f.root, 'actions'))).toBe(false);
  }, 15_000);

  it('rechecks the competing private file before local demo preparation', () => {
    const f = fixture();
    const mismatch = randomBytes(24).toString('hex');
    f.canaries.push(mismatch);
    const competing = f.source.replace(
      `AccountRemoval__ClientSecret=${f.values.AccountRemoval__ClientSecret}`,
      `AccountRemoval__ClientSecret=${mismatch}`,
    );
    writePrivateFileSync(join(f.root, 'competing.env'), competing);
    const result = execute(f, 'demo', 'preflight', 'local', true);
    expect(result.exitCode).toBe(1);
    expect(result.notice).toBe('realm: preflight/configuration');
    expect(result.commands.at(-1)?.label).toBe('Seed-derived manifest');
    expectSamePrivateValue(readFileSync(join(f.root, '.env'), 'utf8'), competing);
    expect(existsSync(join(f.root, '.data/demo.lock'))).toBe(false);
  }, 15_000);

  it('keeps the seed CLI closed and validates configuration without starting work', () => {
    const f = fixture();
    writePrivateFileSync(join(f.root, '.env'), f.source);
    for (const args of [
      ['--validate-config'],
      ['--identity-manifest'],
      ['--validate-config', 'extra'],
    ]) {
      const execution = spawnSync(process.execPath, [join(f.root, 'scripts/seed.mjs'), ...args], {
        cwd: f.root,
        env: f.env,
        encoding: 'utf8',
        timeout: 5000,
      });
      expect(execution.error).toBeUndefined();
      if (args.length === 1 && args[0] === '--validate-config') expect(execution.status).toBe(0);
      else expect(execution.status).not.toBe(0);
      expect(existsSync(join(f.root, 'actions'))).toBe(false);
      expect(readFileSync(join(f.root, '.env'), 'utf8')).toBe(f.source);
    }
  }, 10_000);

  it('emits only fixed realm diagnostics and the bounded missing-key instruction', () => {
    const f = fixture();
    const execution = spawnSync(
      process.execPath,
      [
        '--input-type=module',
        '-e',
        `
        import { RealmError } from './scripts/development-realm-errors.mjs';
        import { demoFailureMessage } from './scripts/demo.mjs';
        process.stdout.write(JSON.stringify([
          demoFailureMessage(new RealmError('apply', 'status')),
          demoFailureMessage(new RealmError('preflight', 'missing_web_secret')),
        ]));
      `,
      ],
      { cwd: f.root, env: f.env, encoding: 'utf8', timeout: 5000 },
    );
    expect(execution.status, execution.stderr).toBe(0);
    const [ordinary, missing] = JSON.parse(execution.stdout) as [string, string];
    expect(ordinary).toBe('realm: apply/status');
    expect(missing).toContain('realm: preflight/missing_web_secret');
    expect(missing).toContain('add KEYCLOAK_WEB_CLIENT_SECRET explicitly');
    expect(missing).toContain('infra/keycloak/README.md');
    expect(
      demoFailureMessage(new Error('realm: preflight/missing_web_secret injected-private-value')),
    ).not.toContain('injected-private-value');
  }, 10_000);
});

const preparationNotice =
  'realm: profile metadata may already be durable; inspect current realm state before an explicit rerun; see infra/keycloak/README.md';

describe('closed preparation progress at the seed and demo entry owners', () => {
  it.each(
    [true, false].flatMap((prepared) =>
      ['failure', 'success'].map((outcome) => ({ prepared, outcome })),
    ),
  )(
    'prints a closed seed CLI cleanup notice for $outcome progress=$prepared',
    ({ prepared, outcome }) => {
      const f = fixture();
      writePrivateFileSync(join(f.root, 'selected.env'), f.source);
      const result = execute(
        f,
        'seed',
        `progress-${prepared ? 'prepared' : 'plain'}-${outcome}-cleanup`,
        'ci',
        true,
      );
      expect(result.exitCode).toBe(1);
      expect(result.notice).toBe(
        prepared
          ? `realm: cleanup/cleanup\n${preparationNotice}`
          : 'seed: setup or convergence failed; verify configuration and migrations.',
      );
      expect(result.events).toContain('realm-start');
      expect(result.events.includes('realm-complete')).toBe(outcome === 'success');
      expect(result.events.at(-1)).toBe('dispose');
    },
  );

  it.each([true, false])(
    'prints a closed seed CLI cancellation notice for progress=%s',
    (prepared) => {
      const f = fixture();
      writePrivateFileSync(join(f.root, 'selected.env'), f.source);
      const result = execute(
        f,
        'seed',
        `progress-${prepared ? 'prepared' : 'plain'}-cancel`,
        'ci',
        true,
      );
      expect(result.exitCode).toBe(130);
      expect(result.notice).toBe(
        prepared ? `realm: prepare/cancelled\n${preparationNotice}` : 'realm: preflight/cancelled',
      );
      expect(result.events.slice(-3)).toEqual(['realm-cancel', 'realm-joined', 'dispose']);
    },
  );

  it.each(
    [true, false].flatMap((prepared) =>
      ['failure', 'success'].map((outcome) => ({ prepared, outcome })),
    ),
  )(
    'preserves seed $outcome progress=$prepared when its own process cleanup fails',
    ({ prepared, outcome }) => {
      const f = fixture();
      writePrivateFileSync(join(f.root, 'selected.env'), f.source);
      const result = execute(
        f,
        'seed',
        `progress-${prepared ? 'prepared' : 'plain'}-${outcome}-cleanup`,
      );
      expect(result.failure).toBe(prepared ? 'realm: cleanup/cleanup' : 'cleanup refusal');
      expect(result.preparationDispatched).toBe(prepared);
      expect(result.notice).toBe(
        prepared
          ? `realm: cleanup/cleanup\n${preparationNotice}`
          : 'realm: preflight/configuration',
      );
      expect(result.events).toContain('realm-start');
      expect(result.events.includes('realm-complete')).toBe(outcome === 'success');
      expect(result.events.at(-1)).toBe('dispose');
      expect(readFileSync(join(f.root, 'selected.env'), 'utf8')).toBe(f.source);
    },
  );

  it.each([true, false])(
    'preserves demo failure progress=%s when setup cleanup fails',
    (prepared) => {
      const f = fixture();
      const result = execute(
        f,
        'demo',
        `progress-${prepared ? 'prepared' : 'plain'}-failure-cleanup`,
      );
      expect(result.preparationDispatched).toBe(prepared);
      expect(result.notice).toBe(
        prepared
          ? `realm: cleanup/cleanup\n${preparationNotice}`
          : 'demo: Cleanup could not be confirmed; owned private files retained failed (cleanup)',
      );
      expect(result.events).toContain('realm-start');
      expect(result.events).not.toContain('stop-keycloak');
      expect(result.events).not.toContain('renderer');
      expect(result.events).not.toContain('daemon');
      expect(existsSync(join(f.root, '.env'))).toBe(true);
      expect(existsSync(join(f.root, '.data/demo.lock'))).toBe(true);
    },
  );

  it.each(
    [true, false].flatMap((prepared) => [true, false].map((cleanup) => ({ prepared, cleanup }))),
  )(
    'keeps actual local demo CLI cancellation progress=$prepared cleanup-failure=$cleanup closed',
    ({ prepared, cleanup }) => {
      const f = fixture();
      const result = execute(
        f,
        'demo',
        `progress-${prepared ? 'prepared' : 'plain'}-cancel${cleanup ? '-cleanup' : ''}`,
        'local',
        true,
      );
      expect(result.exitCode).toBe(cleanup ? 1 : 130);
      expect(result.notice).toBe(
        cleanup
          ? prepared
            ? `realm: cleanup/cleanup\n${preparationNotice}`
            : 'demo: Cleanup could not be confirmed; owned private files retained failed (cleanup)'
          : prepared
            ? `demo: setup cancelled\nrealm: prepare/cancelled\n${preparationNotice}`
            : 'demo: setup cancelled',
      );
      expect(result.events.slice(-3)).toEqual(['realm-cancel', 'realm-joined', 'dispose']);
      expect(result.events).not.toContain('renderer');
      expect(result.events).not.toContain('daemon');
      expect(existsSync(join(f.root, '.data/demo.lock'))).toBe(cleanup);
      expect(existsSync(join(f.root, '.env'))).toBe(true);
    },
  );
});
