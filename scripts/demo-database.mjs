import { timingSafeEqual } from 'node:crypto';
import { parseEnv } from 'node:util';

const invalidConfiguration = () => new Error('Local demo database configuration is invalid');

/** Shared private-source bounds for the realm and managed API launchers. */
export function validAccountRemovalSecret(value) {
  return typeof value === 'string' && !!value.trim() && value.length >= 16
    && Buffer.byteLength(value) <= 256 && !/[\x00-\x1f\x7f]/.test(value)
    && value !== '**********' && !value.startsWith('${');
}

/** Compare decoded bytes, including retained versions and equivalent base64 spellings. */
function distinctFromEncryptionKeys(used, ringText) {
  if (ringText === undefined) return true; // Deployment owners may hold the ring separately.
  if (typeof ringText !== 'string' || Buffer.byteLength(ringText) > 8192) return false;
  const ring = JSON.parse(ringText);
  if (!ring?.keys || Object.keys(ring).length !== 2 || typeof ring.keys !== 'object' || Array.isArray(ring.keys)
      || typeof ring.active !== 'string' || !Object.hasOwn(ring.keys, ring.active)) return false;
  const keys = Object.entries(ring.keys);
  // The closed ring has two root properties plus one per label. Its strings
  // contain no colons. Refuse duplicate members that JSON.parse would collapse.
  if (keys.length > 4 || ringText.split(':').length !== keys.length + 3) return false;
  for (const [label, encoded] of keys) {
    if (!/^[A-Za-z0-9_-]{1,32}$/.test(label) || typeof encoded !== 'string') return false;
    const compact = encoded.replace(/[ \t\r\n]/g, '');
    if (!/^[A-Za-z0-9+/]{43}=$/.test(compact)) return false;
    const key = Buffer.from(compact, 'base64');
    const reused = used.some(other => timingSafeEqual(other, key));
    used.push(key);
    if (reused) return false;
  }
  return true;
}

/** Reject a malformed deployment selection before any build, migration or stack action. */
export function validAuditWitnessKey(value, exportRing, invitationRing) {
  if (typeof value !== 'string' || value.length !== 44) return false;
  const bytes = Buffer.from(value, 'base64');
  const used = [bytes];
  try {
    return bytes.length === 32 && bytes.toString('base64') === value
      && distinctFromEncryptionKeys(used, exportRing)
      && distinctFromEncryptionKeys(used, invitationRing);
  } catch { return false; } // JSON parse errors may contain private input.
  finally { for (const key of used) key.fill(0); }
}

// parseEnv accepts aliases and silently trims or replaces assignments. The local
// API requires exact single-line assignments, even in its optional projection.
const rings = ['DataExport__KeyRing', 'InvitationEmail__KeyRing'];
function exactCustodySettings(source, values) {
  for (const key of ['DataExport__AuditWitnessKey', ...rings]) {
    const assignments = [...source.matchAll(new RegExp(`^[ \\t]*(?:export[ \\t]+)?${key}[ \\t]*=.*$`, 'gm'))];
    const value = values[key];
    if (assignments.length !== (value === undefined ? 0 : 1)) return false;
    if (value !== undefined && ![value, "'" + value + "'", '"' + value + '"']
      .some(raw => assignments[0][0] === key + '=' + raw)) return false;
  }
  return true;
}

// Seed only needs the witness. Both managed API launchers also need the full rings.
export function requireApiCustody(values) {
  if (rings.some(key => !values[key]) || !validAuditWitnessKey(values.DataExport__AuditWitnessKey,
      values.DataExport__KeyRing, values.InvitationEmail__KeyRing))
    throw invalidConfiguration();
}

/** Seed and demo share one explicit private-file setting with the deployment child. */
export function auditWitnessEnvironment(source, values, ambient = process.env, webSource = '', { api = false } = {}) {
  const key = 'DataExport__AuditWitnessKey';
  if (source.includes('\0') || webSource.includes('\0')) throw invalidConfiguration();
  const projection = parseEnv(webSource);
  const selected = rings.map(name => {
    const present = [values, ambient, projection].map(input => input[name]).filter(value => value !== undefined);
    if (new Set(present).size > 1) throw invalidConfiguration();
    return present[0];
  });
  if ((api && selected.some(value => !value)) || !exactCustodySettings(source, values) || !exactCustodySettings(webSource, projection)
      || [ambient, projection].some(input => input[key] !== undefined && input[key] !== values[key])
      || !validAuditWitnessKey(values[key], ...selected)) throw invalidConfiguration();
  return { [key]: values[key] };
}

const aliases = new Map([
  ['host', 'host'],
  ['server', 'host'],
  ['port', 'port'],
  ['database', 'database'],
  ['username', 'username'],
  ['user name', 'username'],
  ['userid', 'username'],
  ['user id', 'username'],
  ['uid', 'username'],
  ['password', 'password'],
  ['pwd', 'password'],
  ['psw', 'password'],
]);

