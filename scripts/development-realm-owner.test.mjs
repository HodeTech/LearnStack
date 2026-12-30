import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import {
  chmod, link, lstat, mkdir, mkdtemp, open, readFile, readdir, rm, symlink, unlink, utimes, writeFile,
} from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { parseEnv } from 'node:util';
import test from 'node:test';
import { composeSelection } from './compose.mjs';
import { RealmError, realmFailure } from './development-realm-errors.mjs';
import {
  accountRemovalEnvironment, acquireRealmLock, federationAdminEnvironment, readRealmEnvironmentFile, realmCredentials, realmEnvironment, seedAuthorityEnvironment, validateLocalDockerContext, validateRealmModel, validateRealmTarget,
} from './development-realm-owner.mjs';

const keys = ['KEYCLOAK_ADMIN', 'KEYCLOAK_ADMIN_PASSWORD', 'KEYCLOAK_WEB_CLIENT_SECRET'];
const values = {
  KEYCLOAK_ADMIN: 'synthetic-admin',
  KEYCLOAK_ADMIN_PASSWORD: 'synthetic-private-password-82b1',
  KEYCLOAK_WEB_CLIENT_SECRET: 'synthetic-private-web-secret-82b1',
};
const source = keys.map((key) => `${key}=${values[key]}`).join('\n');
const authoritySource = 'Identity__AuthorityId=01930000-0000-7000-8000-000000009001\nAuthentication__Tenant__Issuer=http://localhost:8080/realms/learnstack\n';

test('seed authority is an explicit exact selected pair and never a generated fallback', () => {
  assert.deepEqual(seedAuthorityEnvironment(authoritySource, {}), {
    Identity__AuthorityId: '01930000-0000-7000-8000-000000009001',
    Authentication__Tenant__Issuer: 'http://localhost:8080/realms/learnstack',
  });
  assert.throws(() => seedAuthorityEnvironment('', {}), refusal());
  assert.throws(() => seedAuthorityEnvironment(authoritySource, { Identity__AuthorityId: values.KEYCLOAK_ADMIN_PASSWORD }), refusal());
});

for (const change of [
  value => value.replace(/^Identity__AuthorityId=.*\n/, ''),
  value => value.replace(/Authentication__Tenant__Issuer=.*\n/, ''),
  value => value.replace('01930000-0000-7000-8000-000000009001', '00000000-0000-0000-0000-000000000000'),
  value => value.replace('localhost', '127.0.0.1'),
  value => value + 'Identity__AuthorityId=01930000-0000-7000-8000-000000009001\n',
  value => value + 'export Authentication__Tenant__Issuer=http://localhost:8080/realms/learnstack\n',
]) {
  test(`seed authority refuses missing, conflicting, alias or duplicate configuration ${change.toString()}`, () => {
    assert.throws(() => seedAuthorityEnvironment(change(authoritySource), {}), refusal());
  });
}

function refusal(stage = 'preflight', reason = 'configuration') {
  return (error) => {
    assert.ok(error instanceof RealmError);
    assert.equal(realmFailure(error), `realm: ${stage}/${reason}`);
    for (const value of Object.values(values)) assert.ok(!error.message.includes(value));
    return true;
  };
}

const federationKey = 'KEYCLOAK_FEDERATION_ADMIN_SECRET';
const federationValue = 'synthetic-federation-secret-82b1';
const federationFile = (...lines) => lines.join('\n');
const withFederation = value => federationFile(source, `${federationKey}=${value}`);

// A federation refusal must never echo a private value, whichever credential it concerns.
function federationRefusal(reason = 'configuration', ...secretsToHide) {
  return error => {
    assert.ok(error instanceof RealmError);
    assert.equal(error.stage, 'preflight');
    assert.equal(error.reason, reason);
    assert.equal(realmFailure(error), `realm: preflight/${reason}`);
    for (const value of [...Object.values(values), federationValue, ...secretsToHide])
      assert.ok(!error.message.includes(value));
    return true;
  };
}

test('the federation admin secret is returned when it is the one distinct, valid assignment', () => {
  assert.equal(federationAdminEnvironment(withFederation(federationValue), {}), federationValue);
  assert.equal(federationAdminEnvironment(withFederation(federationValue), { [federationKey]: federationValue }), federationValue);
});

test('a missing federation admin secret refuses with the dedicated code at preflight', () => {
  assert.throws(() => federationAdminEnvironment(source, {}), federationRefusal('missing_federation_secret'));
  assert.throws(() => federationAdminEnvironment('', {}), federationRefusal('missing_federation_secret'));
  // An ambient value alone never stands in for the selected private file.
  assert.throws(() => federationAdminEnvironment(source, { [federationKey]: federationValue }),
    federationRefusal('missing_federation_secret'));
});

test('a duplicated, exported or indented federation admin assignment refuses configuration', () => {
  const other = 'synthetic-federation-other-82b1';
  for (const second of [`${federationKey}=${other}`, `export ${federationKey}=${other}`, ` ${federationKey}=${other}`,
    `${federationKey} = ${other}`, `\texport\t${federationKey}=${other}`])
    assert.throws(() => federationAdminEnvironment(federationFile(withFederation(federationValue), second), {}),
      federationRefusal('configuration', other), second);
  for (const alias of [`export ${federationKey}=${federationValue}`, ` ${federationKey}=${federationValue}`,
    `${federationKey} = ${federationValue}`])
    assert.throws(() => federationAdminEnvironment(federationFile(source, alias), {}), federationRefusal(), alias);
});

