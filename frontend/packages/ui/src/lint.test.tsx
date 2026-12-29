// @vitest-environment node
import { LegacyESLint } from 'eslint/use-at-your-own-risk';
import { expect, it } from 'vitest';

it('rejects conditional hooks and missing alternative text in a primitive', async () => {
  const eslint = new LegacyESLint();
  const lint = async (source: string) => {
    const [result] = await eslint.lintText(source, { filePath: 'src/lint.test.tsx' });
    return result!.messages.filter(({ severity }) => severity === 2).map(({ ruleId }) => ruleId);
  };
  const dirty =
    'export function Photo({ ready }) { if (ready) useImage(); return <img src="a"/>; }';
  expect(await lint(dirty)).toEqual(['react-hooks/rules-of-hooks', 'jsx-a11y/alt-text']);
  expect(
    await lint('export function Photo() { useImage(); return <img src="a" alt="Lake"/>; }'),
  ).toEqual([]);
});
