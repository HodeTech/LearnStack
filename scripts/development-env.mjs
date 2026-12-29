import { randomBytes } from 'node:crypto';
import { existsSync, readFileSync, writeFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { parseEnv } from 'node:util';

function encryptionRing() {
  const ring = { active: 'local', keys: { local: randomBytes(32).toString('base64') } };
  return "'" + JSON.stringify(ring) + "'";
}

export function developmentEnvironment(template) {
  const removal = randomBytes(32).toString('base64url');
  let source = template;
  for (const [key, secret] of [
    ['KEYCLOAK_ACCOUNT_REMOVAL_SECRET', removal],
    ['AccountRemoval__ClientSecret', removal],
    ['DataExport__AuditWitnessKey', randomBytes(32).toString('base64')],
    ['DataExport__KeyRing', encryptionRing()],
    ['InvitationEmail__KeyRing', encryptionRing()],
  ]) {
    const assignment = new RegExp('^[ \\t]*(?:export[ \\t]+)?' + key + '[ \\t]*=.*$', 'gm');
    const matches = [...source.matchAll(assignment)];
    if (matches.length !== 1 || matches[0][0] !== key + '=')
      throw new Error('Development configuration requires one blank template field for ' + key);
    source = source.replace(assignment, key + '=' + secret);
  }
  return source;
}

export function createDevelopmentEnvironment(file, template, preflight) {
  if (existsSync(file)) return;
  const source = developmentEnvironment(readFileSync(template, 'utf8'));
  preflight?.(source);
  try {
    writeFileSync(file, source, { flag: 'wx', mode: 0o600 });
  } catch (error) {
    if (error?.code !== 'EEXIST') throw error;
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
