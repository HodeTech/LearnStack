import { randomBytes, X509Certificate, createPublicKey } from 'node:crypto';
import { lookup } from 'node:dns/promises';
import {
  existsSync,
  mkdirSync,
  mkdtempSync,
  readFileSync,
  rmSync,
  writeFileSync,
  unlinkSync,
} from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { getCACertificates } from 'node:tls';
import { setTimeout as pause } from 'node:timers/promises';
import { parseEnv } from 'node:util';
import { composeProcessEnvironment, composeSelection, readLocalWebProjection, repositoryRoot } from './compose.mjs';
import { developmentEnvironment, publishDevelopmentEnvironment, recoverDevelopmentEnvironment } from './development-env.mjs';
import { developmentBackchannelConfiguration, initializeKeycloakTrust, keycloakTrustDigestVariable } from './development-backchannel.mjs';
import {
  DemoCommandError,
  DemoProcesses,
  installDemoCancellation,
  DemoCleanupError,
  demoCleanupDetails,
} from './demo-process.mjs';
import { demoRequest, vacant } from './demo-http.mjs';
import { defaultServices, waitCompose } from './wait-compose.mjs';
import { publicDemoApiEnvironment, publicWebEnvironment, validAccountRemovalSecret } from './public-runtime.mjs';
import { apiCompletionObserver } from './demo-observation.mjs';
import { publicSeederEnvironment, developmentSeederRuntimeEnvironment, validateDemoDatabaseConfiguration, auditWitnessEnvironment } from './demo-database.mjs';
import { demoSource } from './demo-source.mjs';
import { RealmError, realmFailureNotice } from './development-realm-errors.mjs';
import { readRealmEnvironmentFile, realmCredentials, seedAuthorityEnvironment, validateLocalDockerContext, validateRealmModel } from './development-realm-owner.mjs';
import { reconcileDevelopmentRealm } from './reconcile-development-realm.mjs';
import { seedAdministrationOriginTenantIds, adoptSeedAdministrationOrigins } from './seed-admin-origins.mjs';
import { resolveQualifiedPnpm } from '../frontend/scripts/framework-installation.mjs';

const appRoot = join(repositoryRoot, 'frontend/apps/web');
const backendRoot = join(repositoryRoot, 'backend');
const seederDll = join(
  backendRoot,
  'src/LearnStack.Tools.Seeder/bin/Release/net10.0/LearnStack.Tools.Seeder.dll',
);

// The compiled ingress parser is unavailable until after restore and build.
// Check the private root and optional web projection before either can be changed.
function preflightLocalCredentials(source) {
  const webSource = readLocalWebProjection('.env');
  realmCredentials(source, process.env, webSource);
  const values = parseEnv(source);
  const key = 'AccountRemoval__ClientSecret';
  // realmCredentials already checked that all present counterparts agree.
  const accountRemoval = values[key] ?? parseEnv(webSource)[key] ?? process.env[key];
  if (accountRemoval !== undefined && !validAccountRemovalSecret(accountRemoval))
    throw new RealmError('preflight', 'configuration');
  auditWitnessEnvironment(source, values, process.env, webSource, { api: true });
}

class DemoSetupCancellation extends Error {
  constructor(error) {
    const notice = error instanceof RealmError && error.preparationDispatched === true
      ? '\n' + realmFailureNotice(error) : '';
    super('demo: setup cancelled' + notice);
  }
}

/** Only the owned host's structured lifetime event establishes listener readiness. */
export function isApiListenerEvent(line, origin) {
  try {
    const event = JSON.parse(line);
    return event?.SourceContext === 'Microsoft.Hosting.Lifetime' && event.address === origin;
  } catch {
    return false;
  }
}

export function validateCertificate(certificate, privateKey, hosts, now = Date.now()) {
  const leaf = new X509Certificate(certificate);
  if (
    Date.parse(leaf.validFrom) > now ||
    Date.parse(leaf.validTo) <= now ||
    !leaf.publicKey
      .export({ type: 'spki', format: 'der' })
      .equals(createPublicKey(privateKey).export({ type: 'spki', format: 'der' })) ||
    hosts.some((host) => !leaf.checkHost(host))
  )
    throw new Error('TLS leaf/key/validity/host mismatch; follow README Quickstart');
  return leaf;
}

