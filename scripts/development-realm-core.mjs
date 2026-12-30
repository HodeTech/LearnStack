import { buildRealmPlan, buildRealmPreparation, nativeWebScopeDetachmentPath } from './development-realm-plan.mjs';
import { realmJson, realmRequest } from './development-realm-http.mjs';
import { RealmError, refuse } from './development-realm-errors.mjs';
import { planEventReader, planFederationAdmin, planAccountRemoval, eventReaderDefaultRoleDetachment } from './development-event-reader.mjs';
import { planFederationRealm } from './development-realm-federation.mjs';
import { accountRetirementDetachment } from './development-realm-account.mjs';

export const realmPassMilliseconds = 120000;

/** Internal core for the owned launcher and isolated provider tests; no CLI overrides. */
export async function reconcileRealm({ baseUrl, expectedIssuer, adminUsername, adminPassword,
  webSecret, demoPassword, eventReaderSecret, federationSecret, accountRemovalSecret, manifest, desired, backchannel, signal, ca, transport = realmRequest, afterVerified }) {
  let base;
  try { base = new URL(baseUrl); }
  catch { refuse('preflight', 'configuration'); }
  if (!['localhost', '127.0.0.1', '[::1]'].includes(base.hostname)
      || base.pathname !== '/' || base.search || base.hash || base.username || base.password
      || !['http:', 'https:'].includes(base.protocol)
      || expectedIssuer !== new URL('realms/learnstack', base).href
      || !adminUsername || !adminPassword || !webSecret)
    refuse('preflight', 'configuration');
  const deadline = AbortSignal.timeout(realmPassMilliseconds);
  const active = signal ? AbortSignal.any([signal, deadline]) : deadline;
  let mutations = 0;
  let preparationDispatched = false;
  let stage = 'discovery';
  const request = async (path, options = {}, dispatched) => {
    if (active.aborted) refuse(options.stage, signal?.aborted ? 'cancelled' : 'deadline');
    let result;
    try {
      const url = new URL(path, base);
      const requestOptions = { ...options, signal: active, ca };
      dispatched?.();
      result = await transport(url, requestOptions);
    } catch (error) {
      if (active.aborted) refuse(options.stage, signal?.aborted ? 'cancelled' : 'deadline');
      throw error;
    }
    if (active.aborted) refuse(options.stage, signal?.aborted ? 'cancelled' : 'deadline');
    return result;
  };
  try {
    const discovery = await request('realms/learnstack/.well-known/openid-configuration', { stage: 'discovery' });
    if (discovery.status !== 200 || document(discovery, 'discovery').issuer !== expectedIssuer)
      refuse('discovery', 'configuration');
    stage = 'authentication';
    let token;
    let refreshToken;
    let expiresAt = 0;
    let refreshes = 0;
    const authenticate = async form => {
      // Reserve the complete exchange budget before the token expires. Refresh
      // is proactive and bounded; no failed Admin request is ever replayed.
      const started = performance.now();
      const authentication = await request('realms/master/protocol/openid-connect/token', {
        method: 'POST', stage: 'authentication', form: { client_id: 'admin-cli', ...form },
      });
      if (authentication.status !== 200) refuse('authentication', 'status');
      const value = document(authentication, 'authentication');
      if (typeof value.access_token !== 'string' || !value.access_token || /[\r\n]/.test(value.access_token)
        || !Number.isSafeInteger(value.expires_in) || value.expires_in <= 5
        || typeof value.refresh_token !== 'string' || !value.refresh_token || /[\r\n]/.test(value.refresh_token))
        refuse('authentication', 'response');
      token = value.access_token;
      refreshToken = value.refresh_token;
      expiresAt = started + value.expires_in * 1000 - 5000;
    };
    await authenticate({ grant_type: 'password', username: adminUsername, password: adminPassword });
    const authenticatedRequest = async (path, options, dispatched) => {
      if (performance.now() >= expiresAt) {
        if (refreshes >= 2) refuse('authentication', 'deadline');
        refreshes++;
        await authenticate({ grant_type: 'refresh_token', refresh_token: refreshToken });
      }
      return request(path, { ...options, bearer: token }, dispatched);
    };
    stage = 'version';
    const version = await authenticatedRequest('admin/serverinfo', { stage: 'version' });
    if (version.status !== 200 || document(version, 'version').systemInfo?.version !== '26.7.5')
      refuse('version', 'unsupported');
    stage = 'plan';
    const admin = {
      get: async (path) => {
        const result = await authenticatedRequest(adminPath(path), { stage });
        if (result.status !== 200) refuse(stage, 'status');
        return realmJson(result, stage);
      },
      put: async (path, body) => {
        const result = await authenticatedRequest(adminPath(path), { method: 'PUT', json: body, stage }, () => { mutations++; });
        if (result.status < 200 || result.status >= 300) refuse(stage, 'status');
        return result.status;
      },
      // Deliberately not a generic DELETE API: each detach* entry below accepts only an opaque
      // binding minted by its own planner, which alone names the one path it may delete.
      detachNativeWebScope: async binding => {
        const path = nativeWebScopeDetachmentPath(binding, stage);
        const result = await authenticatedRequest(adminPath(path), { method: 'DELETE', stage }, () => { mutations++; });
        if (result.status !== 204) refuse(stage, 'status');
      },
      // Only an opaque binding minted by the account-retirement planner can name a
      // default-role composite or a persona's direct account grant (ADR-0099).
      detachAccountGrant: async binding => {
        const { path, body } = accountRetirementDetachment(binding);
        const result = await authenticatedRequest(adminPath(path), { method: 'DELETE', json: body, stage }, () => { mutations++; });
        if (result.status !== 204) refuse(stage, 'status');
      },
      detachNewEventReaderDefault: async binding => {
        const { path, body } = eventReaderDefaultRoleDetachment(binding);
        const result = await authenticatedRequest(adminPath(path), { method: 'DELETE', json: body, stage }, () => { mutations++; });
        if (result.status !== 204) refuse(stage, 'status');
      },
      post: async (path, body) => {
        const result = await authenticatedRequest(adminPath(path), { method: 'POST', json: body, stage }, () => { mutations++; });
        if ((result.status < 200 || result.status >= 300) && result.status !== 409) refuse(stage, 'status');
        return { status: result.status, ...(path === 'partialImport' && result.status === 200 ? { body: document(result, stage) } : {}) };
      },
    };
    // Keycloak substitutes variables at first import. Admin partialImport needs
    // the selected create-only password explicitly, never the placeholder text.
    if (demoPassword !== undefined) {
      if (typeof demoPassword !== 'string' || demoPassword.length < 12 || demoPassword.includes('${'))
        refuse('preflight', 'configuration');
      desired = structuredClone(desired);
      for (const user of desired.users.filter(user => !user.serviceAccountClientId)) {
        if (user.credentials?.[0]?.value !== '${KEYCLOAK_DEMO_PASSWORD}') refuse('plan', 'unsupported');
        user.credentials[0].value = demoPassword;
      }
    }
    const reader = eventReaderSecret === undefined ? null : await planEventReader(admin, eventReaderSecret);
    const preparation = await buildRealmPreparation({ admin, desired, manifest, webSecret, backchannel });
    if (preparation) {
      stage = 'prepare';
      const response = await authenticatedRequest(adminPath('users/profile'), {
        method: 'PUT', json: preparation.profile, stage,
      }, () => { preparationDispatched = true; mutations++; });
      if (response.status !== 200) refuse(stage, 'status');
      document(response, stage);
      await preparation.verify(await admin.get('users/profile'));
      stage = 'plan';
    }
    // Preparation's projections and actions never cross this full fresh read.
    const plan = await buildRealmPlan({ admin, desired, manifest, webSecret, backchannel });
    // ADR-0099 realm invariants and the federation admin client: read-only plans, completed
    // before the first ordinary write and applied after the main plan's own readback.
    const federationAdmin = federationSecret === undefined ? null : await planFederationAdmin(admin, federationSecret);
    // ADR-0107 section 7: the closure's account-removal client, planned and applied the same way.
    const accountRemoval = accountRemovalSecret === undefined ? null : await planAccountRemoval(admin, accountRemovalSecret);
    const federation = await planFederationRealm(admin, desired);
    stage = 'apply';
    for (const action of plan.actions) {
      if (active.aborted) refuse(stage, signal?.aborted ? 'cancelled' : 'deadline');
      await action.apply();
    }
    stage = 'readback';
    await plan.verify();
    for (const owned of [reader, federationAdmin, accountRemoval, federation]) {
      if (!owned) continue;
      stage = 'apply';
      await owned.apply();
      stage = 'readback';
      await owned.verify();
    }
    const remaining = await buildRealmPlan({ admin, desired, manifest, webSecret, backchannel });
    if (remaining.actions.length !== 0) refuse(stage, 'readback_conflict');
    stage = 'readback';
    if ((await planFederationRealm(admin, desired)).changed
      || federationSecret !== undefined && (await planFederationAdmin(admin, federationSecret)).changed
      || accountRemovalSecret !== undefined && (await planAccountRemoval(admin, accountRemovalSecret)).changed)
      refuse(stage, 'readback_conflict');
    if (afterVerified) {
      stage = 'identity';
      if (active.aborted) refuse(stage, signal?.aborted ? 'cancelled' : 'deadline');
      await afterVerified(Object.freeze({ version: 1, issuer: expectedIssuer,
        users: remaining.providerSubjects() }));
      if (active.aborted) refuse(stage, signal?.aborted ? 'cancelled' : 'deadline');
    }
    return Object.freeze({ mutations, ...(preparationDispatched ? { preparationDispatched: true } : {}) });
  } catch (error) {
    if (error instanceof RealmError) {
      if (preparationDispatched && error.preparationDispatched !== true)
        throw new RealmError(error.stage, error.reason, true);
      throw error;
    }
    throw new RealmError(stage, stage === 'identity' ? 'seed_refused' : 'response', preparationDispatched);
  }
}

function document(result, stage) {
  const value = realmJson(result, stage);
  if (!value || typeof value !== 'object' || Array.isArray(value)) refuse(stage, 'response');
  return value;
}

function adminPath(path) {
  if (typeof path !== 'string' || path.startsWith('/') || /[\r\n#\\]/.test(path)
      || path.split(/[/?]/).includes('..')) refuse('plan', 'configuration');
  return `admin/realms/learnstack/${path}`;
}
