// @vitest-environment node
import { execFileSync } from 'node:child_process';

import { describe, expect, it } from 'vitest';

function runProof(mode: '--dev' | '--without-native-diagnostics') {
  const script = new URL('../../scripts/verify-bff-protocol.mjs', import.meta.url);
  return execFileSync(process.execPath, [script.pathname, mode], {
    encoding: 'utf8',
    timeout: 150_000,
    maxBuffer: 65536,
    stdio: ['ignore', 'pipe', 'pipe'],
  });
}

// Each proof builds its own Next application. Running both builds at once can exhaust the fixture's deadline.
describe.sequential('Bff_Credentials_And_Projections_Are_Confined', () => {
  it('development callback/logout canaries stay out of actual console and persisted framework traces', ({
    onTestFinished,
  }) => {
    process.stdout.write('BFF development proof entered: positive\n');
    onTestFinished(() => {
      process.stdout.write('BFF development proof finished: positive\n');
    });
    expect(runProof('--dev')).toBe('BFF development diagnostics: passed\n');
  }, 160_000);

  it('the same development canary kills removal of native trace suppression even with logging false', ({
    onTestFinished,
  }) => {
    process.stdout.write('BFF development proof entered: counter\n');
    onTestFinished(() => {
      process.stdout.write('BFF development proof finished: counter\n');
    });
    expect(() => runProof('--without-native-diagnostics')).toThrow(
      expect.objectContaining({
        status: 1,
        signal: null,
        stdout: '',
        stderr: 'BFF native Next protocol failed: dev-trace\n',
      }),
    );
  }, 160_000);
});
