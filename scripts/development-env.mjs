import { randomBytes } from 'node:crypto';
import { existsSync, readFileSync, writeFileSync } from 'node:fs';
import { pathToFileURL } from 'node:url';

export function developmentEnvironment(template) {
  const secret = randomBytes(32).toString('base64url');
  let source = template;
  for (const key of ['KEYCLOAK_ACCOUNT_REMOVAL_SECRET', 'AccountRemoval__ClientSecret']) {
    const assignment = new RegExp('^' + key + '=([^\\r\\n]*)$', 'gm');
    const matches = [...source.matchAll(assignment)];
    if (matches.length !== 1 || matches[0][1] !== '')
      throw new Error('Development account removal requires one blank template field for ' + key);
    source = source.replace(assignment, key + '=' + secret);
  }
  return source;
}

export function createDevelopmentEnvironment(file, template) {
  if (existsSync(file)) return;
  const source = developmentEnvironment(readFileSync(template, 'utf8'));
  try {
    writeFileSync(file, source, { flag: 'wx', mode: 0o600 });
  } catch (error) {
    if (error?.code !== 'EEXIST') throw error;
  }
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  createDevelopmentEnvironment('.env', '.env.example');
}
