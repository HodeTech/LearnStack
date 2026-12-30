// Real-process controls for the short metadata mutex, separate from ownership.
import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import fs, {
  existsSync,
  readFileSync,
  mkdirSync,
  mkdtempSync,
  readdirSync,
  rmSync,
  rmdirSync,
  symlinkSync,
  writeFileSync,
} from 'node:fs';
import { syncBuiltinESMExports } from 'node:module';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';
import { fileURLToPath } from 'node:url';

import { acquireFrameworkLease } from './framework-installation.mjs';

const script = fileURLToPath(import.meta.url);
const MODES = ['compatible', 'uncleared', 'incompatible', 'retirement'];
function startChild(args) {
  const child = spawn(process.execPath, [script, ...args], {
    env: { PATH: process.env.PATH, NODE_ENV: 'production' },
    stdio: ['ignore', 'ignore', 'ignore', 'ipc'],
  });
  const messages = [];
  const waiting = new Map();
  child.on('message', (message) => {
    const resolve = waiting.get(message.event);
    if (resolve) {
      waiting.delete(message.event);
      resolve(message);
    } else messages.push(message);
  });
  const closed = new Promise((resolve) =>
    child.once('close', (code, signal) => resolve({ code, signal })),
  );
  return {
    child,
    closed,
    send: (message) => child.send(message),
    async next(event) {
      const index = messages.findIndex((message) => message.event === event);
      if (index >= 0) return messages.splice(index, 1)[0];
      let timer;
      try {
        return await new Promise((resolve, reject) => {
          waiting.set(event, resolve);
          timer = setTimeout(
            () => reject(new Error('Metadata control acknowledgement missing')),
            2000,
          );
        });
      } finally {
        clearTimeout(timer);
        waiting.delete(event);
      }
    },
    has: (event) => messages.some((message) => message.event === event),
    async stop() {
      if (child.exitCode !== null) return closed;
      if (child.connected) child.send('stop');
      let timer;
      try {
        return await Promise.race([
          closed,
          new Promise((_resolve, reject) => {
            timer = setTimeout(
              () => reject(new Error('Metadata control child remained live')),
              2000,
            );
          }),
        ]);
      } catch (error) {
        child.kill('SIGKILL');
        await closed;
        throw error;
      } finally {
        clearTimeout(timer);
      }
    },
  };
}
async function reader(frontendRoot, appRoot, kind) {
  // Observe the actual on-disk evidence while this private child holds each
  // short mutex. Recording it after the lease returns would miss the gate.
  const records = [];
  const write = fs.writeFileSync;
  fs.writeFileSync = (path, data, options) => {
    write(path, data, options);
    if (typeof path === 'string' && path.endsWith('/gate/owner.json'))
      records.push(JSON.parse(readFileSync(path)));
  };
  syncBuiltinESMExports();
  let lease;
  process.send({ event: 'ready' });
  process.on('message', (message) => {
    if (message === 'go') {
      const began = performance.now();
      try {
        lease = acquireFrameworkLease({ frontendRoot, appRoot, kind });
        assert.deepEqual(records, new Array(kind === 'install' ? 1 : 3).fill(lease.record));
        process.send({
          event: 'attempt',
          acquired: true,
          elapsedMilliseconds: performance.now() - began,
        });
      } catch (error) {
        process.send({
          event: 'attempt',
          acquired: false,
          reason: error.reason,
          elapsedMilliseconds: performance.now() - began,
        });
      }
    } else if (message === 'release') {
      process.send({ event: 'releasing' });
      lease.release();
      assert.deepEqual(records, new Array(kind === 'install' ? 2 : 6).fill(lease.record));
      lease = undefined;
      process.send({ event: 'released' });
    } else if (message === 'stop') {
      lease?.release();
      process.disconnect();
    }
  });
}
async function holder(gate) {
  mkdirSync(gate);
  process.send({ event: 'held' });
  let held = true;
  const release = () => {
    if (!held) return;
    rmdirSync(gate);
    held = false;
    process.send({ event: 'physically-released' });
  };
  process.on('message', (message) => {
    if (message === 'short-release') setTimeout(release, 75);
    else if (message === 'release') release();
    else if (message === 'stop') {
      release();
      process.disconnect();
    }
  });
}

function verifyOwnerPublication(frontendRoot) {
  const gate = join(fs.realpathSync(frontendRoot), '.framework-state/gate');
  const owner = join(gate, 'owner.json');
  const write = fs.writeFileSync;
  const acquire = () =>
    acquireFrameworkLease({
      frontendRoot,
      appRoot: join(frontendRoot, 'one'),
      kind: 'install',
    });
  try {
    fs.writeFileSync = (path, ...args) => {
      if (path === owner) throw new Error('owner creation refused');
      return write(path, ...args);
    };
    syncBuiltinESMExports();
    assert.throws(acquire, { reason: 'runtime_owner' });
    assert.equal(existsSync(gate), false);
    fs.writeFileSync = (path, ...args) => {
      write(path, ...args);
      if (path === owner) write(path, 'foreign');
    };
    syncBuiltinESMExports();
    assert.throws(acquire, { reason: 'owner_changed' });
    assert.equal(readFileSync(owner, 'utf8'), 'foreign');
    assert.equal(existsSync(join(frontendRoot, '.framework-state/writer.json')), false);
  } finally {
    fs.writeFileSync = write;
    syncBuiltinESMExports();
    rmSync(gate, { recursive: true, force: true });
  }
}

