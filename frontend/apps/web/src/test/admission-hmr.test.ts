// @vitest-environment node
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

import { describe, expect, it } from 'vitest';

import { verifyHmrAdmission } from '../../scripts/admission-hmr.mjs';

describe('development admission proof controls', () => {
  it.each([
    'clean',
    'old-site',
    'old-source',
    'active-context',
    'retained-snapshot',
    'bad-status',
    'cleanup-failure',
    'replaced-runtime',
  ] as const)(
    '%s observes the intended freshness/lifetime boundary and restores owned source',
    async (mode) => {
      const app = mkdtempSync(join(tmpdir(), 'learnstack-hmr-control-'));
      const page = join(app, 'src/app/(public)/[locale]/courses/page.tsx');
      mkdirSync(join(app, 'src/app/(public)/[locale]/courses'), { recursive: true });
      writeFileSync(page, 'original disposable catalog source');
      const checkpoints: string[] = [];
      let calls = 0;
      const family = Object.freeze({
        pid: 43,
        group: 43,
        parentPid: 42,
        leaseNonce: 'a'.repeat(32),
        incarnation: 'b'.repeat(32),
      });
      const child = {
        pid: 42,
        exitCode: null,
        runtimeBroker: {
          capture: {
            family: () =>
              mode === 'replaced-runtime' && calls > 1
                ? Object.freeze({ ...family, incarnation: 'c'.repeat(32) })
                : family,
          },
        },
      };
      let stopped = false;
      let watcherClosed = false;
      try {
        const run = verifyHmrAdmission({
          app,
          configuration: { locale: 'en', tenants: [{ name: 'First institution' }] },
          checkpoint: async (name) => {
            checkpoints.push(name);
          },
          startNative: async (dev) => {
            expect(dev).toBe(true);
            return child;
          },
          stopNative: async (value) => {
            expect(value).toBe(child);
            stopped = true;
            if (mode === 'old-site' || mode === 'cleanup-failure')
              throw new Error('Private failure');
          },
          observe: async () => ({
            active: mode === 'active-context' ? 1 : 0,
            snapshots: mode === 'retained-snapshot' ? 1 : 0,
          }),
          watchSource: async () => ({
            afterWrite: async (write) => {
              expect(calls).toBe(1);
              write();
            },
            close: () => {
              watcherClosed = true;
            },
          }),
          call: async (_path, options) => {
            calls++;
            const after = calls === 2;
            expect(readFileSync(page, 'utf8')).toContain(
              after ? 'admission-hmr-after' : 'admission-hmr-before',
            );
            if (after) expect(options?.headers).toEqual({ RSC: '1', 'Next-Hmr-Refresh': '1' });
            return {
              status: mode === 'bad-status' ? 503 : 200,
              headers: { 'content-type': after ? 'text/x-component' : 'text/html' },
              body:
                'First institution' +
                (after && mode !== 'old-site' ? ' HMR refresh' : '') +
                (after && mode !== 'old-source' ? ' admission-hmr-after' : ' admission-hmr-before'),
            };
          },
        });
        if (mode === 'clean') {
          await expect(run).resolves.toBeUndefined();
          expect(checkpoints).toEqual(['hmr-before', 'hmr-change', 'hmr-after', 'hmr-restore']);
          expect(calls).toBe(2);
          expect(watcherClosed).toBe(true);
        } else {
          const stage = {
            'old-site': 'hmr-refresh-site',
            'old-source': 'hmr-refresh-source',
            'active-context': 'hmr-initial-release',
            'retained-snapshot': 'hmr-initial-release',
            'bad-status': 'hmr-initial-status',
            'cleanup-failure': 'hmr-cleanup',
            'replaced-runtime': 'hmr-refresh-site',
          }[mode as Exclude<typeof mode, 'clean'>];
          await expect(run).rejects.toMatchObject({
            message: 'Development admission proof failed',
            admissionStage: stage,
          });
          const changed = [
            'old-site',
            'old-source',
            'replaced-runtime',
            'cleanup-failure',
          ].includes(mode);
          expect(calls).toBe(changed ? 2 : 1);
          expect(checkpoints).toEqual(
            mode === 'cleanup-failure'
              ? ['hmr-before', 'hmr-change', 'hmr-after', 'hmr-restore']
              : changed
                ? ['hmr-before', 'hmr-change', 'hmr-restore']
                : ['hmr-before'],
          );
          expect(watcherClosed).toBe(changed);
        }
        expect(stopped).toBe(true);
        expect(readFileSync(page, 'utf8')).toBe('original disposable catalog source');
      } finally {
        rmSync(app, { recursive: true, force: true });
      }
    },
  );
});
