import assert from 'node:assert/strict';
import test from 'node:test';
import { randomBytes, randomUUID } from 'node:crypto';
import { copyFileSync, linkSync, mkdirSync, mkdtempSync, readdirSync, readFileSync, rmSync, statSync, symlinkSync, writeFileSync } from 'node:fs';
import { spawnSync } from 'node:child_process';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { parseEnv } from 'node:util';
import { createDevelopmentEnvironment, developmentEnvironment } from './development-env.mjs';
import { readComposeEnvironmentFile } from './compose.mjs';
import { publicApiEnvironment } from './public-runtime.mjs';
import { auditWitnessEnvironment, developmentSeederRuntimeEnvironment, publicSeederEnvironment, validAuditWitnessKey } from './demo-database.mjs';

// Per-run synthetic credentials exercise byte-preserving runtime transport;
// they are never usable against a database or published as a credential fixture.
const credentialCanary = randomUUID();
const connection = (database, application) => Object.entries({
  Host: 'selected', Database: database, Username: 'learnstack_app',
  Password: credentialCanary, 'Application Name': application,
}).map(([key, value]) => `${key}="${value.replaceAll('"', '""')}"`).join(';');

const selected = {
  ConnectionStrings__Default: connection('business', 'selected runtime'),
  Identity__AuthorityId: '01930000-0000-7000-8000-000000009001',
  Authentication__Tenant__Issuer: 'http://localhost:8080/realms/learnstack',
};
const hostileAmbient = {
  PATH: '/owned/bin', HTTPS_PROXY: 'http://owned-proxy', SSL_CERT_FILE: '/owned/trust.pem',
  ConnectionStrings__Default: 'unselected-private',
  ConnectionStrings__Migration: 'migration-private',
  DataExport__AuditWitnessKey: 'unselected-witness-private',
  ConnectionStrings__PlatformAdmin: 'platform-private',
  ConnectionStrings__OutboxDispatcher: 'dispatcher-private',
  ConnectionStrings__IdentityAuthorization: 'unselected-authorization-private',
  ConnectionStrings__AuthorizationEvidence: 'unselected-evidence-private',
  ConnectionStrings__IdentityIngress: 'unselected-ingress-private',
  IdentityEvents__ClientSecret: 'unselected-provider-reader-private', IdentityEvents__RealmId: 'unselected-realm',
  Identity__AuthorityId: 'unselected-identity', Authentication__Tenant__Issuer: 'unselected-issuer',
  Deployment__Mode: 'SaaS', KEYCLOAK_ADMIN_PASSWORD: 'provider-private',
  DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER: '0', MSBUILDDISABLENODEREUSE: '0',
  MSBUILDUNSELECTED: 'private-unselected',
};

test('restore/build environment carries process prerequisites and no runtime authority or credentials', () => {
  assert.deepEqual(publicSeederEnvironment(undefined, hostileAmbient), {
    PATH: '/owned/bin', HTTPS_PROXY: 'http://owned-proxy', SSL_CERT_FILE: '/owned/trust.pem',
    DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER: '1', MSBUILDDISABLENODEREUSE: '1',
  });
});

test('owned Development runtime carries selected app connection and authority without importing ambient credentials', () => {
  assert.deepEqual(developmentSeederRuntimeEnvironment(selected, hostileAmbient), {
    PATH: '/owned/bin', HTTPS_PROXY: 'http://owned-proxy', SSL_CERT_FILE: '/owned/trust.pem',
    DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER: '1', MSBUILDDISABLENODEREUSE: '1',
    ...selected, Deployment__Mode: 'Development',
  });
});

test('runtime preserves both selected auxiliary strings exactly and never exposes them in diagnostics', () => {
  const pair = {
    ConnectionStrings__IdentityAuthorization: connection('learnstack_identity_authorization', 'authorization; "quoted"'),
    ConnectionStrings__AuthorizationEvidence: connection('learnstack_authorization_evidence', 'evidence; "quoted"'),
  };
  const environment = developmentSeederRuntimeEnvironment({ ...selected, ...pair }, hostileAmbient);
  for (const [key, value] of Object.entries(pair)) assert.equal(environment[key], value);
  for (const key of Object.keys(pair)) {
    assert.throws(() => developmentSeederRuntimeEnvironment({ ...selected, [key]: pair[key] }, hostileAmbient),
      error => !error.message.includes(credentialCanary) && !error.message.includes(pair[key]));
  }
});