test('an empty or whitespace-only federation admin secret refuses', () => {
  for (const value of ['', '   ', '""', '"                "'])
    assert.throws(() => federationAdminEnvironment(withFederation(value), {}), federationRefusal(), JSON.stringify(value));
});

test('the federation admin secret needs at least 16 characters', () => {
  assert.throws(() => federationAdminEnvironment(withFederation('f'.repeat(15)), {}), federationRefusal());
  assert.equal(federationAdminEnvironment(withFederation('f'.repeat(16)), {}), 'f'.repeat(16));
});

test('the federation admin secret is bounded at 1,024 UTF-8 bytes, not characters', () => {
  assert.equal(federationAdminEnvironment(withFederation('f'.repeat(1024)), {}), 'f'.repeat(1024));
  assert.throws(() => federationAdminEnvironment(withFederation('f'.repeat(1025)), {}), federationRefusal());
  // 512 two-byte characters are exactly 1,024 bytes; 513 exceed it although far below 1,024 characters.
  const edge = '\u00e9'.repeat(512);
  assert.equal(Buffer.byteLength(edge, 'utf8'), 1024);
  assert.equal(federationAdminEnvironment(withFederation(edge), {}), edge);
  assert.throws(() => federationAdminEnvironment(withFederation('\u00e9'.repeat(513)), {}), federationRefusal());
  assert.throws(() => federationAdminEnvironment(withFederation(`${'f'.repeat(1023)}\u00e9`), {}), federationRefusal());
});

test('the masked literal and a ${ vault reference are refused as the federation admin secret', () => {
  assert.throws(() => federationAdminEnvironment(withFederation('**********'), {}), federationRefusal());
  assert.throws(() => federationAdminEnvironment(withFederation('${vault.federation-secret-value}'), {}), federationRefusal());
  assert.throws(() => federationAdminEnvironment(withFederation("'${vault.federation-secret-value}'"), {}), federationRefusal());
  // Neither rule is a substring test: the same text inside a longer value is plain data.
  assert.equal(federationAdminEnvironment(withFederation('prefix-**********-suffix'), {}), 'prefix-**********-suffix');
});

test('CR, LF and NUL inside the federation admin secret are refused', () => {
  // node:util parseEnv drops a bare CR and folds CRLF to LF, so CR reaches the guard only as the LF it becomes.
  for (const value of ['"synthetic-federation\nsecret-82b1"', '"synthetic-federation\r\nsecret-82b1"'])
    assert.throws(() => federationAdminEnvironment(withFederation(value), {}), federationRefusal(), JSON.stringify(value));
  assert.throws(() => federationAdminEnvironment(withFederation('synthetic-federation\0secret-82b1'), {}), federationRefusal());
});

test('the federation admin secret is distinct from every other private credential', () => {
  const events = 'synthetic-event-reader-secret-82b1';
  for (const [name, value] of [['KEYCLOAK_WEB_CLIENT_SECRET', values.KEYCLOAK_WEB_CLIENT_SECRET],
    ['KEYCLOAK_ADMIN_PASSWORD', values.KEYCLOAK_ADMIN_PASSWORD], ['IdentityEvents__ClientSecret', events]]) {
    assert.throws(() => federationAdminEnvironment(federationFile(source, `IdentityEvents__ClientSecret=${events}`,
      `${federationKey}=${value}`), {}), federationRefusal('configuration', events), name);
  }
  assert.equal(federationAdminEnvironment(federationFile(source, `IdentityEvents__ClientSecret=${events}`,
    `${federationKey}=${federationValue}`), {}), federationValue);
});

test('Federation__ClientSecret in the same file must equal the federation admin secret', () => {
  const api = 'synthetic-api-federation-secret-82b1';
  assert.throws(() => federationAdminEnvironment(federationFile(withFederation(federationValue), `Federation__ClientSecret=${api}`), {}),
    federationRefusal('configuration', api));
  assert.equal(federationAdminEnvironment(federationFile(withFederation(federationValue),
    `Federation__ClientSecret=${federationValue}`), {}), federationValue);
});

test('an inherited federation admin secret may only repeat the selected file value', () => {
  const ambient = 'synthetic-ambient-federation-82b1';
  assert.throws(() => federationAdminEnvironment(withFederation(federationValue), { [federationKey]: ambient }),
    federationRefusal('configuration', ambient));
  assert.equal(federationAdminEnvironment(withFederation(federationValue), { [federationKey]: federationValue }), federationValue);
});

const removalKey = 'KEYCLOAK_ACCOUNT_REMOVAL_SECRET';
const removalValue = 'synthetic-account-removal-secret-82b1';
const withRemoval = value => federationFile(source, `${removalKey}=${value}`);

// A removal refusal must never echo a private value, whichever credential it concerns.
function removalRefusal(reason = 'configuration', ...secretsToHide) {
  return error => {
    assert.ok(error instanceof RealmError);
    assert.equal(error.stage, 'preflight');
    assert.equal(error.reason, reason);
    assert.equal(realmFailure(error), `realm: preflight/${reason}`);
    for (const value of [...Object.values(values), removalValue, ...secretsToHide])
      assert.ok(!error.message.includes(value));
    return true;
  };
}

test('the account removal secret is returned when it is the one distinct, valid assignment', () => {
  assert.equal(accountRemovalEnvironment(withRemoval(removalValue), {}), removalValue);
  assert.equal(accountRemovalEnvironment(withRemoval(removalValue), { [removalKey]: removalValue }), removalValue);
});