/** Attempt every owned teardown stage; private files survive any unconfirmed stage. */
export async function disposeDemoResources({ processes, finish, teardown, removePrivate }) {
  const failures = [];
  const details = [];
  for (const [stage, owner, attempt] of [
    ['processes', 'unknown', () => processes.dispose()],
    ['completions', 'observer', finish],
    ['compose', 'compose', teardown],
  ]) {
    if (!attempt) continue;
    try {
      await attempt();
    } catch (error) {
      failures.push(error);
      details.push(...demoCleanupDetails(error, stage, owner));
    }
  }
  if (failures.length)
    throw new DemoCleanupError(
      failures,
      details,
      'Owned cleanup could not be confirmed; private files retained',
    );
  try {
    await removePrivate();
  } catch (error) {
    throw new DemoCleanupError([error], demoCleanupDetails(error, 'private-files', 'private'));
  }
}

/** Only fixed local diagnostics may leave the launcher boundary. */
export function demoFailureMessage(error) {
  if (error instanceof RealmError) return realmFailureNotice(error);
  if (error instanceof DemoCommandError) return `${error.message} (${error.reason})`;
  return error instanceof Error &&
    (error.message === 'Local demo database configuration is invalid' ||
      /^(?:Use make demo|Port \d+ is occupied|Another demo owns|TLS leaf|Seed hosts|Environment disagrees|CI requires)/.test(
        error.message,
      ))
    ? error.message
    : 'demo: startup/proof failed; inspect prerequisites, TLS, configuration and selected stack';
}

/** The winner of a concurrent local setup owns the file. Always re-read and validate it afterwards. */
export { publishDevelopmentEnvironment as createLocalDemoEnvironment };

