export function developmentEnvironment(template: string): string;
export function publishDevelopmentEnvironment(file: string, source: string): void;
export function recoverDevelopmentEnvironment(file: string): void;
export function createDevelopmentEnvironment(
  file: string,
  template: string,
  preflight?: (source: string) => void,
): void;
