import '#server-only';

import type { ApiResult } from './api-result.js';
import type { AccountSite } from './authenticated-contract.js';
import { isActorId, isTenantId, isPlatformId } from './identity-policy.js';
import { readJsonResponse } from './response-body.js';
import { appError, isSuccess, parseProblem } from './response-policy.js';

export type AuthenticatedFetch = (path: string, init: RequestInit) => Promise<Response>;
export type AuthenticatedServerSdk = {
  getAccountSite(options?: Readonly<{ signal?: AbortSignal }>): Promise<ApiResult<AccountSite>>;
};
export function isAccountSite(value: unknown): value is AccountSite {
  if (!value || typeof value !== 'object' || Array.isArray(value)) return false;
  const object = value as Record<string, unknown>;
  return (
    isActorId(object.actorId) &&
    isTenantId(object.tenantId) &&
    (object.organizationId === null || isPlatformId(object.organizationId)) &&
    isSuccess('GetPublicSite', object.site)
  );
}

/** One exact authenticated GET. Credentials and trusted hop options belong to its injected caller. */
export function createAuthenticatedServerSdk(
  transport: AuthenticatedFetch,
): AuthenticatedServerSdk {
  return Object.freeze({
    async getAccountSite(
      options?: Readonly<{ signal?: AbortSignal }>,
    ): Promise<ApiResult<AccountSite>> {
      const signal = options?.signal;
      if (signal?.aborted) return { kind: 'cancelled' };
      let response: Response;
      try {
        response = await transport('/api/v1/account/site', {
          method: 'GET',
          cache: 'no-store',
          headers: { Accept: 'application/json' },
          signal,
        });
      } catch {
        return { kind: signal?.aborted ? 'cancelled' : 'transport-error' };
      }
      const result = await readJsonResponse(response, 200, signal);
      if (signal?.aborted) return { kind: 'cancelled' };
      if (result.kind !== 'decoded') return result;
      const body = result.value;
      if (response.status === 200)
        return isAccountSite(body)
          ? { kind: 'success', status: 200, data: body }
          : { kind: 'invalid-response', reason: 'invalid-success' };
      const problem = parseProblem(body, response.status);
      return problem
        ? {
            kind: 'api-error',
            status: response.status,
            problem,
            error: appError(problem, response.headers.get('Retry-After')),
          }
        : { kind: 'invalid-response', reason: 'invalid-problem' };
    },
  });
}