test('a missing account removal secret refuses with the dedicated code at preflight', () => {
  assert.throws(() => accountRemovalEnvironment(source, {}), removalRefusal('missing_account_removal_secret'));
  assert.throws(() => accountRemovalEnvironment('', {}), removalRefusal('missing_account_removal_secret'));
  assert.throws(() => accountRemovalEnvironment(source, { [removalKey]: removalValue }), removalRefusal('missing_account_removal_secret'));
  // The federation secret alone never stands in for it.
  assert.throws(() => accountRemovalEnvironment(withFederation(federationValue), {}), removalRefusal('missing_account_removal_secret'));
});

test('a duplicated, exported or indented account removal assignment refuses configuration', () => {
  const other = 'synthetic-removal-other-82b1';
  for (const second of [`${removalKey}=${other}`, `export ${removalKey}=${other}`, ` ${removalKey}=${other}`,
    `${removalKey} = ${other}`, `\texport\t${removalKey}=${other}`])
    assert.throws(() => accountRemovalEnvironment(federationFile(withRemoval(removalValue), second), {}),
      removalRefusal('configuration', other), second);
  for (const alias of [`export ${removalKey}=${removalValue}`, ` ${removalKey}=${removalValue}`, `${removalKey} = ${removalValue}`])
    assert.throws(() => accountRemovalEnvironment(federationFile(source, alias), {}), removalRefusal(), alias);
});

test('an empty, short, masked, vault-reference or control-character account removal secret refuses', () => {
  for (const value of ['', '   ', '""', '"                "', 'r'.repeat(15), '**********', '${vault.removal-secret-value}',
    "'${vault.removal-secret-value}'", '"synthetic-removal\nsecret-82b1"', 'synthetic-removal\0secret-82b1'])
    assert.throws(() => accountRemovalEnvironment(withRemoval(value), {}), removalRefusal(), JSON.stringify(value));
  assert.equal(accountRemovalEnvironment(withRemoval('r'.repeat(16)), {}), 'r'.repeat(16));
  assert.equal(accountRemovalEnvironment(withRemoval('prefix-**********-suffix'), {}), 'prefix-**********-suffix');
});

test('the account removal secret is bounded at 256 UTF-8 bytes, not characters', () => {
  assert.equal(accountRemovalEnvironment(withRemoval('r'.repeat(256)), {}), 'r'.repeat(256));
  assert.throws(() => accountRemovalEnvironment(withRemoval('r'.repeat(257)), {}), removalRefusal());
  const edge = '\u00e9'.repeat(128);
  assert.equal(accountRemovalEnvironment(withRemoval(edge), {}), edge);
  assert.throws(() => accountRemovalEnvironment(withRemoval('\u00e9'.repeat(129)), {}), removalRefusal());
});

test('the account removal secret is distinct from every other private credential, the federation admin secret included', () => {
  const events = 'synthetic-event-reader-secret-82b1';
  for (const [name, value] of [['KEYCLOAK_WEB_CLIENT_SECRET', values.KEYCLOAK_WEB_CLIENT_SECRET],
    ['KEYCLOAK_ADMIN_PASSWORD', values.KEYCLOAK_ADMIN_PASSWORD], ['IdentityEvents__ClientSecret', events],
    [federationKey, federationValue]]) {
    assert.throws(() => accountRemovalEnvironment(federationFile(source, `IdentityEvents__ClientSecret=${events}`,
      `${federationKey}=${federationValue}`, `${removalKey}=${value}`), {}), removalRefusal('configuration', events, federationValue), name);
  }
  assert.equal(accountRemovalEnvironment(federationFile(source, `IdentityEvents__ClientSecret=${events}`,
    `${federationKey}=${federationValue}`, `${removalKey}=${removalValue}`), {}), removalValue);
  // Symmetric: the federation secret refuses to equal the removal secret too.
  assert.throws(() => federationAdminEnvironment(federationFile(source, `${removalKey}=${removalValue}`,
    `${federationKey}=${removalValue}`), {}), federationRefusal('configuration', removalValue));
});

test('AccountRemoval__ClientSecret in the same file must equal the account removal secret', () => {
  const api = 'synthetic-api-removal-secret-82b1';
  assert.throws(() => accountRemovalEnvironment(federationFile(withRemoval(removalValue), `AccountRemoval__ClientSecret=${api}`), {}),
    removalRefusal('configuration', api));
  assert.equal(accountRemovalEnvironment(federationFile(withRemoval(removalValue),
    `AccountRemoval__ClientSecret=${removalValue}`), {}), removalValue);
});

test('an inherited account removal secret may only repeat the selected file value', () => {
  const ambient = 'synthetic-ambient-removal-82b1';
  assert.throws(() => accountRemovalEnvironment(withRemoval(removalValue), { [removalKey]: ambient }), removalRefusal('configuration', ambient));
  assert.equal(accountRemovalEnvironment(withRemoval(removalValue), { [removalKey]: removalValue }), removalValue);
});

const serviceValues = {
  ...values,
  KEYCLOAK_DEMO_PASSWORD: 'synthetic-demo-private',
  KEYCLOAK_HUB_DEMO_PASSWORD: 'synthetic-operator-private',
  KEYCLOAK_API_CLIENT_SECRET: 'synthetic-service-private',
  KEYCLOAK_FEDERATION_ADMIN_SECRET: federationValue,
  KEYCLOAK_ACCOUNT_REMOVAL_SECRET: removalValue,
};
const selectedFile = input => Object.entries(input).map(([name, value]) => name + '=' + value).join('\n');
const fullFile = { ...serviceValues, IdentityEvents__ClientSecret: 'synthetic-event-private' };

