import type { DataRequestCopy, DataRequestKey } from './data-request-copy.js';

type Activity = 'data' | 'consents';
type Messages = Readonly<{ locale: 'en' | 'tr'; phrase: DataRequestCopy }>;
const escape = (value: string) =>
  value.replace(
    /[&<>"']/g,
    (character) =>
      ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[character]!,
  );

function continuation(activity: Activity, csrf: string, phrase: DataRequestCopy, target = false) {
  if (!/^[A-Za-z0-9_-]{43}$/.test(csrf)) throw new Error('Entry unavailable');
  const label =
    activity === 'data' ? phrase('activity.continue_data') : phrase('activity.continue_consents');
  return `<form method="post" action="/api/auth/entry/continue">
    <input type="hidden" name="csrfToken" value="${csrf}">
    <input type="hidden" name="activity" value="${activity}">
    <button type="submit"${target ? ' id="entry-continue"' : ''}>${escape(label)}</button></form>`;
}

export const skipStyles =
  'main:focus{outline:none}.skip{position:absolute;left:1rem;top:-10rem;background:#fff;padding:.75rem;z-index:1}.skip:focus{top:1rem}';
export function skipToMain(phrase: DataRequestCopy) {
  return (
    '<a class="skip" href="#main">' +
    escape(phrase('common.skip')) +
    '</a><main id="main" tabindex="-1">'
  );
}

/** A fixed GET remains useful after the optional proof expires. It never fetches or renders a record. */
export function activityDocument({ locale, phrase }: Messages, csrf?: string): string {
  const text = (key: DataRequestKey) => escape(phrase(key));
  const paragraph = (key: DataRequestKey) => '<p>' + text(key) + '</p>';
  const instructions = (title: DataRequestKey, keys: readonly DataRequestKey[]) =>
    '<details><summary>' + text(title) + '</summary>' + keys.map(paragraph).join('') + '</details>';
  return `<!doctype html><html lang="${locale}" dir="ltr"><head><meta charset="utf-8">
    <meta name="viewport" content="width=device-width,initial-scale=1"><meta name="robots" content="noindex,nofollow">
    <title>${text('activity.title')}</title>
    <style>body{font:1rem/1.6 system-ui,sans-serif;color:#152238;background:white;margin:2rem auto;padding:0 1rem;max-width:44rem;overflow-wrap:anywhere}h1,h2{line-height:1.25}a{color:#114499}button,summary,a{font:inherit;min-height:44px;cursor:pointer;padding:.5rem 0}button{max-width:100%;padding:.5rem 1rem;border:2px solid currentColor;border-radius:.25rem;background:white;color:#152238}summary{font-weight:bold}details{border-top:1px solid #8a94a6}form{margin-block:1rem}:focus-visible{outline:3px solid #0759b8;outline-offset:3px}${skipStyles}</style>
    </head><body>${skipToMain(phrase)}<h1>${text('activity.title')}</h1>${paragraph('activity.intro')}
    <h2>${text('activity.prepare')}</h2>${paragraph('activity.guidance')}
    ${instructions('export.title', ['export.description', 'export.audit_note', 'export.timing', 'activity.restart'])}
    ${instructions('erasure.title', ['erasure.summary', 'erasure.timing', 'erasure.erased_profile', 'erasure.erased_roles', 'erasure.erased_exports', 'erasure.erased_invitations', 'erasure.kept_intro', 'erasure.kept_consent', 'erasure.kept_invitations', 'erasure.kept_audit', 'erasure.kept_attribution', 'erasure.kept_receipt', 'erasure.kept_uncounted', 'erasure.kept_partial'])}
    ${instructions('closure.title', ['closure.summary', 'closure.warning_email', 'closure.warning_cancel', 'closure.warning_stops', 'closure.warning_no_status', 'closure.warning_data', 'closure.warning_unserved'])}
    ${instructions('activity.consent_title', ['activity.consent_help'])}
    <h2>${text('common.signin_action')}</h2>${paragraph('scope.entry_time_limit')}
    ${csrf ? continuation('data', csrf, phrase) + continuation('consents', csrf, phrase) : ''}
    ${paragraph('activity.signin_help')}<p><a href="/api/auth/signin">${text('common.signin_action')}</a></p>
    </main></body></html>`;
}

export function activityLink(phrase: DataRequestCopy) {
  return '<p><a href="/account/activity">' + escape(phrase('activity.open')) + '</a></p>';
}

// The live region is mounted while empty. Its link only enters the tab order at the warning.
export const warningStyles = `
.entry-reminder{position:sticky;top:0;background:white;color:#152238;display:flex;align-items:center;justify-content:center;flex-wrap:wrap;column-gap:1rem;font-weight:bold;line-height:1.4;max-height:35vh;overflow:auto}
.entry-reminder p{margin:0}
.entry-reminder a{display:inline-flex;align-items:center;min-height:44px;padding:0 .5rem;outline-offset:-3px}
#entry-warning:empty+a{display:none}
.entry-reminder:has(#entry-warning:not(:empty)){border-bottom:2px solid currentColor}
html:has(#entry-warning:not(:empty)){scroll-padding-top:min(9rem,40vh)}
`;

const warningLead = 120_000;

/**
 * Only elapsed time consumes the server budget. A fixed skew cannot end a valid session.
 * The wall clock covers sleep where the monotonic clock pauses. A rollback cannot buy more time.
 */
function deadlineSource(remaining: number) {
  return `(()=>{
    const started=performance.now(),wallStart=Date.now();
    let timer, expired=false;
    const check=()=>{
      if(expired)return;
      clearTimeout(timer);
      const left=${remaining}-Math.max(Date.now()-wallStart,performance.now()-started);
      if(left<=0){
        expired=true;
        document.documentElement.style.visibility='hidden';
        location.replace('/account/activity');
        return;
      }
      if(left<=${warningLead}){
        const warning=document.getElementById('entry-warning');
        if(warning&&!warning.textContent){
          const focus=document.activeElement;
          const previous=focus?.getBoundingClientRect();
          warning.textContent=warning.dataset.message;
          // If the new strip would cover a visible control, keep it in view without taking focus.
          if(focus?.matches('input,button,a')&&previous.bottom>0&&previous.top<innerHeight){
            const rect=focus.getBoundingClientRect();
            if(rect.top<warning.parentElement.getBoundingClientRect().bottom+6||rect.bottom>innerHeight-6){
              focus.scrollIntoView({block:'center'});
            }
          }
        }
      }
      timer=setTimeout(check,left>${warningLead}?left-${warningLead}:left);
    };
    addEventListener('DOMContentLoaded',check);
    addEventListener('focus',check);
    document.addEventListener('visibilitychange',check);
    check();
  })();`;
}

/** Expiry and the two-minute warning reflect the effective deadline, including a shorter provider limit. */
export function retainedDeadline(
  { locale, phrase }: Messages,
  activity: Activity,
  csrf: string,
  ends: number,
  remaining: number,
) {
  if (!Number.isFinite(ends) || !Number.isFinite(remaining))
    throw new Error('Data request response unavailable');
  const budget = Math.max(0, Math.floor(remaining));
  const minutes = Math.floor(budget / 60_000);
  const until = new Date(ends);
  const time = new Intl.DateTimeFormat(locale, {
    dateStyle: 'medium',
    timeStyle: 'medium',
    timeZone: 'UTC',
  }).format(until);
  const duration =
    minutes < 1
      ? phrase('scope.entry_time_under_minute')
      : new Intl.NumberFormat(locale, {
          style: 'unit',
          unit: 'minute',
          unitDisplay: 'long',
        }).format(minutes);
  const warning = escape(phrase('activity.warning'));
  return {
    source: deadlineSource(budget),
    noscript: `<noscript><meta http-equiv="refresh" content="${Math.floor(budget / 1000)};url=/account/activity"></noscript>`,
    reminder: `<div class="entry-reminder"><p id="entry-warning" aria-live="polite" aria-atomic="true" data-message="${warning}">${budget <= warningLead ? warning : ''}</p><a href="#entry-continue">${escape(phrase('activity.jump'))}</a></div>`,
    panel: `<div class="notice"><p>${escape(phrase('scope.entry_time_limit'))}</p>
      <dl><dt>${escape(phrase('scope.entry_time_until'))}</dt><dd><time datetime="${until.toISOString()}">${escape(time)} UTC</time></dd>
      <dt>${escape(phrase('scope.entry_time_left'))}</dt><dd>${escape(duration)}</dd></dl>
      <noscript><p>${escape(phrase('activity.noscript'))}</p></noscript>
      ${continuation(activity, csrf, phrase, true)}
      ${activityLink(phrase)}
      <form method="post" action="/api/auth/signout"><input type="hidden" name="csrfToken" value="${csrf}"><button type="submit">${escape(phrase('activity.signout'))}</button></form>
      </div>`,
  };
}
