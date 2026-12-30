export const repositoryRoot: string;
export function readComposeEnvironmentFile(path: string): string;
export const realmImportKeys: readonly string[];
export function exactAssignment(source: string, key: string, value: string | undefined, composing?: boolean): boolean;
export function realmImportProject(source: string, values?: NodeJS.ProcessEnv): string | undefined;
export function readLocalWebProjection(file: string, root?: string): string;
export function composeSelectionFailure(error: unknown): string | undefined;
export function composeSelection(
  mode: string,
  environment?: Partial<NodeJS.ProcessEnv>,
  root?: string,
  commandArgs?: readonly string[],
): {
  readonly mode: string;
  readonly project: string;
  readonly file: string;
  readonly cwd: string;
  readonly env: NodeJS.ProcessEnv;
  readonly args: readonly string[];
};
