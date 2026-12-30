import { execFileSync } from 'node:child_process';
import { join } from 'node:path';
import { parseEnv } from 'node:util';
import { localTool } from './local-tool.mjs';
import { composeProcessEnvironment, composeSelection, composeSelectionFailure, readLocalWebProjection, repositoryRoot } from './compose.mjs';
import { DemoCommandError, DemoProcesses, installDemoCancellation } from './demo-process.mjs';
import { publicSeederEnvironment, developmentSeederRuntimeEnvironment, authorizationSourceEnvironment, auditWitnessEnvironment } from './demo-database.mjs';
import { RealmError, realmFailureNotice, refuse } from './development-realm-errors.mjs';
import { readRealmEnvironmentFile, realmCredentials, seedAuthorityEnvironment, validateLocalDockerContext, validateRealmModel } from './development-realm-owner.mjs';
import { reconcileDevelopmentRealm } from './reconcile-development-realm.mjs';
import { waitCompose } from './wait-compose.mjs';
import { developmentBackchannelConfiguration } from './development-backchannel.mjs';
import { seedAdministrationOriginTenantIds, adoptSeedAdministrationOrigins } from './seed-admin-origins.mjs';

const backendRoot = join(repositoryRoot, 'backend');
const seederDll = join(backendRoot,
  'src/LearnStack.Tools.Seeder/bin/Release/net10.0/LearnStack.Tools.Seeder.dll');

class SeedRoleError extends Error {
  constructor() {
    super('seed: ConnectionStrings__Default must name learnstack_app; credentials were not used.');
  }
}

async function selectedConfiguration(selected) {
  const source = await readRealmEnvironmentFile(selected.file);
  const values = parseEnv(source);
  if (!values.ConnectionStrings__Default) refuse('preflight', 'configuration');
  const webSource = readLocalWebProjection(selected.file, selected.cwd);
  try { auditWitnessEnvironment(source, values, process.env, webSource); }
  catch { refuse('preflight', 'configuration'); }
  // Reuse migration's measured Npgsql alias/quoted-value parser. The credential
  // reaches only stdin, never argv, logs or the parser's environment.
  let role;
  try {
    const env = publicSeederEnvironment();
    role = execFileSync(localTool('awk', env), ['-f', join(repositoryRoot, 'scripts/connection-string.awk'), '-v', 'field=user'], {
      input: values.ConnectionStrings__Default ?? '', encoding: 'utf8', timeout: 5000,
      maxBuffer: 2048, env, stdio: ['pipe', 'pipe', 'pipe'],
    }).trim();
  } catch { refuse('preflight', 'configuration'); }
  if (role !== 'learnstack_app') throw new SeedRoleError();
  const realm = realmCredentials(source, process.env, webSource);
  seedAuthorityEnvironment(source);
  await developmentBackchannelConfiguration({ source });
  for (const key of ['ConnectionStrings__Default', 'ConnectionStrings__Migration'])
    if (!values[key] || (process.env[key] !== undefined && process.env[key] !== values[key]))
      refuse('preflight', 'configuration');
  authorizationSourceEnvironment(values);
  return { values, realm };
}