for (const [name, value] of [['Federation__ClientSecret', federationValue], ['AccountRemoval__ClientSecret', removalValue]]) {
  test(`${name} is one exact assignment and agrees across selected, process and local projection sources`, () => {
    const base = selectedFile(fullFile);
    const entry = name + '=' + value;
    const other = name + '=synthetic-other-counterpart';
    for (const raw of [value, "'" + value + "'", '"' + value + '"']) {
      const line = name + '=' + raw;
      assert.ok(realmCredentials(base + '\n' + line, { [name]: value }, line));
    }
    assert.throws(() => realmCredentials(base, { [name]: 'synthetic-other-counterpart' }), refusal());
    for (const raw of [other, other + '\n' + entry, 'export ' + entry, entry + ' ', entry + ' # comment', entry + '\n' + entry]) {
      assert.throws(() => realmCredentials(base + '\n' + raw, {}), refusal());
      assert.throws(() => realmCredentials(base, {}, raw), refusal());
    }
  });
}

test('each private import credential is required even if a process override exists', () => {
  for (const key of ['KEYCLOAK_DEMO_PASSWORD', 'KEYCLOAK_HUB_DEMO_PASSWORD', 'KEYCLOAK_API_CLIENT_SECRET']) {
    const legacy = { ...fullFile };
    delete legacy[key];
    assert.throws(() => realmCredentials(selectedFile(legacy), {}), refusal());
    assert.throws(() => realmCredentials(selectedFile(legacy), { [key]: fullFile[key] }), refusal());
    for (const name of Object.keys(legacy).filter(name => name !== 'KEYCLOAK_ADMIN'))
      assert.throws(() => realmCredentials(selectedFile({ ...fullFile, [name]: fullFile[key] }), {}), refusal());
  }
});

function target() {
  const id = 'a'.repeat(64);
  const environment = {
    KC_BOOTSTRAP_ADMIN_USERNAME: values.KEYCLOAK_ADMIN,
    KC_BOOTSTRAP_ADMIN_PASSWORD: values.KEYCLOAK_ADMIN_PASSWORD,
    ...Object.fromEntries(Object.entries(serviceValues).filter(([name]) => !name.startsWith('KEYCLOAK_ADMIN'))),
  };
  return {
    selected: { project: 'selected-development' },
    model: {
      name: 'selected-development',
      services: {
        keycloak: { image: 'quay.io/keycloak/keycloak:26.7.5@sha256:37dbaf6f0722c9ec246335f36e1ef8b2e6cb960f7c27e0d8c615121a3d475a85', environment },
      },
    },
    containers: [id],
    inspected: {
      Id: id,
      Config: {
        Image: 'quay.io/keycloak/keycloak:26.7.5@sha256:37dbaf6f0722c9ec246335f36e1ef8b2e6cb960f7c27e0d8c615121a3d475a85',
        Labels: {
          'com.docker.compose.project': 'selected-development',
          'com.docker.compose.service': 'keycloak',
        },
        Env: Object.entries(environment).map(([key, value]) => `${key}=${value}`),
      },
      State: { Running: true },
      NetworkSettings: { Ports: { '8080/tcp': [{ HostIp: '127.0.0.1', HostPort: '8080' }] } },
    },
    context: [{ Endpoints: { docker: { Host: 'unix:///var/run/docker.sock' } } }],
  };
}

function validate(f) {
  return validateRealmTarget(f.selected, f.model, f.containers, f.inspected, f.context, serviceValues);
}

const warmProject = 'selected-development';
const retainKey = 'LEARNSTACK_RETAIN_IMPORTED_REALMS';
const historic = { ...fullFile, KEYCLOAK_HUB_DEMO_PASSWORD: fullFile.KEYCLOAK_DEMO_PASSWORD };
const selectedHistoric = selectedFile({ ...historic, [retainKey]: warmProject });

test('direct Compose startup and seed agree on separate import credentials', async t => {
  const root = await directory(t);
  const file = join(root, '.env');
  const launch = ['up', '-d'];
  const env = { LEARNSTACK_COMPOSE_PROJECT: warmProject };
  await writeFile(file, selectedFile(fullFile), { mode: 0o600 });
  for (const mode of ['dev', 'e2e']) assert.doesNotThrow(() => composeSelection(mode, env, root, launch));
  for (const key of ['KEYCLOAK_DEMO_PASSWORD', 'KEYCLOAK_HUB_DEMO_PASSWORD', 'KEYCLOAK_API_CLIENT_SECRET']) {
    for (const name of Object.keys(fullFile).filter(name => name !== key && name !== 'KEYCLOAK_ADMIN')) {
      const duplicate = selectedFile({ ...fullFile, [key]: "'" + fullFile[name] + "'" });
      await writeFile(file, duplicate);
      assert.throws(() => realmCredentials(duplicate, {}), refusal());
      assert.throws(() => composeSelection('dev', env, root, launch), refusal());
      assert.throws(() => composeSelection('dev', env, root, ['--profile', 'gated', ...launch]), refusal());
      assert.throws(() => composeSelection('e2e', env, root, launch), refusal());
      assert.doesNotThrow(() => composeSelection('dev', env, root, ['--profile', '*', 'down']));
    }
  }
  await writeFile(file, selectedFile({ ...historic, [retainKey]: warmProject,
    KEYCLOAK_API_CLIENT_SECRET: historic.KEYCLOAK_DEMO_PASSWORD }));
  assert.throws(() => composeSelection('dev', env, root, launch), refusal());
  const reference = '$KEYCLOAK_DEMO_PASSWORD';
  for (const spelling of [reference, '"' + reference + '"']) {
    await writeFile(file, selectedFile({ ...fullFile, KEYCLOAK_API_CLIENT_SECRET: spelling }));
    assert.throws(() => composeSelection('dev', env, root, launch), refusal());
  }
  await writeFile(file, selectedFile({ ...fullFile, KEYCLOAK_API_CLIENT_SECRET: "'" + reference + "'" }));
  assert.doesNotThrow(() => composeSelection('dev', env, root, launch));
});