for (const key of Object.keys(selected)) {
  test(`runtime refuses absent selected ${key} without an ambient fallback`, () => {
    const missing = { ...selected };
    delete missing[key];
    assert.throws(() => developmentSeederRuntimeEnvironment(missing, hostileAmbient));
  });
}

const template = new URL('../.env.example', import.meta.url);
const randomKey = () => randomBytes(32).toString('base64');
const ring = keys => JSON.stringify({ active: 'active', keys });

test('make retries an interrupted publication without replacing or regenerating the private file', t => {
  const root = mkdtempSync(join(tmpdir(), 'learnstack-publication-'));
  t.after(() => rmSync(root, { recursive: true, force: true }));
  mkdirSync(join(root, 'scripts'));
  for (const name of ['Makefile', '.env.example', 'scripts/development-env.mjs'])
    copyFileSync(new URL('../' + name, import.meta.url), join(root, name));
  const file = join(root, '.env');
  writeFileSync(join(root, 'interrupt.cjs'), `
    const fs = require('node:fs');
    const link = fs.linkSync;
    fs.linkSync = (...args) => { link(...args); process.exit(79); };
  `);
  const run = (name, args) => spawnSync(name, args, {
    cwd: root, env: { PATH: process.env.PATH }, encoding: 'utf8', timeout: 10000,
  });
  assert.equal(run(process.execPath, ['--require', './interrupt.cjs', 'scripts/development-env.mjs']).status, 79);
  const original = statSync(file);
  assert.equal(original.nlink, 2);
  const bytes = readFileSync(file);
  assert.throws(() => readComposeEnvironmentFile(file), { reason: 'private_file' });
  for (let pass = 0; pass < 2; pass++) {
    assert.equal(run('make', ['.env']).status, 0);
    const current = statSync(file);
    assert.equal(current.ino, original.ino);
    assert.equal(current.nlink, 1);
    assert.equal(current.mode & 0o777, 0o600);
    assert.ok(bytes.equals(Buffer.from(readComposeEnvironmentFile(file))));
    assert.ok(!readdirSync(root).some(name => name.startsWith('.env.setup-')));
  }
});

test('recovery never removes a foreign link or follows a staging symlink', t => {
  const root = mkdtempSync(join(tmpdir(), 'learnstack-foreign-link-'));
  t.after(() => rmSync(root, { recursive: true, force: true }));
  const file = join(root, '.env');
  const foreign = join(root, 'other');
  const alias = join(foreign, 'candidate');
  mkdirSync(foreign, { mode: 0o700 });
  writeFileSync(file, credentialCanary, { mode: 0o600 });
  linkSync(file, alias);
  symlinkSync(foreign, join(root, '.env.setup-AbCd12'));
  const unrelated = mkdtempSync(join(root, '.env.setup-'));
  writeFileSync(join(unrelated, 'candidate'), 'different', { mode: 0o600 });
  createDevelopmentEnvironment(file, template);
  assert.equal(statSync(file).nlink, 2);
  assert.ok(readFileSync(alias, 'utf8') === credentialCanary);
  assert.equal(readFileSync(join(unrelated, 'candidate'), 'utf8'), 'different');
  assert.throws(() => readComposeEnvironmentFile(file), { reason: 'private_file' });
});

