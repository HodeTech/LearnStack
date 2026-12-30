import { randomBytes } from 'node:crypto';
import { existsSync, linkSync, lstatSync, mkdtempSync, readdirSync, readFileSync, rmdirSync, rmSync, writeFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { parseEnv } from 'node:util';

function encryptionRing() {
  const ring = { active: 'local', keys: { local: randomBytes(32).toString('base64') } };
  return "'" + JSON.stringify(ring) + "'";
}

export function developmentEnvironment(template) {
  const removal = randomBytes(32).toString('base64url');
  let source = template;
  for (const [key, secret] of [
    ['KEYCLOAK_DEMO_PASSWORD', randomBytes(32).toString('base64url')],
    ['KEYCLOAK_HUB_DEMO_PASSWORD', randomBytes(32).toString('base64url')],
    ['KEYCLOAK_API_CLIENT_SECRET', randomBytes(32).toString('base64url')],
    ['KEYCLOAK_ACCOUNT_REMOVAL_SECRET', removal],
    ['AccountRemoval__ClientSecret', removal],
    ['DataExport__AuditWitnessKey', randomBytes(32).toString('base64')],
    ['DataExport__KeyRing', encryptionRing()],
    ['InvitationEmail__KeyRing', encryptionRing()],
  ]) {
    const assignment = new RegExp(String.raw`^[ \t]*(?:export[ \t]+)?${key}[ \t]*=.*$`, 'gm');
    const matches = [...source.matchAll(assignment)];
    if (matches.length !== 1 || matches[0][0] !== key + '=')
      throw new Error('Development configuration requires one blank template field for ' + key);
    source = source.replace(assignment, key + '=' + secret);
  }
  return source;
}

export function createDevelopmentEnvironment(file, template, preflight) {
  if (existsSync(file)) return recoverDevelopmentEnvironment(file);
  const source = developmentEnvironment(readFileSync(template, 'utf8'));
  preflight?.(source);
  publishDevelopmentEnvironment(file, source);
}

const properties = path => lstatSync(path, { bigint: true, throwIfNoEntry: false });

function removeStage(directory) {
  rmSync(join(directory, 'candidate'), { force: true });
  try { rmdirSync(directory); }
  catch (error) { if (error?.code !== 'ENOENT') throw error; }
}

function ownsStage(directory, target) {
  const stage = properties(directory);
  if (!stage?.isDirectory() || stage.uid !== target.uid || (stage.mode & 0o7777n) !== 0o700n) return false;
  try {
    const names = readdirSync(directory);
    if (names.length !== 1 || names[0] !== 'candidate') return false;
  } catch (error) {
    // A concurrent publisher may have finished unlinking its own stage.
    if (error?.code === 'ENOENT') return false;
    throw error;
  }
  const candidate = properties(join(directory, 'candidate'));
  const current = properties(directory);
  return current?.dev === stage.dev && current.ino === stage.ino
    && candidate?.isFile() && candidate.dev === target.dev && candidate.ino === target.ino
    && candidate.nlink === 2n;
}

// A process can stop between linking the complete file and unlinking its
// staged name. Only that exact private inode in our staging layout is ours.
// Other hard links remain untouched and the private reader still refuses them.
export function recoverDevelopmentEnvironment(file) {
  const target = properties(file);
  if (!target?.isFile() || target.uid !== BigInt(process.getuid())
      || target.nlink !== 2n || (target.mode & 0o7777n) !== 0o600n) return;
  const parent = dirname(file);
  for (const name of readdirSync(parent)) {
    if (!/^\.env\.setup-[A-Za-z0-9]{6}$/.test(name)) continue;
    const directory = join(parent, name);
    if (ownsStage(directory, target)) {
      removeStage(directory);
      return;
    }
  }
}

// Stage on the same filesystem. The destination appears complete in one
// no-clobber operation, even if another launcher finishes setup first.
export function publishDevelopmentEnvironment(file, source) {
  const directory = mkdtempSync(join(dirname(file), '.env.setup-'));
  const candidate = join(directory, 'candidate');
  try {
    writeFileSync(candidate, source, { flag: 'wx', mode: 0o600 });
    try {
      linkSync(candidate, file);
    } catch (error) {
      if (error?.code !== 'EEXIST') throw error;
      recoverDevelopmentEnvironment(file);
    }
  } finally {
    removeStage(directory);
  }
}

if (import.meta.main) {
  // make seed can materialize the default file before the seed owner starts.
  // Qualify that exact candidate without adding API dependencies to make install.
  let preflight;
  if (process.env.LEARNSTACK_SEED_PREFLIGHT === '1'
      && resolve(process.env.LEARNSTACK_COMPOSE_ENV_FILE ?? '.env') === resolve('.env')) {
    const { readLocalWebProjection } = await import('./compose.mjs');
    const { auditWitnessEnvironment } = await import('./demo-database.mjs');
    const { realmCredentials } = await import('./development-realm-owner.mjs');
    const { realmFailureNotice } = await import('./development-realm-errors.mjs');
    preflight = source => {
      try {
        const webSource = readLocalWebProjection('.env');
        auditWitnessEnvironment(source, parseEnv(source), process.env, webSource);
        realmCredentials(source, process.env, webSource);
      } catch (error) {
        console.error(realmFailureNotice(error));
        process.exit(1);
      }
    };
  }
  createDevelopmentEnvironment('.env', '.env.example', preflight);
}
