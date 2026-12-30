import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdtempSync, readFileSync, rmSync, statSync, symlinkSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { createLocalDemoEnvironment } from './demo.mjs';

test('local backend tests inspect the same Release IL as CI', () => {
  const result = spawnSync('make', ['-n', 'test-backend'], {
    cwd: fileURLToPath(new URL('../', import.meta.url)), encoding: 'utf8', timeout: 5000,
  });
  assert.equal(result.status, 0, result.stderr);
  assert.match(result.stdout, /dotnet test [^\n]*--configuration Release\b/);
});

function inspect(field, input) {
  return spawnSync('awk', [
    '-f', fileURLToPath(new URL('./connection-string.awk', import.meta.url)),
    '-v', 'field=' + field,
  ], { input, encoding: 'utf8', timeout: 5000 });
}

test('log projection refuses ambiguous URI boundaries before tokenizing', () => {
  for (const userinfo of ['name:a@b', 'name:a;b@c', 'name:a%40b', 'name:no-end']) {
    const result = inspect('redacted', 'postgres://' + userinfo + '@example.invalid/db');
    assert.equal(result.status, 0);
    assert.equal(result.stdout, '***');
    assert.equal(result.stderr, '');
  }
});

test('quoted delimiters and aliases do not leak into the next field', () => {
  const input = 'UID=owner;Pwd="a;UID=b"";c";Database=sample';
  assert.equal(inspect('redacted', input).stdout, 'UID=owner;Pwd=***;Database=sample');
  assert.equal(inspect('user', input).stdout, 'owner\n');
  for (const result of [inspect('user', input + ';Username=other'), inspect('unknown', input)]) {
    assert.equal(result.status, 2);
    assert.equal(result.stdout, '');
  }
});

test('local setup preserves a competing creator and surfaces unrelated failures', (context) => {
  const root = mkdtempSync(join(tmpdir(), 'learnstack-env-race-'));
  context.after(() => rmSync(root, { recursive: true, force: true }));
  const path = join(root, '.env');
  createLocalDemoEnvironment(path, 'winning candidate');
  const before = statSync(path);
  assert.equal(before.mode & 0o077, 0);
  createLocalDemoEnvironment(path, 'second candidate');
  assert.equal(statSync(path).ino, before.ino);
  assert.equal(readFileSync(path, 'utf8'), 'winning candidate');
  assert.throws(() => createLocalDemoEnvironment(join(root, 'missing', '.env'), 'candidate'), { code: 'ENOENT' });
});

test('CI entry points validate arguments even when invoked through aliases', (context) => {
  const root = mkdtempSync(join(tmpdir(), 'learnstack-cli-'));
  context.after(() => rmSync(root, { recursive: true, force: true }));
  for (const name of ['run-frontend-tests.mjs', 'ci-public-chromium.mjs']) {
    const target = fileURLToPath(new URL(name, import.meta.url));
    const alias = join(root, name);
    symlinkSync(target, alias);
    for (const script of [target, alias]) {
      const result = spawnSync(process.execPath, [script, 'invalid'], {
        encoding: 'utf8',
        timeout: 5000,
      });
      assert.equal(result.status, 1);
      assert.equal(result.stdout, '');
      assert.match(result.stderr, /Frontend test runner takes no arguments|prepare.*cleanup/);
    }
  }
});