function verifyReaderRollback(frontendRoot) {
  // The app is busy. A replaced workspace reader must survive rollback
  // without obscuring that primary refusal or printing the changed bytes.
  const readers = join(fs.realpathSync(frontendRoot), '.framework-state/readers');
  const write = fs.writeFileSync;
  const report = console.error;
  const messages = [];
  let changed;
  try {
    console.error = (...args) => messages.push(args);
    fs.writeFileSync = (path, ...args) => {
      write(path, ...args);
      if (typeof path === 'string' && path.startsWith(readers + '/')) {
        changed = path;
        write(path, '{"owner":"foreign"}');
      }
    };
    syncBuiltinESMExports();
    assert.throws(
      () =>
        acquireFrameworkLease({
          frontendRoot,
          appRoot: join(frontendRoot, 'one'),
          kind: 'build',
        }),
      { reason: 'owner_busy' },
    );
    assert.deepEqual(messages, [['Framework ownership cleanup failed']]);
    assert.equal(readFileSync(changed, 'utf8'), '{"owner":"foreign"}');
  } finally {
    console.error = report;
    fs.writeFileSync = write;
    syncBuiltinESMExports();
    if (changed) rmSync(changed);
  }
}

async function verifyRetirement(first, held, readerCount) {
  first.send('release');
  await first.next('releasing');
  await delay(30);
  assert.equal(
    first.has('released'),
    false,
    'retirement cannot finish while the metadata gate remains held',
  );
  assert.equal(readerCount(), 1, 'the remaining reader is not retired by elapsed time');
  held.send('release');
  await held.next('physically-released');
  await first.next('released');
  assert.equal(readerCount(), 0);
}

async function verifyRefusalTiming(mode, attempt, held) {
  if (mode === 'uncleared') {
    assert.ok(
      attempt.elapsedMilliseconds >= 240,
      'an uncleared metadata gate reaches its existing bound',
    );
    assert.ok(attempt.elapsedMilliseconds < 1500, 'the metadata attempt stays bounded');
    assert.equal(held.has('physically-released'), false);
    held.send('release');
    await held.next('physically-released');
    return;
  }
  assert.equal(mode, 'incompatible');
  assert.ok(
    attempt.elapsedMilliseconds < 200,
    'an actual owner conflict is refused without a metadata wait',
  );
}

/** Timers bound observations or schedule an actual rmdir; they acknowledge no lease. */
export async function runFrameworkMetadataControl(mode) {
  assert.ok(MODES.includes(mode));
  const root = mkdtempSync(join(tmpdir(), 'learnstack-framework-metadata-'));
  const frontendRoot = join(root, 'frontend');
  const sdk = join(root, 'sdk');
  mkdirSync(frontendRoot);
  mkdirSync(sdk);
  writeFileSync(join(sdk, 'package.json'), JSON.stringify({ name: '@learnstack/sdk' }));
  for (const name of ['one', 'two']) {
    const app = join(frontendRoot, name);
    mkdirSync(join(app, 'node_modules/@learnstack'), { recursive: true });
    symlinkSync(sdk, join(app, 'node_modules/@learnstack/sdk'), 'dir');
  }
  const children = [];
  const spawnReader = async (name, kind = 'production') => {
    const value = startChild(['--reader', frontendRoot, join(frontendRoot, name), kind]);
    children.push(value);
    await value.next('ready');
    return value;
  };
  const spawnHolder = async () => {
    const value = startChild(['--holder', join(frontendRoot, '.framework-state/gate')]);
    children.push(value);
    await value.next('held');
    return value;
  };
  const readerCount = () => readdirSync(join(frontendRoot, '.framework-state/readers')).length;
  const sdkReaderCount = () => readdirSync(join(sdk, '.framework-state/readers')).length;
  let held;
  try {
    if (mode === 'compatible') verifyOwnerPublication(frontendRoot);
    const first = await spawnReader('one');
    first.send('go');
    assert.equal((await first.next('attempt')).acquired, true);
    if (mode === 'compatible') verifyReaderRollback(frontendRoot);
    if (mode === 'retirement') {
      held = await spawnHolder();
      await verifyRetirement(first, held, readerCount);
      return { mode, result: 'pass', observed: 'retirement joined actual gate release' };
    }
    const second = await spawnReader('two', mode === 'incompatible' ? 'install' : 'production');
    if (mode !== 'incompatible') held = await spawnHolder();
    second.send('go');
    if (mode === 'compatible') held.send('short-release');
    const attempt = await second.next('attempt');
    if (mode === 'compatible') {
      await held.next('physically-released');
      assert.equal(attempt.acquired, true, 'compatible readers serialize metadata access');
      assert.equal(readerCount(), 2);
      assert.equal(sdkReaderCount(), 2);
    } else {
      assert.equal(attempt.acquired, false);
      assert.equal(attempt.reason, 'owner_busy');
      assert.equal(readerCount(), 1);
      assert.equal(sdkReaderCount(), 1);
      assert.equal(existsSync(join(frontendRoot, '.framework-state/writer.json')), false);
      await verifyRefusalTiming(mode, attempt, held);
    }
    return { mode, result: 'pass', attempt };
  } finally {
    if (held?.child.connected) {
      held.send('release');
      await held.stop();
    }
    for (const value of children.toReversed())
      if (value !== held) assert.deepEqual(await value.stop(), { code: 0, signal: null });
    rmSync(root, { recursive: true, force: true });
  }
}

if (process.argv[1] === script) {
  if (process.argv[2] === '--reader') await reader(...process.argv.slice(3));
  else if (process.argv[2] === '--holder') await holder(process.argv[3]);
  else if (process.argv[2] === '--all') {
    for (const mode of MODES)
      process.stdout.write(`${JSON.stringify(await runFrameworkMetadataControl(mode))}\n`);
  } else throw new Error('Unsupported metadata control argument');
}
