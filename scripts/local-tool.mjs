import { accessSync, constants, statSync } from 'node:fs';
import { delimiter, isAbsolute, join } from 'node:path';

// Local development trusts the operator's installed tools. Never let a
// repository or child working directory supply one through a relative PATH
// entry (including an empty entry). Preserve installed shims and their order.
export function localTool(name, environment) {
  if (!/^[a-z][a-z0-9-]*$/.test(name)) throw new Error('Invalid local tool');
  const executable = process.platform === 'win32' ? name + '.exe' : name;
  const search = environment.PATH ?? (process.platform === 'win32' ? '' : '/usr/bin:/bin');
  for (const directory of search.split(delimiter)) {
    if (!isAbsolute(directory)) continue;
    const candidate = join(directory, executable);
    try {
      if (!statSync(candidate).isFile()) continue;
      accessSync(candidate, constants.X_OK);
      return candidate;
    } catch {
      // Continue to the next absolute entry, as an ordinary PATH search does.
    }
  }
  throw new Error('Required local tool is unavailable');
}