// The local demo accepts only these five fields, not the general Npgsql grammar.
// Quoted values preserve semicolons/whitespace and use doubled quote escaping.
function localConnectionFields(source) {
  if (typeof source !== 'string' || /[\u0000-\u0008\u000a-\u001f\u007f]/.test(source))
    throw invalidConfiguration();
  const fields = new Map();
  let index = 0;
  while (index < source.length) {
    while (/[; \t]/.test(source[index] ?? '') && index < source.length) index++;
    if (index === source.length) break;
    const start = index;
    while (index < source.length && source[index] !== '=') {
      if (!/[a-z \t]/i.test(source[index])) throw invalidConfiguration();
      index++;
    }
    if (index === source.length) throw invalidConfiguration();
    const key = aliases.get(source.slice(start, index).trim().toLowerCase());
    if (!key || fields.has(key)) throw invalidConfiguration();
    index++;
    while (index < source.length && /[ \t]/.test(source[index])) index++;
    let value = '';
    const quote = source[index];
    if (quote === '"' || quote === "'") {
      index++;
      let closed = false;
      while (index < source.length) {
        const character = source[index++];
        if (character !== quote) value += character;
        else if (source[index] === quote) {
          value += quote;
          index++;
        } else {
          closed = true;
          break;
        }
      }
      if (!closed) throw invalidConfiguration();
      while (index < source.length && /[ \t]/.test(source[index])) index++;
      if (index < source.length && source[index] !== ';') throw invalidConfiguration();
    } else {
      const start = index;
      while (index < source.length && source[index] !== ';') {
        if (source[index] === '"' || source[index] === "'") throw invalidConfiguration();
        index++;
      }
      value = source.slice(start, index).trim();
    }
    if (!value) throw invalidConfiguration();
    fields.set(key, value);
  }
  return fields;
}

/** Reject stale local credentials in the launcher without giving them to a child process. */
export function validateDemoDatabaseConfiguration(values) {
  authorizationSourceEnvironment(values);
  if (
    values === null ||
    values === undefined ||
    typeof values.POSTGRES_DB !== 'string' ||
    !values.POSTGRES_DB
  )
    throw invalidConfiguration();
  for (const [suffix, role, passwordKey] of [
    ['Migration', 'learnstack_migration', 'LEARNSTACK_MIGRATION_PW'],
    ['Default', 'learnstack_app', 'LEARNSTACK_APP_PW'],
    ['PlatformAdmin', 'learnstack_platform', 'LEARNSTACK_PLATFORM_PW'],
    ['OutboxDispatcher', 'learnstack_outbox_admin', 'LEARNSTACK_OUTBOX_PW'],
  ]) {
    const password = values[passwordKey];
    const fields = localConnectionFields(values[`ConnectionStrings__${suffix}`]);
    const port = fields.get('port') ?? '5432';
    if (
      typeof password !== 'string' ||
      !password ||
      fields.get('username') !== role ||
      fields.get('password') !== password ||
      fields.get('database') !== values.POSTGRES_DB ||
      !['localhost', '127.0.0.1'].includes(fields.get('host')) ||
      !/^\d+$/.test(port) ||
      Number(port) !== 5432
    )
      throw invalidConfiguration();
  }
}

/** An explicitly selected auxiliary pair is complete and nonempty, or absent. */
export function authorizationSourceEnvironment(values) {
  const keys = ['ConnectionStrings__IdentityAuthorization', 'ConnectionStrings__AuthorizationEvidence'];
  const supplied = keys.filter(key => values?.[key] !== undefined);
  if (supplied.length !== 0 && (supplied.length !== keys.length
      || supplied.some(key => typeof values[key] !== 'string' || !values[key].trim() || /[\r\n\0]/.test(values[key]))))
    throw invalidConfiguration();
  return Object.fromEntries(supplied.map(key => [key, values[key]]));
}

/** Every Seeder mode receives only its own credential and process prerequisites. */
export function publicSeederEnvironment(applicationConnectionString, base = process.env) {
  // Setup owns each process group; do not allow reusable MSBuild nodes to outlive it.
  const environment = { DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER: '1', MSBUILDDISABLENODEREUSE: '1' };
  for (const key of ['PATH', 'HOME', 'DOTNET_ROOT', 'TMPDIR', 'APPDATA',
    'HTTP_PROXY', 'HTTPS_PROXY', 'ALL_PROXY', 'NO_PROXY',
    'http_proxy', 'https_proxy', 'all_proxy', 'no_proxy',
    'NODE_EXTRA_CA_CERTS', 'SSL_CERT_FILE', 'SSL_CERT_DIR',
    'NUGET_PACKAGES', 'NUGET_HTTP_CACHE_PATH', 'COREPACK_HOME', 'PNPM_HOME', 'XDG_CACHE_HOME',
    'NPM_CONFIG_CACHE', 'npm_config_cache', 'NPM_CONFIG_STORE_DIR', 'npm_config_store_dir'])
    if (base[key] !== undefined) environment[key] = base[key];
  if (applicationConnectionString !== undefined)
    environment.ConnectionStrings__Default = applicationConnectionString;
  return environment;
}

/** The owned local runtime receives its selected app-role lanes and installed authority. */
export function developmentSeederRuntimeEnvironment(values, base = process.env) {
  const environment = publicSeederEnvironment(undefined, base);
  for (const key of ['ConnectionStrings__Default', 'Identity__AuthorityId', 'Authentication__Tenant__Issuer']) {
    if (typeof values?.[key] !== 'string' || !values[key].trim() || /[\r\n\0]/.test(values[key]))
      throw invalidConfiguration();
    environment[key] = values[key];
  }
  Object.assign(environment, authorizationSourceEnvironment(values));
  // These callers own the documented direct-PostgreSQL Development stack.
  // PgBouncer still requires its explicit pair and independent backend reserves.
  environment.Deployment__Mode = 'Development';
  return environment;
}