test('only the rendered Compose model doubles literal dollars in import credentials', () => {
  const literal = 'synthetic$VALUE$$-check';
  const serialized = 'synthetic$$VALUE$$$$-check';
  const source = selectedFile({ ...fullFile, KEYCLOAK_DEMO_PASSWORD: "'" + literal + "'" });
  const { values } = realmCredentials(source, {});
  const f = target();
  const environment = f.model.services.keycloak.environment;
  const verify = () => validateRealmTarget(f.selected, f.model, f.containers, f.inspected, f.context, values);
  environment.KEYCLOAK_DEMO_PASSWORD = serialized;
  f.inspected.Config.Env = Object.entries(environment).map(([name, value]) => name + '=' + value);
  assert.throws(verify, refusal());
  f.inspected.Config.Env = f.inspected.Config.Env.map(entry =>
    entry.startsWith('KEYCLOAK_DEMO_PASSWORD=') ? 'KEYCLOAK_DEMO_PASSWORD=' + literal : entry);
  assert.doesNotThrow(verify);
  environment.KEYCLOAK_DEMO_PASSWORD = literal;
  assert.throws(() => validateRealmModel(f.model, values), refusal());
});

test('shared historical demo credentials require an exact private opt-in and unique client secrets', () => {
  const legacy = selectedFile(historic);
  assert.throws(() => realmCredentials(legacy, { [retainKey]: warmProject }), refusal());
  assert.throws(() => realmCredentials(selectedFile({ ...fullFile, [retainKey]: warmProject }), {}), refusal());
  const exact = retainKey + '=' + warmProject;
  for (const entry of [retainKey + '=', retainKey + '=invalid project', 'export ' + exact, exact + '\n' + exact])
    assert.throws(() => realmCredentials(legacy + '\n' + entry, {}), refusal());
  for (const name of ['KEYCLOAK_ADMIN_PASSWORD', 'KEYCLOAK_WEB_CLIENT_SECRET', 'KEYCLOAK_API_CLIENT_SECRET',
    'KEYCLOAK_ACCOUNT_REMOVAL_SECRET', 'KEYCLOAK_FEDERATION_ADMIN_SECRET', 'IdentityEvents__ClientSecret']) {
    const reused = { ...historic, [name]: historic.KEYCLOAK_DEMO_PASSWORD, [retainKey]: warmProject };
    assert.throws(() => realmCredentials(selectedFile(reused), {}), refusal());
  }
});

test('only the named development project may select the retained realm overlay', async t => {
  const root = await directory(t);
  const file = join(root, '.env');
  const env = { LEARNSTACK_COMPOSE_PROJECT: warmProject };
  await writeFile(file, selectedFile(historic), { mode: 0o600 });
  assert.throws(() => composeSelection('dev', { ...env, [retainKey]: warmProject }, root), refusal());
  await writeFile(file, selectedHistoric);
  for (const args of [['up', '-d'], ['config'], []]) {
    const choice = composeSelection('dev', env, root, args);
    assert.deepEqual(choice.args.slice(-2), ['-f', join(root, 'infra/compose/retained-realms.yml')]);
    assert.equal(choice.env[retainKey], undefined);
  }
  assert.throws(() => composeSelection('dev', {}, root), refusal());
  assert.throws(() => composeSelection('e2e', env, root), refusal());
  assert.doesNotThrow(() => composeSelection('dev', env, root, ['down']));
  await writeFile(file, selectedFile(fullFile));
  assert.equal(composeSelection('dev', env, root).args.at(-1), join(root, 'infra/compose/dev.yml'));
});

test('repeated warm validation requires import disabled on both model and running provider', async t => {
  const file = join(await directory(t), '.env');
  await writeFile(file, selectedHistoric, { mode: 0o600 });
  for (let pass = 0; pass < 2; pass++) {
    const { values } = realmCredentials(await readRealmEnvironmentFile(file), {});
    const f = target();
    const service = f.model.services.keycloak;
    service.environment.KEYCLOAK_HUB_DEMO_PASSWORD = values.KEYCLOAK_DEMO_PASSWORD;
    f.inspected.Config.Env = Object.entries(service.environment).map(([name, value]) => name + '=' + value);
    const verify = () => validateRealmTarget(f.selected, f.model, f.containers, f.inspected, f.context, values);
    service.command = ['start-dev', '--import-realm'];
    assert.throws(verify, refusal());
    service.command = ['start-dev'];
    f.inspected.Config.Cmd = ['start-dev', '--import-realm'];
    assert.throws(verify, refusal());
    f.inspected.Config.Cmd = ['start-dev'];
    assert.doesNotThrow(verify);
    assert.ok((await readFile(file, 'utf8')) === selectedHistoric);
  }
});

async function directory(t) {
  const path = await mkdtemp(join(tmpdir(), 'learnstack-realm-owner-test-'));
  await chmod(path, 0o700);
  t.after(() => rm(path, { recursive: true, force: true }));
  return path;
}

test('private environment is read from a regular owner-only file without changing it', async t => {
  const root = await directory(t);
  const file = join(root, 'private.env');
  await writeFile(file, source, { mode: 0o600 });
  assert.equal(await readRealmEnvironmentFile(file), source);
  assert.equal((await lstat(file)).mode & 0o777, 0o600);
  assert.equal(await readFile(file, 'utf8'), source);
});

