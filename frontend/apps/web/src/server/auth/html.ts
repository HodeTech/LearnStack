import 'server-only';

import { dataRequestRefusalSentence } from '@/components/auth/admin-data-request-labels';
import {
  languageLabel,
  permissionLabel,
  roleLabel,
  statusLabel,
} from '@/components/auth/admin-labels';
import { customFieldMutationContent } from '@/components/auth/custom-field-recovery';
import { BFF_HISTORY_SOURCE } from '@/components/auth/history';
import { publicThemeCss } from '@/components/public/theme';
import { createAdministrationTranslator } from '@/i18n/administration-catalogues';
import type { AdminCopy } from '@/i18n/administration-catalogues';
import type { AuthCopy } from '@/i18n/auth-catalogues';
import { createAuthTranslator } from '@/i18n/auth-catalogues';
import { createPublicTranslator } from '@/i18n/catalogues';

import type { BffPage } from './http-protocol';
import type { PageSite } from './page-contract';
import { isBffRecoveryTarget, isNativeReturnPath } from './session-path';

function scopeContent(page: Extract<BffPage, { kind: 'scope_choices' }>, copy: AuthCopy): string {
  const selection = page.selection;
  const proof = hidden('csrfToken', selection.session.csrfToken);
  const choices = selection.contexts.items
    .map((item) => {
      const name = `<p>${escape(item.tenantName)} — ${escape(item.organizationName ?? copy('entry.tenant'))}</p>`;
      if (item.current)
        return `<li>${name}<p aria-current="true">${escape(copy('entry.scope_current'))}</p></li>`;
      return `<li>${name}<form action="/api/auth/switch" method="post">${proof}${hidden('tenantId', item.tenantId)}${item.organizationId === null ? '' : hidden('organizationId', item.organizationId)}${page.cursor === undefined ? '' : hidden('cursor', page.cursor)}<button type="submit">${escape(item.canUseCurrentHost ? copy('entry.scope_choose') : copy('entry.destination'))}</button></form></li>`;
    })
    .join('');
  const next =
    selection.contexts.hasNextPage && selection.contexts.endCursor !== null
      ? `<p><a href="/api/auth/entry?cursor=${encodeURIComponent(selection.contexts.endCursor)}">${escape(copy('entry.next'))}</a></p>`
      : '';
  return `${choices ? `<ul>${choices}</ul>` : `<p>${escape(copy('entry.scope_empty'))}</p>`}${next}<p><a href="/portal">${escape(copy('entry.scope_back'))}</a></p><p>${escape(copy('shell.signout_scope'))}</p><form action="/api/auth/signout" method="post">${proof}<button type="submit">${escape(copy('shell.signout'))}</button></form>`;
}

