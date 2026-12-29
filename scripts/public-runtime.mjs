import { realpathSync } from 'node:fs';
import { join } from 'node:path';
import { authorizationSourceEnvironment, validAuditWitnessKey } from './demo-database.mjs';

export function validAccountRemovalSecret(value) {
  return typeof value === 'string' && !!value.trim()
    && !/[\x00-\x1f\x7f]/.test(value) && Buffer.byteLength(value) <= 256;
}

/** Give the API its explicit application/dispatcher credentials and bounded configuration. */
export function publicApiEnvironment(values, configuration, base = process.env) {
  const environment = {};
  for (const name of ['PATH', 'HOME', 'DOTNET_ROOT', 'TMPDIR', 'APPDATA'])
    if (base[name] !== undefined) environment[name] = base[name];
  if (!values.ConnectionStrings__Default) throw new Error('Application credential is missing');
  if (!values.ConnectionStrings__OutboxDispatcher)
    throw new Error('Outbox dispatcher credential is missing');
  for (const key of ['Authentication__Tenant__Issuer', 'Identity__AuthorityId'])
    if (values[key]) environment[key] = values[key];
  for (const key of [
    'Identity__NativeSession__CurrentSecret',
    'Identity__NativeSession__PreviousSecret',
    'Identity__NativeSession__PreviousRetiresAt',
    'Identity__NativeSession__HttpsPort',
    'Identity__SelfBootstrap__Enabled',
  ]) {
    const value = values[key];
    if (value === undefined) continue;
    // Selection is bounded and explicit; the API owns secret, timestamp,
    // Boolean and port format validation and their cross-setting invariants.
    if (
      typeof value !== 'string' ||
      !value.trim() ||
      /[\x00-\x1f\x7f]/.test(value) ||
      Buffer.byteLength(value) > 256
    )
      throw new Error('Invalid API native configuration');
    environment[key] = value;
  }
  // Invitation custody and SMTP credentials belong only to the selected API.
  // The API validates their schema and cross-setting requirements at startup.
  for (const key of [
    'InvitationEmail__KeyRing',
    'InvitationEmail__Smtp__Host',
    'InvitationEmail__Smtp__Port',
    'InvitationEmail__Smtp__Sender',
    'InvitationEmail__Smtp__Tls',
    'InvitationEmail__Smtp__Username',
    'InvitationEmail__Smtp__Password',
  ]) {
    const value = values[key];
    if (value === undefined) continue;
    if (
      typeof value !== 'string' ||
      /[\x00-\x1f\x7f]/.test(value) ||
      Buffer.byteLength(value) > 8192 ||
      (!key.endsWith('__Username') && !key.endsWith('__Password') && !value.trim())
    )
      throw new Error('Invalid API invitation email configuration');
    environment[key] = value;
  }
  // Only the API runtime receives the export settings, never the web or Seeder.
  for (const key of ['DataExport__KeyRing', 'DataExport__MaxBytes', 'DataExport__AuditWitnessKey']) {
    const value = values[key];
    if (value === undefined) continue;
    if (
      typeof value !== 'string' ||
      /[\x00-\x1f\x7f]/.test(value) ||
      Buffer.byteLength(value) > 8192 ||
      !value.trim()
    )
      throw new Error('Invalid API data export configuration');
    environment[key] = value;
  }
  if (environment.DataExport__AuditWitnessKey !== undefined
      && !validAuditWitnessKey(environment.DataExport__AuditWitnessKey,
        environment.DataExport__KeyRing, environment.InvitationEmail__KeyRing))
    throw new Error('Invalid API data export configuration');
  const accountRemoval = values.AccountRemoval__ClientSecret;
  if (accountRemoval !== undefined && accountRemoval !== '') {
    if (!validAccountRemovalSecret(accountRemoval))
      throw new Error('Invalid API account removal configuration');
    environment.AccountRemoval__ClientSecret = accountRemoval;
  }
  // The API alone receives selected custom-field HMAC configuration. Invalid
  // material remains invalid for the API's per-operation check; it must not
  // prevent unrelated routes from starting or borrow ambient values.
  const customCurrent = 'Idempotency__CustomFields__CurrentKeyId';
  const customPrefix = 'Idempotency__CustomFields__Keys__';
  const safeValue = (value) =>
    typeof value === 'string' && !/[\x00-\x1f\x7f]/.test(value) && Buffer.byteLength(value) <= 256
      ? value
      : '';
  if (values[customCurrent] !== undefined) environment[customCurrent] = safeValue(values[customCurrent]);
  const customKeys = Object.keys(values).filter((key) => key.startsWith(customPrefix));
  let invalid = customKeys.length > 4;
  for (const key of customKeys.slice(0, 5)) {
    const id = key.slice(customPrefix.length);
    if (!/^[a-z0-9-]{1,32}$/.test(id)) {
      invalid = true;
      continue;
    }
    environment[key] = safeValue(values[key]);
  }
  if (invalid) environment[`${customPrefix}invalid_id`] = '';
  // This launcher owns native HTTPS on 3000. The production API retains its
  // independent default of 443; no secret or bootstrap opt-in is synthesized.
  environment.Identity__NativeSession__HttpsPort ??= '3000';
  environment.ConnectionStrings__Default = values.ConnectionStrings__Default;
  environment.ConnectionStrings__OutboxDispatcher = values.ConnectionStrings__OutboxDispatcher;
  // The selected pair is atomic. The ambient prerequisite allowlist cannot
  // supply either partner; role/endpoint qualification remains the API's.
  try { Object.assign(environment, authorizationSourceEnvironment(values)); }
  catch {
    throw new Error('Authorization source configuration is invalid');
  }
  if (values.ConnectionStrings__PlatformAdmin)
    environment.ConnectionStrings__PlatformAdmin = values.ConnectionStrings__PlatformAdmin;
  return {
    ...environment,
    ASPNETCORE_ENVIRONMENT: 'Development',
    ASPNETCORE_URLS: configuration.apiOrigin,
    Tenancy__TrustedHop__Networks__0: '127.0.0.1/32',
    Tenancy__TrustedHop__Secrets__0: configuration.secret,
  };
}
/** Development configuration must not consult the workstation's user secrets. */
export function publicDemoApiEnvironment(values, configuration, privateRoot, base = process.env) {
  const profile = realpathSync(privateRoot);
  return publicApiEnvironment(values, configuration, {
    ...base,
    HOME: profile,
    APPDATA: profile,
    TMPDIR: profile,
  });
}

/** Native configuration addons need an explicit, invocation-owned cache. */
export function publicWebEnvironment(values, privateRoot, base = process.env) {
  const environment = {
    PATH: base.PATH,
    TMPDIR: privateRoot,
    SWC_NATIVE_BINDING_CACHE: join(realpathSync(privateRoot), 'swc-native-cache'),
    NODE_ENV: 'production',
    NEXT_TELEMETRY_DISABLED: '1',
    NODE_TLS_REJECT_UNAUTHORIZED: '1',
  };
  for (const key of [
    'LEARNSTACK_PUBLIC_API_ORIGIN',
    'LEARNSTACK_PUBLIC_HOP_SECRET',
    'LEARNSTACK_PUBLIC_TLS_CERT',
    'LEARNSTACK_PUBLIC_TLS_KEY',
  ])
    environment[key] = values[key];
  return environment;
}
