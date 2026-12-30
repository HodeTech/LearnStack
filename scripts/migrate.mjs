import { execFileSync, spawnSync } from 'node:child_process';
import { existsSync } from 'node:fs';
import { basename, join, resolve } from 'node:path';
import { parseEnv } from 'node:util';
import { localTool } from './local-tool.mjs';
import { composeProcessEnvironment, readComposeEnvironmentFile, readLocalWebProjection } from './compose.mjs';
import { auditWitnessEnvironment, publicSeederEnvironment, validAuditWitnessKey } from './demo-database.mjs';
import { RealmError, realmFailureNotice } from './development-realm-errors.mjs';

const connectionKey = 'ConnectionStrings__Migration';
const deploymentKeys = ['Identity__AuthorityId', 'Authentication__Tenant__Issuer', 'DataExport__AuditWitnessKey'];
const keys = [connectionKey, ...deploymentKeys];
class MigrationConfigurationError extends Error {}
const configurationFailure = () => new MigrationConfigurationError('Migration configuration refused: use one source for ConnectionStrings__Migration, the identity authority pair and DataExport__AuditWitnessKey (32 bytes in canonical base64), or supply only the connection for schema-only migration. No migration was attempted.');

function fileConfiguration(environment, root) {
  const path = resolve(root, environment.LEARNSTACK_COMPOSE_ENV_FILE ?? '.env');
  if (!existsSync(path)) return {};
  const source = readComposeEnvironmentFile(path);
  if (source.includes('\0')) throw configurationFailure();
  const parsed = parseEnv(source);
  for (const key of keys) {
    const canonical = [...source.matchAll(new RegExp(`^${key}=`, 'gm'))].length;
    const assignments = [...source.matchAll(new RegExp(`^[ \\t]*(?:export[ \\t]+)?${key}[ \\t]*=`, 'gm'))].length;
    if (canonical !== assignments || canonical > 1 || (canonical === 1 && !parsed[key]))
      throw configurationFailure();
  }
  // A schema-only migration has no signing key to compare and needs no API settings.
  if (parsed.DataExport__AuditWitnessKey !== undefined) {
    const webSource = readLocalWebProjection(path, root);
    try { auditWitnessEnvironment(source, parsed, environment, webSource); }
    catch { throw configurationFailure(); }
  }
  return Object.fromEntries(keys.filter(key => parsed[key] !== undefined).map(key => [key, parsed[key]]));
}

/** A migration credential and both optional registrations are one deployment selection. */
export function migrationConfiguration(environment = process.env, root = process.cwd()) {
  const ambient = Object.fromEntries(keys.filter(key => environment[key] !== undefined
      && (key !== connectionKey || environment[key] !== ''))
    .map(key => [key, environment[key]]));
  let selected;
  if (Object.keys(ambient).length !== 0) {
    if (!ambient[connectionKey]) throw configurationFailure();
    // Complete ambient deployment input needs no file. Schema-only ambient input
    // must not silently inherit or discard a file's deployment settings.
    if (!deploymentKeys.some(key => ambient[key] !== undefined)) {
      const file = fileConfiguration(environment, root);
      if (deploymentKeys.some(key => file[key] !== undefined)) throw configurationFailure();
    } else if (!validAuditWitnessKey(ambient.DataExport__AuditWitnessKey,
      environment.DataExport__KeyRing, environment.InvitationEmail__KeyRing))
      throw configurationFailure();
    selected = ambient;
  } else {
    selected = fileConfiguration(environment, root);
  }
  if (!selected[connectionKey] || (deploymentKeys.some(key => selected[key] !== undefined)
      && !deploymentKeys.every(key => selected[key]))
      || keys.some(key => selected[key] !== undefined && (!selected[key].trim() || /[\r\n\0]/.test(selected[key]))))
    throw configurationFailure();
  return Object.freeze(selected);
}