for (const mode of [0o644, 0o620, 0o604]) {
  test(`private environment refuses shared mode ${mode.toString(8)} without repairing it`, async t => {
    const root = await directory(t);
    const file = join(root, 'private.env');
    await writeFile(file, source, { mode });
    await chmod(file, mode);
    await assert.rejects(readRealmEnvironmentFile(file), refusal('preflight', 'private_file'));
    assert.equal((await lstat(file)).mode & 0o777, mode);
    assert.equal(await readFile(file, 'utf8'), source);
    const result = spawnSync(process.execPath,
      [fileURLToPath(new URL('./compose.mjs', import.meta.url)), 'dev', 'config'], {
        env: { PATH: root, LEARNSTACK_COMPOSE_ENV_FILE: file },
        encoding: 'utf8', timeout: 5000,
      });
    assert.equal(result.error, undefined);
    assert.equal(result.status, 1);
    assert.equal(result.stdout, '');
    for (const text of ['realm: preflight/private_file', 'regular', 'single-link',
      'current user', 'owner-only', 'chmod 600']) assert.ok(result.stderr.includes(text));
    for (const value of [file, ...Object.values(values)]) assert.ok(!result.stderr.includes(value));
  });
}

test('private environment refuses symlinks, multiple links, directories and oversized files', async t => {
  const root = await directory(t);
  const file = join(root, 'private.env');
  await writeFile(file, source, { mode: 0o600 });
  const alias = join(root, 'alias');
  await symlink(file, alias);
  await assert.rejects(readRealmEnvironmentFile(alias), refusal('preflight', 'private_file'));
  await unlink(alias);
  await link(file, alias);
  await assert.rejects(readRealmEnvironmentFile(file), refusal('preflight', 'private_file'));
  await unlink(alias);
  await assert.rejects(readRealmEnvironmentFile(root), refusal('preflight', 'private_file'));
  await writeFile(file, 'x'.repeat(256 * 1024 + 1));
  await assert.rejects(readRealmEnvironmentFile(file), refusal());
});

test('private environment refuses a different owner before using its content', async t => {
  const root = await directory(t);
  const file = join(root, 'private.env');
  await writeFile(file, source, { mode: 0o600 });
  const uid = process.getuid();
  t.mock.method(process, 'getuid', () => uid + 1);
  await assert.rejects(readRealmEnvironmentFile(file), refusal('preflight', 'private_file'));
});

test('effective Docker host must agree with the inspected local context before stack work', () => {
  const context = target().context;
  assert.doesNotThrow(() => validateLocalDockerContext({}, context));
  assert.doesNotThrow(() => validateLocalDockerContext({ DOCKER_HOST: 'unix:///var/run/docker.sock' }, context));
  for (const environment of [
    { DOCKER_HOST: 'tcp://remote.invalid:2375' },
    { DOCKER_HOST: 'unix:///different-engine.sock' },
    { DOCKER_TLS_VERIFY: '1' }, { DOCKER_CERT_PATH: '/remote-certs' },
  ]) assert.throws(() => validateLocalDockerContext(environment, context), refusal());
});

test('the selected environment supplies exact private values and permits matching inheritance', () => {
  assert.deepEqual(realmEnvironment(source, {}), values);
  assert.deepEqual(realmEnvironment(source, { ...values, FOREIGN_SETTING: 'preserved' }), values);
  assert.ok(Object.isFrozen(realmEnvironment(source, {})));
});

test('private dotenv values remain literal data with no shell or variable evaluation', () => {
  const literal = '$(printf should-not-execute) `printf should-not-execute` ${HOME} $HOME ; value';
  const parsed = realmEnvironment(source.replace(values.KEYCLOAK_ADMIN_PASSWORD, `"${literal}"`), {});
  assert.equal(parsed.KEYCLOAK_ADMIN_PASSWORD, literal);
});

for (const key of keys) {
  test(`${key} refuses inherited disagreement, missing values and duplicate assignments`, () => {
    assert.throws(() => realmEnvironment(source, { [key]: 'different' }), refusal());
    assert.throws(
      () => realmEnvironment(source.split('\n').filter((line) => !line.startsWith(key + '=')).join('\n'), {}),
      refusal('preflight', key === 'KEYCLOAK_WEB_CLIENT_SECRET' ? 'missing_web_secret' : 'configuration'),
    );
    assert.throws(
      () => realmEnvironment(`${source}\n${key}=duplicate`, {}),
      refusal('preflight', key === 'KEYCLOAK_WEB_CLIENT_SECRET' ? 'missing_web_secret' : 'configuration'),
    );
  });
}

test('dotenv export and whitespace aliases cannot conceal duplicate private assignments', () => {
  for (const assignment of [
    'export KEYCLOAK_ADMIN_PASSWORD=conflicting',
    ' KEYCLOAK_ADMIN_PASSWORD=conflicting',
    'KEYCLOAK_ADMIN_PASSWORD = conflicting',
    '\texport\tKEYCLOAK_ADMIN_PASSWORD = conflicting',
  ]) assert.throws(() => realmEnvironment(`${source}\n${assignment}`, {}), refusal());
  for (const assignment of [
    'export KEYCLOAK_ADMIN_PASSWORD=single',
    ' KEYCLOAK_ADMIN_PASSWORD=single',
  ]) assert.throws(
    () => realmEnvironment(source.replace(`KEYCLOAK_ADMIN_PASSWORD=${values.KEYCLOAK_ADMIN_PASSWORD}`, assignment), {}),
    refusal(),
  );
});

