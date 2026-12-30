// @vitest-environment node
import { createRequire } from 'node:module';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

import { LegacyESLint } from 'eslint/use-at-your-own-risk';
import { expect, it } from 'vitest';

it('rejects conditional hooks and missing alternative text in a primitive', async () => {
  const ui = resolve(dirname(fileURLToPath(import.meta.url)), '..');
  const require = createRequire(import.meta.url);
  const eslint = new LegacyESLint({
    cwd: ui,
    resolvePluginsRelativeTo: resolve(ui, '..', 'config', 'eslint'),
    // The shared preset owns the TypeScript plugins. These two belong to UI.
    plugins: {
      'react-hooks': require('eslint-plugin-react-hooks'),
      'jsx-a11y': require('eslint-plugin-jsx-a11y'),
    },
    overrideConfig: { parserOptions: { project: null } },
  });
  const lint = async (source: string) => {
    const results = await eslint.lintText(source, { filePath: join(ui, 'src', 'probe.tsx') });
    expect(results).toHaveLength(1);
    return results[0]!.messages
      .filter(({ severity }) => severity === 2)
      .map(({ ruleId }) => ruleId);
  };
  const dirty =
    'export function Photo({ ready }) { if (ready) useImage(); return <img src="a"/>; }';
  expect(await lint(dirty)).toEqual(['react-hooks/rules-of-hooks', 'jsx-a11y/alt-text']);
  expect(
    await lint('export function Photo() { useImage(); return <img src="a" alt="Lake"/>; }'),
  ).toEqual([]);
}, 15_000);
