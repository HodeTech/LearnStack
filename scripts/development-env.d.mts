export function developmentEnvironment(template: string): string;
export function createDevelopmentEnvironment(
  file: string,
  template: string,
  preflight?: (source: string) => void,
): void;