test('a symlinked environment CLI creates private local API settings once and leaves existing custody untouched', t => {
  const root = mkdtempSync(join(tmpdir(), 'learnstack-development-env-'));
  t.after(() => rmSync(root, { recursive: true, force: true }));
  copyFileSync(template, join(root, '.env.example'));
  const file = join(root, '.env');
  const alias = join(root, 'create.mjs');
  symlinkSync(fileURLToPath(new URL('./development-env.mjs', import.meta.url)), alias);
  const run = () => {
    const result = spawnSync(process.execPath, [alias], { cwd: root, env: {}, encoding: 'utf8', timeout: 5000 });
    assert.equal(result.status, 0);
    assert.equal(result.stdout + result.stderr, '');
  };
  run();
  const source = readFileSync(file, 'utf8');
  assert.equal(statSync(file).mode & 0o777, 0o600);
  const values = parseEnv(source);
  const witness = auditWitnessEnvironment(source, values, {});
  const api = publicApiEnvironment(values, { apiOrigin: values.LEARNSTACK_PUBLIC_API_ORIGIN, secret: randomUUID() }, {});
  assert.ok(api.DataExport__AuditWitnessKey === witness.DataExport__AuditWitnessKey);
  const distinct = new Set([witness.DataExport__AuditWitnessKey]);
  const next = parseEnv(developmentEnvironment(readFileSync(template, 'utf8')));
  for (const key of ['DataExport__KeyRing', 'InvitationEmail__KeyRing']) {
    assert.ok(values[key] && values[key] === api[key] && values[key] !== next[key]);
    const { active, keys } = JSON.parse(api[key]);
    const bytes = Buffer.from(keys[active], 'base64');
    assert.equal(bytes.length, 32);
    distinct.add(bytes.toString('base64'));
    assert.equal(developmentSeederRuntimeEnvironment(values, values)[key], undefined);
    assert.equal(witness[key], undefined);
  }
  assert.equal(distinct.size, 3);
  for (const name of ['KEYCLOAK_DEMO_PASSWORD', 'KEYCLOAK_HUB_DEMO_PASSWORD', 'KEYCLOAK_API_CLIENT_SECRET']) {
    assert.ok(values[name] && values[name] !== next[name]);
    distinct.add(values[name]);
  }
  assert.equal(distinct.size, 6);
  assert.equal(api.InvitationEmail__Smtp__Host, '127.0.0.1');
  assert.equal(api.InvitationEmail__Smtp__Port, '1025');
  assert.equal(api.InvitationEmail__Smtp__Tls, 'DevelopmentPlaintext');
  assert.equal(api.InvitationEmail__Smtp__Username, undefined);
  assert.equal(api.InvitationEmail__Smtp__Password, undefined);
  assert.equal(api.Identity__SelfBootstrap__Enabled, undefined);
  assert.equal(api.Identity__NativeSession__CurrentSecret, undefined);
  run();
  assert.ok(source === readFileSync(file, 'utf8'));
});

test('a signing key remains separate from active and retained keys in both encryption rings', () => {
  const signing = randomKey();
  const first = randomKey();
  const second = randomKey();
  const valid = ring({ active: first, previous: second });
  const alternate = ring({ active: randomKey() });
  assert.ok(validAuditWitnessKey(signing, valid, alternate));
  const labels = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/';
  const equivalent = signing.slice(0, -2) + labels[labels.indexOf(signing.at(-2)) + 1] + '=';
  for (const invalid of [
    ring({ active: signing }), ring({ active: first, old: equivalent }), ring({ active: first, old: signing }),
    ring({ active: first, old: first }), ring({ active: first, 'bad key': second }),
    valid.replace('"active":', '"active":"other","active":'), valid.replace('{"active"', '{"extra":true,"active"'),
    ring({ active: first, one: second, two: randomKey(), three: randomKey(), four: randomKey() }),
    ring({ active: first.substring(1) }), JSON.stringify({ keys: { active: first } }),
    ring({ inactive: first }), '{' + signing,
  ]) {
    assert.equal(validAuditWitnessKey(signing, invalid, alternate), false);
    assert.equal(validAuditWitnessKey(signing, alternate, invalid), false);
  }
  assert.equal(validAuditWitnessKey(signing, valid, ring({ active: second })), false);
  const source = 'DataExport__AuditWitnessKey=' + signing + '\nDataExport__KeyRing=' + valid;
  const unsafe = ring({ active: randomKey(), retired: signing });
  for (const [ambient, web] of [[{ InvitationEmail__KeyRing: unsafe }, ''], [{}, 'InvitationEmail__KeyRing=' + unsafe]])
    assert.throws(() => auditWitnessEnvironment(source, parseEnv(source), ambient, web),
      error => !error.message.includes(signing));
});

test('ambiguous and nonempty ring template fields fail closed without exposing private values', () => {
  const source = readFileSync(template, 'utf8');
  const canary = randomKey();
  for (const key of ['DataExport__KeyRing', 'InvitationEmail__KeyRing']) {
    for (const invalid of [source.replace(key + '=\n', ''), source.replace(key + '=\n', key + '=' + canary + '\n'),
      source + '\nexport ' + key + '=' + canary])
      assert.throws(() => developmentEnvironment(invalid), error => !error.message.includes(canary));
  }
});