function validateRole(connection, root, environment) {
  let role;
  try {
    const env = publicSeederEnvironment(undefined, environment);
    role = execFileSync(localTool('awk', env), ['-f', join(root, 'scripts/connection-string.awk'), '-v', 'field=user'], {
      input: connection, encoding: 'utf8', env,
      stdio: ['pipe', 'pipe', 'pipe'], timeout: 5000, maxBuffer: 2048,
    }).trim();
  } catch { throw configurationFailure(); }
  if (role !== 'learnstack_migration') {
    const named = /^[a-z_][a-z0-9_]*$/.test(role) ? role : '<invalid>';
    throw new MigrationConfigurationError(`ConnectionStrings__Migration names Username='${named}', not learnstack_migration. Use the Npgsql key/value form; no migration was attempted.`);
  }
}

function run(args, cwd, env, quiet = false) {
  const result = spawnSync(localTool('dotnet', env), args, { cwd, env, stdio: ['ignore', quiet ? 'ignore' : 'inherit', 'inherit'] });
  return result.error || result.signal ? 1 : result.status ?? 1;
}

/** Make owns the ordered project list; each child receives only its own credential. */
export function migrate(projects, environment = process.env, root = process.cwd()) {
  const chains = [...new Set(projects)].filter(project => existsSync(join(root, project, 'Persistence/Migrations')));
  if (!chains.length)
    throw new MigrationConfigurationError('No migration chains selected. Run make migrate from the repository root.');
  // Preserve the credential-role refusal before reading any unrelated file.
  if (environment[connectionKey] && !deploymentKeys.some(key => environment[key] !== undefined))
    validateRole(environment[connectionKey], root, environment);
  const configuration = migrationConfiguration(environment, root);
  validateRole(configuration[connectionKey], root, environment);
  const prerequisites = { ...publicSeederEnvironment(undefined, environment), ...composeProcessEnvironment(environment) };
  for (const key of ['LEARNSTACK_COMPOSE_PROJECT', 'LEARNSTACK_COMPOSE_ENV_FILE', 'LEARNSTACK_COMPOSE_MODE'])
    if (environment[key] !== undefined) prerequisites[key] = environment[key];
  const backend = join(root, 'backend');
  for (const [args, quiet] of [
    [['tool', 'restore'], true],
    [['build', 'src/LearnStack.Api', '--configuration', 'Release', '--nologo', '--disable-build-servers'], false],
    ...(configuration.Identity__AuthorityId
      ? [[['build', 'src/LearnStack.Tools.IdentityAuthorityInstaller', '--configuration', 'Release', '--nologo', '--disable-build-servers'], false]] : []),
  ]) {
    const status = run(args, backend, prerequisites, quiet);
    if (status !== 0) return status;
  }
  for (const project of chains) {
    console.log(`==> ${basename(project)}`);
    const status = run(['ef', 'database', 'update', '--project', '../' + project,
      '--startup-project', 'src/LearnStack.Api', '--configuration', 'Release', '--no-build'],
    backend, { ...prerequisites, [connectionKey]: configuration[connectionKey] });
    // Each subsequent chain and both deployment registrations can depend on this schema.
    if (status !== 0) return status;
  }
  if (configuration.Identity__AuthorityId)
    return run(['backend/src/LearnStack.Tools.IdentityAuthorityInstaller/bin/Release/net10.0/LearnStack.Tools.IdentityAuthorityInstaller.dll'],
      root, { ...publicSeederEnvironment(undefined, environment), ...configuration });
  return 0;
}

if (import.meta.main) {
  try { process.exitCode = migrate(process.argv.slice(2)); }
  catch (error) {
    // Keep closed setup guidance without exposing private reader/provider details.
    const message = error instanceof RealmError ? realmFailureNotice(error)
      : error instanceof MigrationConfigurationError ? error.message : configurationFailure().message;
    console.error(message);
    process.exitCode = 1;
  }
}
