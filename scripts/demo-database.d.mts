export function validAccountRemovalSecret(value: unknown): boolean;
export function requireApiCustody(values: Record<string, string | undefined>): void;
export function validAuditWitnessKey(value: unknown, exportRing?: string, invitationRing?: string): boolean;
export function auditWitnessEnvironment(
  source: string,
  values: Record<string, string | undefined>,
  ambient?: Partial<NodeJS.ProcessEnv>,
  webSource?: string,
  options?: { api?: boolean },
): { DataExport__AuditWitnessKey: string };
export function validateDemoDatabaseConfiguration(values: Record<string, string> | null | undefined): void;
export function authorizationSourceEnvironment(values: Record<string, string> | null | undefined): Record<string, string>;
export function developmentSeederRuntimeEnvironment(
  values: Record<string, string>,
  base?: Partial<NodeJS.ProcessEnv>,
): NodeJS.ProcessEnv;
export function publicSeederEnvironment(
  applicationConnectionString?: string,
  base?: Partial<NodeJS.ProcessEnv>,
): NodeJS.ProcessEnv;