/** Start the same seeded, production-built topology for foreground use and CI proof. */
export async function startDemo(mode) {
  if (!['local', 'ci'].includes(mode)) throw new Error('Use make demo DEMO_MODE=local or ci');
  const setupStarted = Date.now();
  const controller = new AbortController();
  const processes = new DemoProcesses(controller.signal);
  const lock = join(repositoryRoot, '.data/demo.lock');
  const rootEnv = join(repositoryRoot, '.env');
  let privateRoot;
  let ownedEnvironment;
  let selected;
  let startedStack = false;
  let locked = false;
  let disposed;
  let completions;
  let signalRequested = false;
  let source;
  const cancel = () => {
    signalRequested = true;
    controller.abort();
  };
  const removeCancellation = installDemoCancellation(cancel);
  const run = (command, args, label, options = {}) =>
    processes.run(command, args, {
      cwd: repositoryRoot,
      // Build and setup tools need process prerequisites, not private realm or
      // dispatcher credentials. Compose and runtime children have exact owners.
      env: publicSeederEnvironment(),
      label,
      ...options,
    });
  const compose = (args, options = {}) =>
    run('docker', [...selected.args, ...args], 'Selected Compose command', {
      cwd: selected.cwd,
      env: selected.env,
      ...options,
    });
  async function dispose() {
    disposed ??= (async () => {
      const started = Date.now();
      const cleanupTimeout = (bound) => {
        if (mode !== 'ci') return bound;
        // Reserve the final five seconds for an owned command's forced stop.
        const remaining = 25000 - (Date.now() - started);
        if (remaining <= 0)
          throw new DemoCleanupError(
            [],
            [
              {
                stage: 'cleanup-deadline',
                owner: 'coordinator',
                reason: 'deadline',
              },
            ],
          );
        return Math.min(bound, remaining);
      };
      controller.abort();
      try {
        await disposeDemoResources({
          processes,
          finish: () => completions?.finish(),
          // Cleanup has a separate signal: cancellation must not cancel teardown.
          teardown:
            mode === 'ci' && startedStack
              ? async () => {
                  const cleanup = new DemoProcesses(new AbortController().signal);
                  const failures = [];
                  const details = [];
                  let stage = 'compose-down';
                  try {
                    await cleanup.run(
                      'docker',
                      [...selected.args, '--profile', '*', 'down', '--volumes', '--remove-orphans'],
                      {
                        cwd: selected.cwd,
                        env: selected.env,
                        label: 'Owned Compose teardown',
                        timeout: cleanupTimeout(20000),
                      },
                    );
                    stage = 'compose-empty';
                    const remaining = await cleanup.run(
                      'docker',
                      [...selected.args, '--profile', '*', 'ps', '-a', '-q'],
                      {
                        cwd: selected.cwd,
                        env: selected.env,
                        label: 'Owned Compose teardown verification',
                        capture: true,
                        timeout: cleanupTimeout(5000),
                      },
                    );
                    if (remaining.trim()) throw new Error('Owned Compose cleanup incomplete');
                  } catch (error) {
                    failures.push(error);
                    details.push(
                      ...demoCleanupDetails(
                        error,
                        stage,
                        'compose',
                        error instanceof DemoCommandError && error.reason === 'deadline'
                          ? 'deadline'
                          : 'unconfirmed',
                      ),
                    );
                  } finally {
                    try {
                      await cleanup.dispose();
                    } catch (error) {
                      failures.push(error);
                      details.push(...demoCleanupDetails(error, 'compose', 'compose'));
                    }
                  }
                  if (failures.length) throw new DemoCleanupError(failures, details);
                }
              : undefined,
          removePrivate: () => {
            if (ownedEnvironment !== undefined) {
              if (readFileSync(rootEnv, 'utf8') !== ownedEnvironment)
                throw new Error('CI environment changed; private files retained');
              unlinkSync(rootEnv);
            }
            if (privateRoot) rmSync(privateRoot, { recursive: true });
            if (locked) rmSync(lock, { recursive: true });
          },
        });
        const milliseconds = Date.now() - started;
        if (mode === 'ci' && milliseconds > 30000)
          throw new DemoCleanupError(
            [],
            [
              {
                stage: 'cleanup-deadline',
                owner: 'coordinator',
                reason: 'deadline',
              },
            ],
          );
        return {
          passed: true,
          milliseconds,
          processesStopped: true,
          composeEmpty: mode === 'ci' && startedStack,
          privateFilesRemoved: !privateRoot || !existsSync(privateRoot),
          environmentRemoved: ownedEnvironment === undefined || !existsSync(rootEnv),
          lockRemoved: !locked || !existsSync(lock),
        };
      } finally {
        // Repeated terminal signals must not interrupt asynchronous teardown.
        removeCancellation();
      }
    })();
    return disposed;
  }
  try {
    if (process.platform === 'win32')
      throw new Error('The demo requires the documented POSIX/WSL environment');
    if (mode === 'ci') {
      // The workflow already owns the absolute setup/proof allowance. Manual CI
      // use retains the existing finite prerequisite-command bound.
      const workflowDeadline = process.env.PUBLIC_DEMO_DEADLINE === undefined
        ? null : Number(process.env.PUBLIC_DEMO_DEADLINE) * 1000;
      source = await demoSource(processes, repositoryRoot, (bound) => {
        if (workflowDeadline === null) return bound;
        if (!Number.isSafeInteger(workflowDeadline))
          throw new Error('CI demo deadline is invalid');
        return Math.min(bound, workflowDeadline - Date.now());
      });
    }
    let pendingLocalEnvironment;
    if (mode === 'local') {
      // Check the exact candidate before creating the lock or running any setup command.
      recoverDevelopmentEnvironment(rootEnv);
      if (!existsSync(rootEnv))
        pendingLocalEnvironment = developmentEnvironment(
          readFileSync(join(repositoryRoot, '.env.example'), 'utf8'),
        );
      const source = pendingLocalEnvironment ?? (await readRealmEnvironmentFile(rootEnv));
      preflightLocalCredentials(source);
      await developmentBackchannelConfiguration({ source });
    }
    mkdirSync(join(repositoryRoot, '.data'), { recursive: true });
    try {
      mkdirSync(lock, { mode: 0o700 });
      locked = true;
    } catch {
      throw new Error(
        'Another demo owns .data/demo.lock; verify its shutdown before removing a stale lock',
      );
    }
    await vacant(3000);
    const manager = resolveQualifiedPnpm({ frontendRoot: join(repositoryRoot, 'frontend') });
    for (const [command, args] of [
      ['node', ['--version']],
      [manager.command, [...manager.args, '--version']],
      ['dotnet', ['--version']],
      ['docker', ['compose', 'version']],
      ['openssl', ['version']],
      ['make', ['--version']],
    ])
      await run(command, args, `Required ${command}`, {
        cwd: command === 'dotnet' ? backendRoot : repositoryRoot,
        ...(command === 'docker' ? { env: composeProcessEnvironment() } : {}),
        timeout: 15000,
      });
    const dockerEnvironment = composeProcessEnvironment();
    validateLocalDockerContext(dockerEnvironment, JSON.parse(await run('docker', ['context', 'inspect'],
      'Local Docker context', { env: dockerEnvironment, capture: true, timeout: 5000 })));
    privateRoot = mkdtempSync(join(tmpdir(), 'learnstack-demo-'));
    // Git/hook configuration is untouched. The frontend lock and pinned SDK/tool
    // manifests are the same dependency inputs used by required checks.
    console.log('demo: restoring pinned dependencies');
    await run(process.execPath, [join(repositoryRoot, 'frontend/scripts/install-frontend.mjs')], 'Locked frontend restore', {
      cwd: join(repositoryRoot, 'frontend'),
      timeout: 180000,
    });
    await run('dotnet', ['restore', 'LearnStack.slnx', '--disable-build-servers'], 'Backend restore', {
      cwd: backendRoot,
      timeout: 180000,
    });
    await run(manager.command, [...manager.args, '--filter', '@learnstack/web', 'build:ingress'], 'Ingress compilation', {
      cwd: join(repositoryRoot, 'frontend'),
    });
    await run(
      'dotnet',
      [
        'build',
        'src/LearnStack.Tools.Seeder',
        '--configuration',
        'Release',
        '--no-restore',
        '--nologo',
        '--disable-build-servers',
      ],
      'Seeder build',
      { cwd: backendRoot },
    );
    const manifest = JSON.parse(
      await run('dotnet', [seederDll, '--demo-manifest'], 'Seed-derived manifest', {
        capture: true,
        cwd: backendRoot,
        env: publicSeederEnvironment(),
      }),
    );
    const hosts = [...new Set(manifest.map((lane) => lane.host))];
    const { loadLocalEnvironment, parseLocalEnvironment, publicServerConfiguration } = await import(
      '../frontend/apps/web/.server/ingress.js'
    );
    if (mode === 'ci') {
      if (existsSync(rootEnv) || existsSync(join(appRoot, '.env.local')))
        throw new Error('CI requires an isolated checkout without private root/web configuration');
      const exampleSource = developmentEnvironment(
        readFileSync(join(repositoryRoot, '.env.example'), 'utf8'),
      );
      realmCredentials(exampleSource);
      const values = parseLocalEnvironment(exampleSource);
      for (const [name, suffix] of [
        ['LEARNSTACK_MIGRATION_PW', 'Migration'],
        ['LEARNSTACK_APP_PW', 'Default'],
        ['LEARNSTACK_PLATFORM_PW', 'PlatformAdmin'],
        ['LEARNSTACK_OUTBOX_PW', 'OutboxDispatcher'],
      ]) {
        const password = randomBytes(24).toString('hex');
        values[name] = password;
        values[`ConnectionStrings__${suffix}`] = values[`ConnectionStrings__${suffix}`].replace(
          /Password=[^;]*/,
          `Password=${password}`,
        );
      }
      values.POSTGRES_PASSWORD = randomBytes(24).toString('hex');
      // Explicit disposable construction settings, never a local/default sender.
      // The seeded public proof creates no invitation or SMTP connection.
      values.InvitationEmail__KeyRing = JSON.stringify({
        active: 'ci',
        keys: { ci: randomBytes(32).toString('base64') },
      });
      values.InvitationEmail__Smtp__Host = 'smtp.example.invalid';
      values.InvitationEmail__Smtp__Port = '465';
      values.InvitationEmail__Smtp__Sender = 'fixture@example.invalid';
      values.InvitationEmail__Smtp__Tls = 'ImplicitTls';
      values.InvitationEmail__Smtp__Username = 'synthetic-ci';
      values.InvitationEmail__Smtp__Password = randomBytes(24).toString('base64url');
      // The export key ring is checked at API startup like the invitation one.
      values.DataExport__KeyRing = JSON.stringify({
        active: 'ci',
        keys: { ci: randomBytes(32).toString('base64') },
      });
      values.LEARNSTACK_PUBLIC_HOP_SECRET = randomBytes(32).toString('base64url');
      values.LEARNSTACK_PUBLIC_TLS_CERT = join(privateRoot, 'leaf.pem');
      values.LEARNSTACK_PUBLIC_TLS_KEY = join(privateRoot, 'leaf-key.pem');
      const candidate =
        Object.entries(values)
          .map(([key, value]) => `${key}=${value}`)
          .join('\n') + '\n';
      auditWitnessEnvironment(candidate, values);
      realmCredentials(candidate);
      writeFileSync(rootEnv, candidate, { flag: 'wx', mode: 0o600 });
      ownedEnvironment = candidate;
      await run(
        'openssl',
        [
          'req',
          '-x509',
          '-newkey',
          'rsa:2048',
          '-nodes',
          '-keyout',
          values.LEARNSTACK_PUBLIC_TLS_KEY,
          '-out',
          values.LEARNSTACK_PUBLIC_TLS_CERT,
          '-days',
          '2',
          '-subj',
          '/CN=LearnStack temporary demo',
          '-addext',
          'subjectAltName=DNS:localhost,' + hosts.map((host) => `DNS:${host}`).join(','),
        ],
        'Disposable CI TLS',
        { timeout: 15000 },
      );
    } else {
      if (pendingLocalEnvironment !== undefined)
        publishDevelopmentEnvironment(rootEnv, pendingLocalEnvironment);
      const source = await readRealmEnvironmentFile(rootEnv);
      preflightLocalCredentials(source);
      await developmentBackchannelConfiguration({ source });
      await run('node', ['scripts/public-local.mjs', 'prepare'], 'Private local preparation');
    }
    const privateSource = await readRealmEnvironmentFile(rootEnv);
    const realm = realmCredentials(privateSource, process.env, readLocalWebProjection(rootEnv));
    const backchannel = await developmentBackchannelConfiguration({ source: privateSource });
    const identityEnvironment = seedAuthorityEnvironment(privateSource);
    const rawValues = parseLocalEnvironment(privateSource);
    for (const [key, value] of Object.entries(rawValues))
      if (process.env[key] !== undefined && process.env[key] !== value)
        throw new Error('Environment disagrees with private root configuration');
    const values = loadLocalEnvironment(repositoryRoot, process.env, { apiAuthentication: true });
    const witnessEnvironment = auditWitnessEnvironment(privateSource, rawValues, values, '', { api: true });
    const configuration = publicServerConfiguration(values, repositoryRoot);
    await vacant(Number(new URL(configuration.apiOrigin).port || '80'));
    validateDemoDatabaseConfiguration(rawValues);
    const certificate = readFileSync(configuration.certificate);
    const leaf = validateCertificate(certificate, readFileSync(configuration.privateKey), [
      ...hosts,
      'localhost',
    ]);
    const ca =
      mode === 'ci'
        ? certificate
        : [...getCACertificates('default'), ...getCACertificates('system')];
    if (mode === 'local') {
      for (const host of hosts) {
        const addresses = await lookup(host, { all: true });
        if (
          !addresses.length ||
          addresses.some((row) => !['127.0.0.1', '::1'].includes(row.address))
        )
          throw new Error('Seed hosts must resolve to loopback; follow README Quickstart');
      }
      // Trust is checked before infrastructure starts, against the same leaf and
      // CA set used by readiness. No trust-store writes are performed.
      const trustFile = join(privateRoot, 'trusted-roots.pem');
      writeFileSync(trustFile, ca.join('\n'), { mode: 0o600 });
      await run(
        'openssl',
        ['verify', '-CAfile', trustFile, configuration.certificate],
        'TLS trust verification',
        { timeout: 15000 },
      );
    }
    const composeEnvironment = {
      ...process.env,
      LEARNSTACK_COMPOSE_PROJECT:
        mode === 'ci' ? `learnstack-demo-${randomBytes(8).toString('hex')}` : 'learnstack-dev',
      LEARNSTACK_COMPOSE_ENV_FILE: rootEnv,
    };
    selected = composeSelection(mode === 'ci' ? 'e2e' : 'dev', composeEnvironment);
    const trustDigest = await initializeKeycloakTrust({ configuration: backchannel });
    selected = { ...selected, env: { ...selected.env, [keycloakTrustDigestVariable]: trustDigest } };
    // Selection can remove inherited Docker controls assigned in the private file.
    validateLocalDockerContext(selected.env, JSON.parse(await run('docker', ['context', 'inspect'],
      'Selected Docker context', { env: selected.env, capture: true, timeout: 5000 })));
    const composeModel = JSON.parse(
      await compose(['config', '--format', 'json'], {
        capture: true,
        timeout: 15000,
      }),
    );
    validateRealmModel(composeModel, realm.values);
    const existingRows = (
      await compose(['ps', '--status', 'running', '--format', '{{.Service}}'], {
        capture: true,
        timeout: 15000,
      })
    )
      .split('\n')
      .filter(Boolean);
    if (mode === 'ci' && existingRows.length) throw new Error('CI project must be unoccupied');
    for (const service of defaultServices(composeModel)) {
      const description = composeModel.services[service];
      if (mode === 'local' && existingRows.includes(service)) continue;
      for (const port of description.ports ?? [])
        if (port.protocol === 'tcp' && /^\d+$/.test(String(port.published)))
          await vacant(Number(port.published));
    }
    console.log('demo: starting the selected seven-service stack');
    startedStack = true;
    await compose(['up', '-d'], { timeout: 180000 });
    await waitCompose(selected, processes, controller.signal, true);
    await run('make', ['migrate'], 'All migration chains', {
      env: {
        ...publicSeederEnvironment(),
        LEARNSTACK_COMPOSE_PROJECT: selected.project,
        LEARNSTACK_COMPOSE_ENV_FILE: selected.file,
        LEARNSTACK_COMPOSE_MODE: selected.mode,
        ConnectionStrings__Migration: rawValues.ConnectionStrings__Migration,
        ...identityEnvironment,
        ...witnessEnvironment,
      },
      timeout: 300000,
    });
    await waitCompose(selected, processes, controller.signal);
    const seedOutput = await run('dotnet', [seederDll], 'Contextual seed convergence', {
      cwd: backendRoot,
      env: developmentSeederRuntimeEnvironment(rawValues),
      timeout: 180000,
      capture: true,
    });
    const originTenants = seedAdministrationOriginTenantIds(seedOutput);
    const realmResult = await reconcileDevelopmentRealm({ selected, signal: controller.signal, seedIdentityFoundation: true });
    await adoptSeedAdministrationOrigins(processes, rawValues, originTenants, realmResult.preparationDispatched === true);
    if (mode === 'ci') {
      await compose(['stop', 'keycloak'], { timeout: 20000 });
      const rows = await compose(['ps', '--status', 'running', '--format', '{{.Service}}'], {
        capture: true,
      });
      if (rows.split('\n').includes('keycloak')) throw new Error('Owned Keycloak did not stop');
    }
    // make migrate already built the fresh Release API used by both demo modes.
    console.log('demo: building production renderer');
    await run(manager.command, [...manager.args, '--filter', '@learnstack/web', 'build'], 'Production renderer build', {
      cwd: join(repositoryRoot, 'frontend'),
      timeout: 180000,
    });
    const observation = {
      apiReady: false,
      webReady: false,
      counts: new Map(),
      malformed: false,
    };
    completions = apiCompletionObserver();
    const apiTails = { stdout: '', stderr: '' };
    const observeApi = (chunk, stream) => {
      completions.consume(chunk, stream);
      let apiTail = apiTails[stream] + chunk.toString();
      if (apiTail.length > 1024 * 1024) throw new Error('Unbounded API diagnostic line');
      const lines = apiTail.split('\n');
      apiTails[stream] = lines.pop();
      for (const line of lines) {
        if (isApiListenerEvent(line, configuration.apiOrigin)) observation.apiReady = true;
        // Step 3's proof consumes sanitized structured public completion counts.
        // No raw diagnostic line is written to artifacts or the terminal.
      }
    };
    let webTail = '';
    processes.daemon(
      'dotnet',
      [join(backendRoot, 'src/LearnStack.Api/bin/Release/net10.0/LearnStack.Api.dll')],
      {
        cwd: join(backendRoot, 'src/LearnStack.Api'),
        env: {
          ...publicDemoApiEnvironment(values, configuration, privateRoot),
          'Serilog__MinimumLevel__Override__Microsoft.AspNetCore.Hosting.Diagnostics':
            'Information',
        },
        label: 'Owned API',
        observe: observeApi,
      },
    );
    processes.daemon('node', ['scripts/public-server.mjs'], {
      cwd: appRoot,
      env: publicWebEnvironment(values, privateRoot),
      label: 'Owned native web',
      ownedRuntime: true,
      observe: (chunk) => {
        webTail = (webTail + chunk.toString()).slice(-1024);
        if (webTail.includes('Public HTTPS listener ready on 127.0.0.1:3000'))
          observation.webReady = true;
      },
    });
    const readinessDeadline = Date.now() + 60000;
    while (!observation.apiReady || !observation.webReady) {
      processes.assertActive();
      if (Date.now() >= readinessDeadline)
        throw new DemoCommandError('Owned API/web startup', undefined, undefined, { reason: 'deadline' });
      await pause(100, undefined, { signal: controller.signal });
    }
    for (const lane of manifest) {
      processes.assertActive();
      const result = await demoRequest(lane.lessonUrl, {
        ca,
        signal: controller.signal,
        loopback: mode === 'ci',
      });
      if (
        result.status !== 200 ||
        !String(result.headers['cache-control']).includes('no-store') ||
        !result.body.includes(`<h1>${lane.lessonTitle}</h1>`) ||
        !result.body.includes(lane.displayName) ||
        !result.body.includes(`lang="${lane.locale}"`) ||
        lane.fields.some((field) => !result.body.includes(field.value))
      )
        throw new Error('Positive seeded host/locale/content readiness failed');
    }
    console.log(
      'demo: ready; Ctrl+C stops only owned API/web processes. Local Compose data is retained.',
    );
    for (const lane of manifest)
      for (const url of [lane.catalogUrl, lane.courseUrl, lane.lessonUrl]) console.log(url);
    return {
      mode,
      source,
      manifest,
      configuration,
      ca,
      leaf,
      privateRoot,
      observation,
      completions: completions.state,
      processes,
      signal: controller.signal,
      dispose,
      compose,
      signalRequested: () => signalRequested,
      setupMilliseconds: Date.now() - setupStarted,
    };
  } catch (error) {
    try {
      await dispose();
    } catch {
      if (error instanceof RealmError && error.preparationDispatched === true)
        throw new RealmError('cleanup', 'cleanup', true);
      throw new DemoCommandError('Cleanup could not be confirmed; owned private files retained',
        undefined, undefined, { reason: 'cleanup' });
    }
    if (mode === 'local' && signalRequested) throw new DemoSetupCancellation(error);
    throw error;
  }
}