/** One selected stack and cancellation owner for readiness, application seed and identity. */
export async function seedDevelopment({ selected, signal, adoptAdministrationOrigins = false }) {
  const { values, realm } = await selectedConfiguration(selected);
  const prerequisites = { ...publicSeederEnvironment(), ...composeProcessEnvironment(selected.env) };
  const selectedPrerequisites = { ...prerequisites,
    LEARNSTACK_COMPOSE_PROJECT: selected.project, LEARNSTACK_COMPOSE_ENV_FILE: selected.file,
    LEARNSTACK_COMPOSE_MODE: selected.mode };
  const processes = new DemoProcesses(signal);
  let preparationDispatched = false;
  let result;
  let failure;
  const run = (command, args, options) => {
    console.log(`seed: ${options.label}`);
    return processes.run(command, args, options);
  };
  try {
    await run('docker', ['compose', 'version'], {
      cwd: repositoryRoot, env: prerequisites, label: 'Docker Compose prerequisite', timeout: 5000,
    });
    validateLocalDockerContext(selected.env, JSON.parse(await run('docker', ['context', 'inspect'], {
      cwd: repositoryRoot, env: selected.env, label: 'Local Docker context', capture: true, timeout: 5000,
    })));
    const model = await run('docker', [...selected.args, 'config', '--format=json'], {
      cwd: selected.cwd, env: selected.env, label: 'Selected realm configuration', capture: true, timeout: 15000,
    });
    validateRealmModel(JSON.parse(model), realm.values);
    await run('make', ['dev'], {
      cwd: repositoryRoot,
      env: selectedPrerequisites, label: 'Selected stack startup', timeout: 600000,
    });
    // Keep readiness Docker handles in this owner. A nested wait-postgres CLI
    // would create detached grandchildren with a competing teardown deadline.
    await waitCompose(selected, processes, signal, true);
    await run('make', ['migrate'], {
      cwd: repositoryRoot,
      env: { ...selectedPrerequisites, ConnectionStrings__Migration: values.ConnectionStrings__Migration,
        DataExport__AuditWitnessKey: values.DataExport__AuditWitnessKey,
        Identity__AuthorityId: values.Identity__AuthorityId,
        Authentication__Tenant__Issuer: values.Authentication__Tenant__Issuer },
      label: 'Selected migrations', timeout: 300000,
    });
    await waitCompose(selected, processes, signal);
    await run('dotnet', ['build', 'src/LearnStack.Tools.Seeder', '--configuration', 'Release', '--nologo', '--disable-build-servers'], {
      cwd: backendRoot, env: publicSeederEnvironment(), label: 'Release Seeder build', timeout: 180000,
    });
    const seedOutput = await run('dotnet', [seederDll], {
      cwd: backendRoot, env: developmentSeederRuntimeEnvironment(values), label: 'Application seed', timeout: 180000, capture: true,
    });
    const originTenants = seedAdministrationOriginTenantIds(seedOutput);
    result = await reconcileDevelopmentRealm({ selected, signal, seedIdentityFoundation: true });
    preparationDispatched = result.preparationDispatched === true;
    await adoptSeedAdministrationOrigins(processes, values, adoptAdministrationOrigins ? 'all' : originTenants, preparationDispatched);
  } catch (error) {
    preparationDispatched ||= error instanceof RealmError && error.preparationDispatched === true;
    failure = { error };
  }
  // A failed cleanup takes precedence because ownership may still be live.
  // Preserve the durable preparation notice even if a later step failed.
  try { await processes.dispose(); }
  catch (error) {
    if (preparationDispatched) throw new RealmError('cleanup', 'cleanup', true);
    throw error;
  }
  if (failure) throw failure.error;
  return result;
}

if (import.meta.main) {
  const controller = new AbortController();
  const removeCancellation = installDemoCancellation(() => controller.abort());
  try {
    const args = process.argv.slice(2);
    if (args.length > 1 || (args.length === 1 && !['--validate-config', '--adopt-admin-origins'].includes(args[0])))
      refuse('preflight', 'configuration');
    const selected = composeSelection(process.env.LEARNSTACK_COMPOSE_MODE ?? 'dev');
    if (args[0] === '--validate-config') await selectedConfiguration(selected);
    else {
      const result = await seedDevelopment({ selected, signal: controller.signal,
        adoptAdministrationOrigins: args[0] === '--adopt-admin-origins' });
      console.log(`seed: application data and development realm converged (${result.mutations} realm writes).`);
      console.log('seed: existing credentials are retained; account setup is documented in infra/keycloak/README.md.');
    }
  } catch (error) {
    const selectionNotice = composeSelectionFailure(error);
    if (error instanceof RealmError) {
      console.error(realmFailureNotice(error));
    } else if (selectionNotice !== undefined) {
      console.error(`seed: ${selectionNotice}`);
    } else if (error instanceof DemoCommandError)
      console.error(`${error.message.replace(/^demo:/, 'seed:')} (${error.reason})`);
    else if (error instanceof SeedRoleError) console.error(error.message);
    else console.error('seed: setup or convergence failed; verify configuration and migrations.');
    process.exitCode = controller.signal.aborted ? 130 : 1;
  } finally {
    removeCancellation();
  }
}