const css = `:root{--ls-primary:#075985;--ls-bg:#ffffff;--ls-fg:#172033;--ls-muted:#475569}*{box-sizing:border-box}body{margin:0;background:var(--ls-bg);color:var(--ls-fg);font:1rem/1.6 system-ui,sans-serif}main{width:min(100% - 2rem,36rem);margin:8vh auto;padding:2rem;border:1px solid currentColor;border-radius:.75rem;overflow-wrap:anywhere}h1{line-height:1.25}a{color:inherit;text-decoration:underline}button{max-width:100%;font:inherit;white-space:normal;background:var(--ls-bg);color:var(--ls-fg);border:2px solid currentColor;border-radius:.25rem;padding:.75rem 1rem;cursor:pointer}textarea{width:100%;max-width:100%;min-height:4rem;font:inherit;color:inherit;background:var(--ls-bg);border:1px solid currentColor}input:not([type=hidden]),select{width:100%;max-width:100%;font:inherit;color:inherit;background:var(--ls-bg);border:1px solid currentColor;padding:.5rem}a:focus-visible,button:focus-visible,textarea:focus-visible,input:focus-visible,select:focus-visible,main:focus{outline:3px solid var(--ls-fg);outline-offset:4px}.skip{position:fixed;inset-inline-start:1rem;top:1rem;padding:.75rem;background:var(--ls-bg);transform:translateY(-200%)}.skip:focus{transform:none}`;
const escape = (value: string) =>
  value.replace(
    /[&<>"']/g,
    (character) =>
      ({
        '&': '&amp;',
        '<': '&lt;',
        '>': '&gt;',
        '"': '&quot;',
        "'": '&#39;',
      })[character]!,
  );

const hidden = (name: string, value: string) =>
  `<input type="hidden" name="${escape(name)}" value="${escape(value)}">`;
function activityLink(copy: AuthCopy) {
  return `<p><a href="/account/activity">${escape(copy('entry.activity'))}</a></p>`;
}
function entryContent(page: Extract<BffPage, { kind: 'entry' }>, copy: AuthCopy): string {
  const entry = page.entry;
  if (!entry)
    return `<p>${escape(copy('entry.no_session'))}</p><a href="/api/auth/signin">${escape(copy('shell.signin'))}</a>${activityLink(copy)}`;
  const proof = hidden('csrfToken', entry.csrfToken);
  const signout = `<p>${escape(copy('shell.signout_scope'))}</p><form action="/api/auth/signout" method="post">${proof}<button type="submit">${escape(copy('entry.signout'))}</button></form>`;
  if (entry.displayLabel === null)
    return `<p>${escape(copy('entry.reauthenticate'))}</p>${signout}`;
  const label = `<p>${escape(copy('entry.account'))}: <strong>${escape(entry.displayLabel)}</strong></p><p>${escape(copy('entry.confirm'))}</p>`;
  const retry = `<p><a href="/api/auth/entry">${escape(copy('entry.retry'))}</a></p>`;
  // Both personal routes require an existing account. Public instructions carry no personal information.
  const personal = `${activityLink(copy)}<p><a href="/account/consents">${escape(copy('consents.title'))}</a></p><p><a href="/account/data">${escape(copy('entry.data_requests'))}</a></p>`;
  if (entry.identityState === 'missing')
    return `${label}<p>${escape(copy('entry.missing'))}</p><form action="/api/auth/entry/create" method="post">${proof}<button type="submit">${escape(copy('entry.create'))}</button></form>${retry}${signout}`;
  if (!entry.contexts)
    return `${label}<p>${escape(copy('entry.unavailable'))}</p>${retry}${personal}${signout}`;
  const choices = entry.contexts.items
    .map(
      (item) =>
        `<li><form action="/api/auth/entry/select" method="post">${proof}${hidden('tenantId', item.tenantId)}${item.organizationId === null ? '' : hidden('organizationId', item.organizationId)}${page.cursor === undefined ? '' : hidden('cursor', page.cursor)}<p>${escape(item.tenantName)} — ${escape(item.organizationName ?? copy('entry.tenant'))}</p><button type="submit">${escape(item.canUseCurrentHost ? copy('entry.select') : copy('entry.destination'))}</button></form></li>`,
    )
    .join('');
  const next =
    entry.contexts.hasNextPage && entry.contexts.endCursor !== null
      ? `<p><a href="/api/auth/entry?cursor=${encodeURIComponent(entry.contexts.endCursor)}">${escape(copy('entry.next'))}</a></p>`
      : '';
  return `${label}${choices ? `<ul>${choices}</ul>` : `<p>${escape(copy('entry.empty'))}</p>`}${next}${retry}${personal}${signout}`;
}
function entryFailureContent(
  page: Extract<BffPage, { kind: 'entry_error' }>,
  copy: AuthCopy,
): string {
  const hint =
    page.retryAfterSeconds === undefined
      ? ''
      : `<p>${escape(copy('entry.retry_after'))}: ${page.retryAfterSeconds}</p>`;
  const recovery =
    page.reason === 'reauthenticate'
      ? `<p><a href="/api/auth/signin">${escape(copy('session.reauthenticate'))}</a></p>`
      : `<p><a href="/api/auth/entry">${escape(copy('entry.retry'))}</a></p>`;
  const messages: Record<Extract<BffPage, { kind: 'entry_error' }>['reason'], string> = {
    reauthenticate: copy('entry.failure_reauthenticate'),
    creation_disabled: copy('entry.failure_creation_disabled'),
    denied: copy('entry.failure_denied'),
    busy: copy('entry.failure_busy'),
    unavailable: copy('entry.failure_unavailable'),
  };
  return `<p>${escape(messages[page.reason])}</p>${hint}${recovery}`;
}
function mutationEdits(
  page: Extract<BffPage, { kind: 'mutation_error' }>,
  copy: AuthCopy,
  locale: string,
) {
  const { admin, profile } = createAdministrationTranslator(locale);
  const labels = {
    displayName: copy('mutation.edit_display_name'),
    preferredLocale: copy('mutation.edit_preferred_locale'),
    status: copy('mutation.edit_status'),
    roleIds: copy('mutation.edit_role_ids'),
    grants: copy('mutation.edit_grants'),
    manifestVersion: copy('mutation.edit_manifest_version'),
    email: admin('invitations.recipient'),
    offeredRole: admin('invitations.offered_role'),
    days: admin('invitations.policy_days'),
    presence: admin('invitations.policy_title'),
  };
  const edits = page.fields
    .filter(([name]) => Object.hasOwn(labels, name))
    .map(([name, value]) => {
      let visible = value;
      if (name === 'offeredRole') {
        const role = page.roleLabels?.find((role) => role.roleId === value.split('.', 1)[0]);
        visible = role ? roleLabel(role, admin) : admin('invitations.role_unavailable');
      } else if (name === 'presence') {
        visible =
          value === 'absent'
            ? admin('invitations.policy_default')
            : admin('invitations.policy_stored');
      } else if (name === 'roleIds') {
        const ids: unknown = JSON.parse(value);
        const named = Array.isArray(ids)
          ? ids.map((id) => page.roleLabels?.find((role) => role.roleId === id))
          : [];
        visible =
          named.length === 0
            ? admin('members.no_roles')
            : named.every((role) => role !== undefined)
              ? named.map((role) => roleLabel(role!, admin)).join('\n')
              : copy('mutation.role_labels_unavailable');
      } else if (name === 'grants') {
        const grants = JSON.parse(value) as { scope: 'Tenant' | 'Organization'; key: string }[];
        visible = grants.length
          ? grants.map((grant) => permissionLabel(grant, admin)).join('\n')
          : admin('roles.no_grants');
      } else if (name === 'status' && ['Active', 'Suspended', 'Revoked'].includes(value)) {
        visible = statusLabel(value as 'Active' | 'Suspended' | 'Revoked', admin);
      } else if (name === 'preferredLocale')
        visible = value ? languageLabel(value, locale) : profile('site_default');
      return `<p><label for="mutation-edit-${escape(name)}">${escape(labels[name as keyof typeof labels])}</label><br><textarea id="mutation-edit-${escape(name)}" readonly>${escape(visible)}</textarea>${hidden(name, value)}</p>`;
    })
    .join('');
  return edits
    ? `<section aria-labelledby="submitted-edits"><h2 id="submitted-edits">${escape(copy('mutation.edits_title'))}</h2><p>${escape(copy('mutation.edits_copy'))}</p>${edits}</section>`
    : '';
}
/**
 * A refused invitation form is shown again as an editable form: the submitted value kept, the
 * field marked and named, and the error tied to it. The chosen role travels as a hidden value.
 * Actions with no editable field are told so plainly rather than pointing at fields that are
 * not on the page.
 */
function invitationValidationContent(
  page: Extract<BffPage, { kind: 'mutation_error' }>,
  copy: AuthCopy,
  locale: string,
): string {
  const { admin } = createAdministrationTranslator(locale);
  const values = new Map(page.fields);
  const invalid = new Set(page.invalidFields ?? []);
  const back = `<p><a href="${escape(page.destination)}">${escape(copy('mutation.lookup'))}</a></p>`;
  const proof = (names: readonly string[]) =>
    names
      .filter((name) => values.has(name))
      .map((name) => hidden(name, values.get(name)!))
      .join('');
  const required = ` (${escape(admin('invitations.required'))})`;
  if (page.action === '/api/studio/invitation-create') {
    if (invalid.has('offeredRole') || !values.has('offeredRole'))
      return `<p role="alert">${escape(admin('invitations.invalid_role'))}</p>${back}`;
    // The email is the only field the person can correct here; when the cause is unnamed, mark it.
    return `<p role="alert">${escape(copy('mutation.invitation_validation'))}</p><form action="${escape(page.action)}" method="post">${proof(['csrfToken', 'idempotencyKey', 'offeredRole'])}
      <p><label for="invitation-email">${escape(admin('invitations.recipient'))}${required}</label><br><input id="invitation-email" name="email" type="email" value="${escape(values.get('email') ?? '')}" maxlength="254" required aria-required="true" autocomplete="off" spellcheck="false" aria-invalid="true" aria-describedby="invitation-email-hint invitation-email-error"></p>
      <p id="invitation-email-hint">${escape(admin('invitations.email_hint'))}</p><p id="invitation-email-error">${escape(admin('invitations.invalid_email'))}</p>
      <p>${escape(admin('invitations.role_kept'))}</p><button type="submit">${escape(admin('invitations.send'))}</button></form>${back}`;
  }
  if (page.action === '/api/studio/invitation-policy') {
    return `<p role="alert">${escape(copy('mutation.invitation_validation'))}</p><form action="${escape(page.action)}" method="post">${proof(['csrfToken', 'idempotencyKey', 'presence', 'version'])}
      <p><label for="invitation-lifetime">${escape(admin('invitations.policy_days'))}${required}</label><br><input id="invitation-lifetime" name="days" type="number" min="1" max="30" step="1" value="${escape(values.get('days') ?? '')}" required aria-required="true" aria-invalid="true" aria-describedby="invitation-lifetime-error"></p>
      <p id="invitation-lifetime-error">${escape(admin('invitations.policy_range'))}</p><button type="submit">${escape(admin('invitations.policy_save'))}</button></form>${back}`;
  }
  return `<p role="alert">${escape(copy('mutation.invitation_refused'))}</p>${back}`;
}
/** The labels of the fields `federation-forms.ts` can report; any other name renders no label (Step 4 review C4-10). */
function federationFieldLabel(name: string, admin: AdminCopy): string | null {
  switch (name) {
    case 'displayName':
      return admin('federation.display_name');
    case 'documentUrl':
      return admin('federation.document_url');
    case 'issuerOrEntityId':
      return admin('federation.issuer_input');
    case 'authorizationEndpoint':
      return admin('federation.authorization_endpoint');
    case 'tokenEndpoint':
      return admin('federation.token_endpoint');
    case 'jwksEndpoint':
      return admin('federation.jwks_endpoint');
    case 'userInfoEndpoint':
      return admin('federation.userinfo_endpoint');
    case 'singleSignOnEndpoint':
      return admin('federation.sso_endpoint');
    case 'signingCertificate1':
      return admin('federation.certificate_1');
    case 'signingCertificate2':
      return admin('federation.certificate_2');
    case 'clientId':
      return admin('federation.client_id');
    case 'clientSecret':
      return admin('federation.client_secret');
    default:
      return null;
  }
}
/**
 * ADR-0099: a federation refusal or unsettled outcome. No submitted value, secret or provider text is echoed and
 * nothing is resubmitted; the page itself shows the current state and offers Resume.
 */
function federationMutationContent(
  page: Extract<BffPage, { kind: 'mutation_error' }>,
  copy: AuthCopy,
  locale: string,
): string {
  const { admin } = createAdministrationTranslator(locale);
  const outcome = page.federation?.outcome ?? null;
  const labels = (page.federation?.invalid ?? [])
    .map((name) =>
      name === 'confirm'
        ? page.action.endsWith('-delete')
          ? admin('federation.confirm_delete')
          : admin('federation.confirm_disable')
        : federationFieldLabel(name, admin),
    )
    .filter((label): label is string => label !== null);
  const message =
    page.reason === 'validation'
      ? labels.length
        ? copy('mutation.federation_validation', { fields: labels.join(', ') })
        : copy('mutation.federation_failed')
      : outcome === 'failed'
        ? copy('mutation.federation_failed')
        : outcome === 'drift'
          ? copy('mutation.federation_drift')
          : outcome === 'expired'
            ? copy('mutation.federation_expired')
            : outcome === 'superseded'
              ? copy('mutation.federation_superseded')
              : outcome === 'uncertain' || outcome === 'pending'
                ? copy('mutation.federation_uncertain')
                : page.reason === 'stale'
                  ? copy('mutation.stale')
                  : page.reason === 'denied'
                    ? copy('mutation.denied')
                    : copy('mutation.unavailable');
  return `<p role="alert">${escape(message)}</p><p><a href="/studio/federation">${escape(copy('mutation.federation_back'))}</a></p>`;
}

/**
 * ADR-0106 § 7: a refused or unconfirmed data-request action. A closed refusal has its own sentence and is never
 * retried; a generic outcome keeps the template's sentence and its deliberate same-request retry. No API text is shown.
 */
function dataRequestMutationContent(
  page: Extract<BffPage, { kind: 'mutation_error' }>,
  copy: AuthCopy,
  locale: string,
): string {
  const { admin, dataRequest } = createAdministrationTranslator(locale);
  const refusal = page.dataRequest?.refusal ?? null;
  const generic: Record<Extract<BffPage, { kind: 'mutation_error' }>['reason'], string> = {
    denied: copy('mutation.denied'),
    stale: copy('mutation.stale'),
    in_progress: copy('mutation.in_progress'),
    key_reuse: copy('mutation.key_reuse'),
    unavailable: copy('mutation.unavailable'),
    validation: dataRequest('error.confirmation'),
  };
  const message =
    refusal === null
      ? generic[page.reason]
      : dataRequestRefusalSentence(refusal, admin, dataRequest);
  const own =
    refusal === 'subject_is_requester'
      ? `<p><a href="/account/data">${escape(admin('data_requests.own_data'))}</a></p>`
      : '';
  const retry =
    refusal === null && page.retryable
      ? `<form action="${escape(page.action)}" method="post">${page.fields.map(([name, value]) => hidden(name, value)).join('')}<button type="submit">${escape(copy('mutation.retry'))}</button></form>`
      : '';
  return `<p role="alert">${escape(message)}</p>${own}<p><a href="${escape(page.destination)}">${escape(copy('mutation.lookup'))}</a></p>${retry}`;
}

function mutationContent(
  page: Extract<BffPage, { kind: 'mutation_error' }>,
  copy: AuthCopy,
  locale: string,
  site: PageSite,
): string {
  if (page.action.startsWith('/api/studio/federation-'))
    return federationMutationContent(page, copy, locale);
  if (page.action.startsWith('/api/studio/data-request-'))
    return dataRequestMutationContent(page, copy, locale);
  const customField = customFieldMutationContent(page, locale, site);
  if (customField !== null) return customField;
  if (page.reason === 'validation' && page.action.startsWith('/api/studio/invitation-'))
    return invitationValidationContent(page, copy, locale);
  if (page.reason === 'validation') {
    const { profile } = createAdministrationTranslator(locale);
    const values = new Map(page.fields);
    const invalid = page.invalidFields?.length
      ? page.invalidFields
      : ['displayName', 'preferredLocale'];
    const nameError = invalid.includes('displayName');
    const localeError = invalid.includes('preferredLocale');
    const preferred = values.get('preferredLocale') ?? '';
    const options = [
      '',
      ...site.enabledLocales,
      ...(preferred && !site.enabledLocales.includes(preferred) ? [preferred] : []),
    ]
      .map(
        (tag) =>
          `<option value="${escape(tag)}"${tag === preferred ? ' selected' : ''}>${escape(tag ? languageLabel(tag, locale) : profile('site_default'))}</option>`,
      )
      .join('');
    const proof = page.fields
      .filter(([key]) => ['csrfToken', 'version', 'idempotencyKey', 'membershipId'].includes(key))
      .map(([key, value]) => hidden(key, value))
      .join('');
    return `<p role="alert">${escape(copy('mutation.validation'))}</p><form action="${escape(page.action)}" method="post">${proof}
      <p><label for="profile-display-name">${escape(profile('display_name'))}</label><br><input id="profile-display-name" name="displayName" value="${escape(values.get('displayName') ?? '')}" maxlength="128" aria-invalid="${nameError}" aria-describedby="profile-name-hint${nameError ? ' profile-name-error' : ''}"></p>
      <p id="profile-name-hint">${escape(profile('display_name_hint'))}</p>${nameError ? `<p id="profile-name-error">${escape(profile('invalid_display_name'))}</p>` : ''}
      <p><label for="profile-preferred-locale">${escape(profile('preferred_locale'))}</label><br><select id="profile-preferred-locale" name="preferredLocale" aria-invalid="${localeError}"${localeError ? ' aria-describedby="profile-locale-error"' : ''}>${options}</select></p>
      ${localeError ? `<p id="profile-locale-error">${escape(profile('invalid_preferred_locale'))}</p>` : ''}<button type="submit">${escape(profile('save'))}</button></form><p><a href="${escape(page.destination)}">${escape(copy('mutation.lookup'))}</a></p>`;
  }
  const retry = page.retryable
    ? `<form action="${escape(page.action)}" method="post">${page.fields.map(([name, value]) => hidden(name, value)).join('')}<button type="submit">${escape(copy('mutation.retry'))}</button></form>`
    : '';
  const messages: Record<Extract<BffPage, { kind: 'mutation_error' }>['reason'], string> = {
    denied: copy('mutation.denied'),
    stale: copy('mutation.stale'),
    in_progress: copy('mutation.in_progress'),
    key_reuse: copy('mutation.key_reuse'),
    unavailable: copy('mutation.unavailable'),
    validation: copy('mutation.validation'),
  };
  const edits =
    page.reason === 'stale' || page.reason === 'key_reuse' ? mutationEdits(page, copy, locale) : '';
  return `<p>${escape(messages[page.reason])}</p>${edits}<p><a href="${escape(page.destination)}">${escape(copy('mutation.lookup'))}</a></p>${retry}`;
}

/** Closed native document; escaped values and the one fixed history guard. */
export function renderBffDocument(
  site: PageSite,
  page:
    | BffPage
    | Readonly<{ kind: 'unavailable' | 'busy' }>
    | Readonly<{ kind: 'account_unavailable'; returnPath: '/studio' | '/portal' }>,
): string {
  const locale =
    'locale' in page && page.locale && site.enabledLocales.includes(page.locale)
      ? page.locale
      : site.defaultLocale;
  const ui = createAuthTranslator(locale);
  const { t } = createPublicTranslator(locale);
  const copy = ui.copy;
  const title =
    page.kind === 'account_change'
      ? copy('entry.account_change_title')
      : page.kind === 'scope_choices'
        ? copy('entry.scope_title')
        : page.kind === 'entry' || page.kind === 'entry_error'
          ? copy('entry.title')
          : page.kind === 'mutation_error'
            ? copy('mutation.title')
            : page.kind === 'account_unavailable'
              ? copy('session.unavailable_title')
              : page.kind === 'signin'
                ? copy('signin.title')
                : page.kind === 'unavailable'
                  ? copy('signin.unavailable_title')
                  : copy('error.title');
  const content =
    page.kind === 'account_change'
      ? `<p>${escape(copy('entry.account_change'))}</p><p>${escape(copy('shell.signout_scope'))}</p><form action="/api/auth/signout" method="post">${hidden('csrfToken', page.csrfToken)}<button type="submit">${escape(copy('shell.signout'))}</button></form>`
      : page.kind === 'scope_choices'
        ? scopeContent(page, copy)
        : page.kind === 'entry_error'
          ? entryFailureContent(page, copy)
          : page.kind === 'entry'
            ? entryContent(page, copy)
            : page.kind === 'mutation_error'
              ? mutationContent(page, copy, ui.locale, site)
              : page.kind === 'signin'
                ? `<p>${escape(site.displayName)}</p><p>${escape(copy('signin.description'))}</p>${activityLink(copy)}
      <form action="/api/auth/signin/keycloak" method="post">
      <input type="hidden" name="csrfToken" value="${escape(page.csrfToken)}">
      <input type="hidden" name="returnTo" value="${escape(page.returnPath)}">
      ${page.contextHint === undefined ? '' : hidden('contextHint', page.contextHint)}
      <button type="submit">${escape(copy('signin.continue'))}</button></form>${
        page.federation === undefined
          ? ''
          : `
      <form action="/api/auth/signin/keycloak" method="post">
      <input type="hidden" name="csrfToken" value="${escape(page.csrfToken)}">
      <input type="hidden" name="returnTo" value="${escape(page.returnPath)}">
      ${page.contextHint === undefined ? '' : hidden('contextHint', page.contextHint)}
      <input type="hidden" name="federation" value="1">
      <button type="submit">${escape(copy('signin.federation', { name: page.federation }))}</button></form>`
      }`
                : `<p>${escape(
                    page.kind === 'busy'
                      ? copy('error.busy')
                      : page.kind === 'account_unavailable'
                        ? copy('session.unavailable')
                        : page.kind === 'unavailable'
                          ? copy('signin.unavailable')
                          : copy('error.description'),
                  )}</p>
      ${
        page.kind === 'account_unavailable'
          ? `<p><a href="${escape(page.returnPath)}">${escape(copy('session.retry'))}</a></p><p><a href="/api/auth/signin?returnTo=${encodeURIComponent(page.returnPath)}">${escape(copy('session.reauthenticate'))}</a></p>`
          : page.kind === 'unavailable'
            ? ''
            : `<p><a href="/api/auth/signin">${escape(copy('error.retry'))}</a></p>`
      }
      <p><a href="/${escape(site.defaultLocale)}/courses">${escape(copy('shell.catalog'))}</a></p>`;
  const recovery =
    page.kind === 'mutation_error' && isBffRecoveryTarget(page.destination)
      ? page.destination
      : page.kind === 'entry' ||
          page.kind === 'scope_choices' ||
          page.kind === 'entry_error' ||
          page.kind === 'account_change'
        ? '/api/auth/entry'
        : page.kind === 'account_unavailable' && isNativeReturnPath(page.returnPath)
          ? page.returnPath
          : '/api/auth/signin';
  return `<!doctype html><html lang="${escape(ui.locale)}" dir="${escape(ui.direction)}" data-bff-history-recovery="${escape(recovery)}">
    <head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
    <meta name="robots" content="noindex,nofollow"><title>${escape(title)}</title>
    <style>${css}${publicThemeCss(site.theme) ?? ''}</style><script id="bff-history">${BFF_HISTORY_SOURCE}</script></head>
    <body><a class="skip" href="#main-content">${escape(t('chrome.skip_to_content'))}</a><main id="main-content" tabindex="-1"><h1>${escape(title)}</h1>${content}<noscript><p>${escape(copy('session.javascript_required'))}</p></noscript></main></body></html>`;
}