if (import.meta.main) {
  let runtime;
  try {
    if (process.argv.length > 3) throw new Error('Use make demo DEMO_MODE=local or ci');
    runtime = await startDemo(process.argv[2] ?? process.env.DEMO_MODE ?? 'local');
    if (runtime.mode === 'ci') {
      const { verifyPublicDemo } = await import(
        '../frontend/apps/web/scripts/verify-public-demo.mjs'
      );
      await verifyPublicDemo(runtime);
    } else {
      await Promise.race([
        runtime.processes.failure.then((error) => {
          throw error;
        }),
        new Promise((resolve) => {
          if (runtime.signal.aborted) resolve();
          else runtime.signal.addEventListener('abort', resolve, { once: true });
        }),
      ]);
    }
  } catch (error) {
    if (error instanceof DemoSetupCancellation) {
      console.error(error.message);
      process.exitCode = 130;
    } else if (runtime?.mode !== 'local' || !runtime.signalRequested()) {
      // Labels are fixed locally; never echo provider, configuration or build output.
      console.error(demoFailureMessage(error));
      process.exitCode = 1;
    }
  } finally {
    try {
      await runtime?.dispose();
    } catch {
      console.error('demo: cleanup could not be confirmed; owned private files retained');
      process.exitCode = 1;
    }
  }
}
