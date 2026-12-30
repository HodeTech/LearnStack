import { fileURLToPath } from 'node:url';

import { build } from 'vite';
import { expect, it } from 'vitest';

import manifest from '../package.json';

it.each(Object.entries(manifest.exports))(
  'keeps the %s entry on one build and marks only server entries for browsers',
  async (key, target) => {
    const name = key === '.' ? 'index' : key.slice(2);
    expect(target).toBe('./dist/' + name + '.js');
    // Resolve the real browser condition outside Vitest's native marker alias.
    // A cold SDK test has no managed dist, so compile each matching source in memory.
    const result = await build({
      root: fileURLToPath(new URL('../', import.meta.url)),
      configFile: false,
      logLevel: 'error',
      build: {
        write: false,
        minify: false,
        lib: { entry: 'src/' + name + '.ts', formats: ['es'] },
      },
    });
    if (!Array.isArray(result)) throw new Error('Expected a browser library build');
    const [chunk] = result[0]!.output;
    expect(chunk.code.includes('This module cannot be imported from a Client Component')).toBe(
      key !== '.',
    );
  },
);
