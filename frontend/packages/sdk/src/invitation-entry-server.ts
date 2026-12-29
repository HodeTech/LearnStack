import '#server-only';

import {
  fields,
  identifier,
  invitationEmail,
  object,
  text,
  version,
  utcInstant,
} from './administration-policy.js';
import type { ApiResult } from './api-result.js';
import type { components } from './generated/schema.js';
import { isTenantId, ROLE_TEMPLATES } from './identity-policy.js';
import { readJsonResponse } from './response-body.js';
import { appError, parseProblem } from './response-policy.js';

export type InvitationEntryInput = components['schemas']['InvitationEntryInput'];
export type InvitationInspection = components['schemas']['InvitationInspectionResponse'];
export type InvitationAcceptance = components['schemas']['InvitationAcceptanceResponse'];
export type InvitationEntryFetch = (path: string, init: RequestInit) => Promise<Response>;
export type InvitationEntryOptions = Readonly<{ signal?: AbortSignal }>;
export type InvitationAcceptOptions = InvitationEntryOptions & Readonly<{ version: string }>;
const base = '/api/v1/identity/invitation-entry/';
const responseBytes = 16 * 1024;

/** The native transport enforces this budget on the first read, including API errors. */
export function invitationEntryResponseLimit(path: string): number | undefined {
  return path.startsWith(base) ? responseBytes : undefined;
}

function input(value: unknown): value is InvitationEntryInput {
  return (
    fields(value, ['invitationId', 'code']) &&
    identifier(value.invitationId) &&
    typeof value.code === 'string' &&
    value.code.startsWith(value.invitationId + '.') &&
    /^[A-Za-z0-9_-]{42}[AEIMQUYcgkosw048]$/.test(value.code.slice(37))
  );
}
function success(value: unknown, inspection: boolean, id: string): boolean {
  if (
    !fields(
      value,
      inspection
        ? [
            'invitationId',
            'version',
            'expiresAt',
            'tenantLabel',
            'organizationLabel',
            'roleId',
            'roleKey',
            'roleScope',
            'verifiedEmail',
          ]
        : ['invitationId', 'version', 'membershipId', 'disposition', 'tenantId', 'organizationId'],
    ) ||
    value.invitationId !== id ||
    !version(value.version)
  )
    return false;
  if (!inspection)
    return (
      identifier(value.membershipId) &&
      isTenantId(value.tenantId) &&
      (value.organizationId === null || identifier(value.organizationId)) &&
      (value.disposition === 'created' || value.disposition === 'already_member')
    );
  return (
    // Tenancy accepts control characters in a stored name; the renderer shows one clean line.
    text(value.tenantLabel, 200, false, true) &&
    (value.organizationLabel === null || text(value.organizationLabel, 200, false, true)) &&
    identifier(value.roleId) &&
    typeof value.roleKey === 'string' &&
    typeof value.roleScope === 'string' &&
    ROLE_TEMPLATES.includes(value.roleKey + ':' + value.roleScope) &&
    (value.roleScope === 'Tenant'
      ? value.organizationLabel === null
      : value.organizationLabel !== null) &&
    invitationEmail(value.verifiedEmail) &&
    value.verifiedEmail === value.verifiedEmail.toLowerCase() &&
    utcInstant(value.expiresAt)
  );
}
/** Three exact POSTs. The injected native server transport owns current credentials and source proof. */
export function createInvitationEntryServerSdk(transport: InvitationEntryFetch) {
  async function request<T>(
    action: 'inspections' | 'acceptances' | 'results',
    value: InvitationEntryInput,
    options?: InvitationEntryOptions | InvitationAcceptOptions,
  ): Promise<ApiResult<T>> {
    let signal: AbortSignal | undefined;
    let body: string;
    let invitationId: string;
    const headers: Record<string, string> = {
      Accept: 'application/json',
      'Content-Type': 'application/json',
    };
    try {
      if (
        !input(value) ||
        (options !== undefined &&
          (!object(options) ||
            Reflect.ownKeys(options).some(
              (key) => key !== 'signal' && !(action === 'acceptances' && key === 'version'),
            )))
      )
        return { kind: 'invalid-request' };
      signal = options?.signal;
      if (signal !== undefined && !(signal instanceof AbortSignal))
        return { kind: 'invalid-request' };
      if (signal?.aborted) return { kind: 'cancelled' };
      if (action === 'acceptances') {
        if (
          !options ||
          !Object.hasOwn(options, 'version') ||
          !('version' in options) ||
          !version(options.version)
        )
          return { kind: 'invalid-request' };
        headers['If-Match'] = '"' + options.version + '"';
      }
      invitationId = value.invitationId;
      body = JSON.stringify({ invitationId, code: value.code });
    } catch {
      return { kind: 'invalid-request' };
    }
    let response: Response;
    try {
      response = await transport(base + action, {
        method: 'POST',
        cache: 'no-store',
        headers,
        body,
        signal,
      });
    } catch {
      return { kind: signal?.aborted ? 'cancelled' : 'transport-error' };
    }
    const result = await readJsonResponse(response, 200, signal, {
      successBytes: responseBytes,
      problemBytes: responseBytes,
      clearChunks: true,
    });
    if (signal?.aborted) return { kind: 'cancelled' };
    if (result.kind !== 'decoded') return result;
    const parsed = result.value;
    if (response.status !== 200) {
      const problem = parseProblem(parsed, response.status);
      return problem
        ? {
            kind: 'api-error',
            status: response.status,
            problem,
            error: appError(problem, response.headers.get('Retry-After')),
          }
        : { kind: 'invalid-response', reason: 'invalid-problem' };
    }
    if (
      !success(parsed, action === 'inspections', invitationId) ||
      response.headers.get('ETag') !== '"' + (parsed as { version: string }).version + '"' ||
      response.headers.get('Cache-Control') !== 'no-store' ||
      response.headers.has('Location') ||
      response.headers.has('Idempotency-Replayed') ||
      response.headers.has('Set-Cookie')
    )
      return { kind: 'invalid-response', reason: 'invalid-success' };
    return { kind: 'success', status: 200, data: parsed as T };
  }
  return Object.freeze({
    inspectInvitation: (value: InvitationEntryInput, options?: InvitationEntryOptions) =>
      request<InvitationInspection>('inspections', value, options),
    acceptInvitation: (value: InvitationEntryInput, options: InvitationAcceptOptions) =>
      request<InvitationAcceptance>('acceptances', value, options),
    /** Explicit recovery after an uncertain acceptance; no automatic retry or conditional header. */
    getOwnInvitationResult: (value: InvitationEntryInput, options?: InvitationEntryOptions) =>
      request<InvitationAcceptance>('results', value, options),
  });
}
export type InvitationEntryServerSdk = ReturnType<typeof createInvitationEntryServerSdk>;