test('multiline, NUL and oversized environment data is refused', () => {
  for (const invalid of [
    `${source}\nOTHER=\0`,
    source.replace(values.KEYCLOAK_ADMIN_PASSWORD, '"first\nsecond"'),
    `${source}\nOTHER=${'x'.repeat(256 * 1024)}`,
  ]) assert.throws(() => realmEnvironment(invalid, {}), refusal());
});

test('the exact selected pinned running local target supplies the fixed realm identity', () => {
  assert.deepEqual(validate(target()), {
    baseUrl: 'http://localhost:8080/',
    expectedIssuer: 'http://localhost:8080/realms/learnstack',
    lockIdentity: `${'a'.repeat(64)}/realms/learnstack`,
  });
  assert.ok(Object.isFrozen(validate(target())));
});

const mismatches = [
  ['selected project', (f) => { f.selected.project = 'foreign'; }],
  ['model project', (f) => { f.model.name = 'foreign'; }],
  ['service missing', (f) => { delete f.model.services.keycloak; }],
  ['service image', (f) => { f.model.services.keycloak.image = 'quay.io/keycloak/keycloak:latest'; }],
  ['container image', (f) => { f.inspected.Config.Image = 'quay.io/keycloak/keycloak:26.6.2'; }],
  ['tag-only service image', (f) => { f.model.services.keycloak.image = 'quay.io/keycloak/keycloak:26.7.5'; }],
  ['tag-only container image', (f) => { f.inspected.Config.Image = 'quay.io/keycloak/keycloak:26.7.5'; }],
  ['foreign digest', (f) => { f.inspected.Config.Image = 'quay.io/keycloak/keycloak:26.7.5@sha256:' + 'f'.repeat(64); }],
  ['container missing', (f) => { f.containers = []; }],
  ['multiple containers', (f) => { f.containers.push('b'.repeat(64)); }],
  ['short container identifier', (f) => { f.containers = ['a'.repeat(12)]; }],
  ['container identifier disagreement', (f) => { f.inspected.Id = 'b'.repeat(64); }],
  ['stopped container', (f) => { f.inspected.State.Running = false; }],
  ['project label', (f) => { f.inspected.Config.Labels['com.docker.compose.project'] = 'foreign'; }],
  ['service label', (f) => { f.inspected.Config.Labels['com.docker.compose.service'] = 'foreign'; }],
  ['public binding', (f) => { f.inspected.NetworkSettings.Ports['8080/tcp'][0].HostIp = '0.0.0.0'; }],
  ['foreign address binding', (f) => { f.inspected.NetworkSettings.Ports['8080/tcp'][0].HostIp = '192.0.2.15'; }],
  ['hostname binding', (f) => { f.inspected.NetworkSettings.Ports['8080/tcp'][0].HostIp = 'localhost'; }],
  ['ambiguous IPv6 binding', (f) => { f.inspected.NetworkSettings.Ports['8080/tcp'][0].HostIp = '::'; }],
  ['foreign port', (f) => { f.inspected.NetworkSettings.Ports['8080/tcp'][0].HostPort = '8081'; }],
  ['second binding', (f) => { f.inspected.NetworkSettings.Ports['8080/tcp'].push({ HostIp: '::', HostPort: '8080' }); }],
  ['missing binding', (f) => { delete f.inspected.NetworkSettings.Ports['8080/tcp']; }],
  ['remote TCP context', (f) => { f.context[0].Endpoints.docker.Host = 'tcp://remote.invalid:2375'; }],
  ['remote SSH context', (f) => { f.context[0].Endpoints.docker.Host = 'ssh://remote.invalid'; }],
  ['empty Unix socket context', (f) => { f.context[0].Endpoints.docker.Host = 'unix://'; }],
  ['relative Unix socket context', (f) => { f.context[0].Endpoints.docker.Host = 'unix://relative/docker.sock'; }],
  ['malformed context host', (f) => { f.context[0].Endpoints.docker.Host = { host: 'unix:///tmp/socket' }; }],
  ['multiple contexts', (f) => { f.context.push(structuredClone(f.context[0])); }],
  ['missing context', (f) => { f.context = []; }],
  ['obsolete bootstrap override', (f) => { f.inspected.Config.Env.push('KEYCLOAK_ADMIN=legacy'); }],
  ['missing private environment', (f) => { delete f.inspected.Config.Env; }],
  ['malformed private environment', (f) => { f.inspected.Config.Env.push(null); }],
];
for (const [name, mutate] of mismatches) {
  test(`${name} is refused before authentication`, () => {
    const f = target();
    mutate(f);
    assert.throws(() => validate(f), refusal());
  });
}

for (const key of Object.keys(target().model.services.keycloak.environment)) {
  test(`${key} must agree with both selected model and actual container exactly once`, () => {
    for (const mutate of [
      (f) => { f.model.services.keycloak.environment[key] = 'different'; },
      (f) => {
        f.model.services.keycloak.environment[key] = 'different';
        f.inspected.Config.Env = f.inspected.Config.Env.map(entry => entry.startsWith(key + '=') ? key + '=different' : entry);
      },
      (f) => { f.inspected.Config.Env = f.inspected.Config.Env.filter((entry) => !entry.startsWith(key + '=')); },
      (f) => { f.inspected.Config.Env.push(`${key}=different`); },
      (f) => { f.inspected.Config.Env = f.inspected.Config.Env.map((entry) => entry.startsWith(key + '=') ? `${key}=different` : entry); },
    ]) {
      const f = target();
      mutate(f);
      assert.throws(() => validate(f), refusal());
    }
  });
}

test('a second lock owner is refused and successful release permits a new owner', async (t) => {
  const parent = await directory(t);
  const path = join(parent, 'private-locks');
  const owner = await acquireRealmLock('selected-container/realms/learnstack', path);
  assert.equal((await lstat(path)).mode & 0o777, 0o700);
  assert.equal((await lstat(path)).uid, process.getuid());
  const files = await readdir(path);
  assert.equal(files.length, 1);
  assert.equal((await lstat(join(path, files[0]))).mode & 0o777, 0o600);
  await assert.rejects(acquireRealmLock('selected-container/realms/learnstack', path), refusal('lock', 'lock_busy'));
  await owner.release();
  assert.deepEqual(await readdir(path), []);
  await assert.rejects(owner.release(), refusal('cleanup', 'cleanup'));
  const next = await acquireRealmLock('selected-container/realms/learnstack', path);
  await next.release();
});

test('an arbitrarily old lock is never reclaimed from elapsed age', async (t) => {
  const path = await directory(t);
  const identity = 'selected-container/realms/learnstack';
  const name = createHash('sha256').update(identity).digest('hex') + '.lock';
  const marker = join(path, name);
  await writeFile(marker, 'foreign-owner');
  await utimes(marker, new Date(0), new Date(0));
  await assert.rejects(acquireRealmLock(identity, path), refusal('lock', 'lock_busy'));
  assert.equal(await readFile(marker, 'utf8'), 'foreign-owner');
});

test('different target identities have independent local owners', async (t) => {
  const path = await directory(t);
  const first = await acquireRealmLock('one/realms/learnstack', path);
  const second = await acquireRealmLock('two/realms/learnstack', path);
  assert.equal((await readdir(path)).length, 2);
  await first.release();
  await second.release();
});

for (const operation of ['writeFile', 'stat', 'close']) {
  test(`failed lock ${operation} closes the handle and removes the exclusive marker`, async t => {
    const path = await directory(t);
    const probe = join(path, 'handle-prototype');
    const handle = await open(probe, 'wx');
    const prototype = Object.getPrototypeOf(handle);
    const method = operation === 'close' ? 'writeFile' : operation;
    const original = prototype[method];
    await handle.close();
    await unlink(probe);
    let failedHandle;
    const failure = t.mock.method(prototype, method, async function(...args) {
      failedHandle = this;
      if (operation === 'close') {
        const close = this.close;
        this.close = async () => {
          await close.call(this);
          throw new Error('synthetic lock close failure');
        };
        return original.apply(this, args);
      }
      if (operation === 'writeFile') await original.call(this, 'partial nonce');
      throw new Error('synthetic lock initialization failure');
    });
    await assert.rejects(acquireRealmLock('selected', path), refusal('lock', 'configuration'));
    assert.equal(failedHandle.fd, -1);
    assert.deepEqual(await readdir(path), []);
    failure.mock.restore();
    const next = await acquireRealmLock('selected', path);
    await next.release();
  });
}

test('permissive, non-directory and symlink lock directories are refused', async (t) => {
  const parent = await directory(t);
  const permissive = join(parent, 'permissive');
  await mkdir(permissive, { mode: 0o755 });
  await chmod(permissive, 0o755);
  const file = join(parent, 'file');
  await writeFile(file, 'foreign');
  const linked = join(parent, 'linked');
  await symlink(parent, linked);
  for (const path of [permissive, file, linked]) {
    await assert.rejects(acquireRealmLock('selected', path), refusal('lock', 'configuration'));
  }
  assert.equal(await readFile(file, 'utf8'), 'foreign');
});

for (const replacement of ['file', 'symlink', 'contents']) {
  test(`release refuses ${replacement} replacement and preserves the foreign marker`, async (t) => {
    const path = await directory(t);
    const owner = await acquireRealmLock('selected', path);
    const marker = join(path, (await readdir(path))[0]);
    const foreign = join(path, 'foreign');
    await writeFile(foreign, 'foreign-owner');
    if (replacement === 'contents') await writeFile(marker, 'foreign-owner');
    else {
      await unlink(marker);
      if (replacement === 'file') await writeFile(marker, 'foreign-owner');
      else await symlink(foreign, marker);
    }
    await assert.rejects(owner.release(), refusal('cleanup', 'cleanup'));
    assert.equal(await readFile(marker, 'utf8'), 'foreign-owner');
    assert.equal(await readFile(foreign, 'utf8'), 'foreign-owner');
  });
}

test('admin and client credentials cannot double as each other or an import password', () => {
  assert.throws(() => realmEnvironment(source.replace(values.KEYCLOAK_ADMIN_PASSWORD, values.KEYCLOAK_WEB_CLIENT_SECRET), {}), refusal());
  for (const key of ['KEYCLOAK_DEMO_PASSWORD', 'KEYCLOAK_HUB_DEMO_PASSWORD', 'KEYCLOAK_API_CLIENT_SECRET']) {
    for (const value of [values.KEYCLOAK_ADMIN_PASSWORD, values.KEYCLOAK_WEB_CLIENT_SECRET, 'short', '${OTHER_VALUE}'])
      assert.throws(() => realmEnvironment(source + '\n' + key + '=' + value, {}), refusal());
    const f = target();
    const selected = realmCredentials(selectedFile({ ...fullFile, [key]: 'different-import-password' }), {}).values;
    assert.throws(() => validateRealmTarget(f.selected, f.model, f.containers, f.inspected, f.context, selected), refusal());
  }
});
