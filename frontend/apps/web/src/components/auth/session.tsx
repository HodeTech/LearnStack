'use client';

/* eslint-disable @next/next/no-html-link-for-pages -- Full document navigation prevents protected Router Cache reuse (ADR-0070). */

import { useEffect, useMemo, useRef, useState } from 'react';
import type { ReactNode } from 'react';

import { extendBffSession } from '@/client/bff-session';
import type { NativeReturnPath } from '@/server/auth/session-contract';
import type { SessionProjection } from '@/server/auth/session-projection';

import { draftEditEvent } from './draft-edit';
import { selectChanged } from './select-changed';
import { formatSessionDeadline } from './session-deadline';

const warningLeadMs = 120_000;

type EditControl = HTMLInputElement | HTMLTextAreaElement | HTMLSelectElement;
function editable(control: EventTarget | null): control is EditControl {
  if (control instanceof HTMLSelectElement) return !control.matches(':disabled');
  if (control instanceof HTMLTextAreaElement)
    return !control.readOnly && !control.matches(':disabled');
  return (
    control instanceof HTMLInputElement &&
    !control.matches(':disabled') &&
    !control.readOnly &&
    !['hidden', 'button', 'submit', 'reset', 'image'].includes(control.type)
  );
}

function editedForm(event: Event) {
  const target = event.target;
  if (event.type === draftEditEvent && target instanceof HTMLFormElement) return target;
  return editable(target) ? target.form : null;
}

function changedBeforeHydration(control: EditControl) {
  if (control instanceof HTMLSelectElement) return selectChanged(control);
  if (control instanceof HTMLInputElement && ['checkbox', 'radio'].includes(control.type))
    return control.checked !== control.defaultChecked;
  return control.value !== control.defaultValue;
}

export type SessionLabels = Readonly<{
  warning: string;
  until: string;
  extend: string;
  extending: string;
  extended: string;
  unchanged: string;
  maximum: string;
  failed: string;
  expired: string;
  reauthenticate: string;
  retry: string;
  javascript_required: string;
  unsaved: string;
  extend_unsaved: string;
}>;

/** Only a safe projection and already translated labels cross this client boundary. */
export function SessionControls({
  initial,
  initialDeadline,
  labels,
  children,
  locale,
  returnTo,
  recoveryActions,
}: {
  readonly initial: SessionProjection;
  /** Server-formatted for no-JS users and identical initial markup across ICU versions. */
  readonly initialDeadline: string;
  readonly locale: string;
  readonly labels: SessionLabels;
  readonly children: ReactNode;
  readonly returnTo: NativeReturnPath;
  readonly recoveryActions?: ReactNode;
}) {
  const [session, setSession] = useState(initial);
  // The server already admitted this projection. The first client render must
  // match its markup; evaluate the display clock after hydration, never as authority.
  const [now, setNow] = useState<number | null>(null);
  const [busy, setBusy] = useState(false);
  const [interactive, setInteractive] = useState(false);
  const [outcome, setOutcome] = useState<'extended' | 'unchanged' | 'failed' | null>(null);
  const [failure, setFailure] = useState(0);
  const [dirty, setDirty] = useState(false);
  const inFlight = useRef(false);
  const alive = useRef(true);
  const generation = useRef(0);
  const container = useRef<HTMLDivElement>(null);
  const alert = useRef<HTMLParagraphElement>(null);
  const status = useRef<HTMLOutputElement>(null);
  const extendButton = useRef<HTMLButtonElement>(null);
  const expired = now !== null && now >= session.expiresAt;
  const ended = expired || outcome === 'failed';
  const recovery = session.limitedByAbsolute || outcome === 'unchanged';
  const previousView = useRef({ ended, recovery, failure });
  const hydration = useRef<{ initial: SessionProjection; children: ReactNode } | null>({
    initial,
    children,
  });
  useEffect(() => {
    ++generation.current;
    setSession(initial);
    setNow(Date.now());
    setOutcome(null);
    setFailure(0);
  }, [initial]);
  useEffect(() => {
    alive.current = true;
    setInteractive(true);
    return () => {
      alive.current = false;
    };
  }, []);
  useEffect(() => {
    if (expired) return;
    const expiry = session.expiresAt;
    const warningAt = expiry - warningLeadMs;
    let timer: ReturnType<typeof setTimeout> | undefined;
    // Suspended tabs can miss both boundaries. Reconcile on return without polling
    // or touching the owner's idle deadline, and never reopen an expired projection.
    const reconcile = () => {
      clearTimeout(timer);
      const current = Date.now();
      setNow((previous) => (previous !== null && previous >= expiry ? previous : current));
      if (current < expiry) {
        const next = current < warningAt ? warningAt : expiry;
        timer = setTimeout(reconcile, Math.min(next - current, 2_147_483_647));
      }
    };
    reconcile();
    document.addEventListener('visibilitychange', reconcile);
    window.addEventListener('pageshow', reconcile);
    window.addEventListener('focus', reconcile);
    return () => {
      clearTimeout(timer);
      document.removeEventListener('visibilitychange', reconcile);
      window.removeEventListener('pageshow', reconcile);
      window.removeEventListener('focus', reconcile);
    };
  }, [session.expiresAt, expired]);
  const deadline = useMemo(
    () =>
      session.expiresAt === initial.expiresAt
        ? initialDeadline
        : formatSessionDeadline(locale, session.expiresAt),
    [initial.expiresAt, initialDeadline, locale, session.expiresAt],
  );
  useEffect(() => {
    const root = container.current;
    setDirty(false);
    if (ended || hydration.current?.initial !== initial || hydration.current.children !== children)
      hydration.current = null;
    if (!root || ended) return;
    // Keep only DOM identities: field values stay in their native controls.
    // Replacing the admitted content discards this set and every listener.
    const forms = new Set(
      root.querySelectorAll<HTMLFormElement>('form[data-edited-before-hydration]'),
    );
    // Consume the one-time handoff. A replacement projection starts clean even
    // when React reuses the same form element.
    for (const form of forms) delete form.dataset.editedBeforeHydration;
    // Listeners attach after native editing is already possible. Never
    // recapture the previous projection when React reuses an uncontrolled form.
    if (hydration.current) {
      for (const control of root.querySelectorAll('input,textarea,select')) {
        if (
          editable(control) &&
          control.form &&
          root.contains(control.form) &&
          changedBeforeHydration(control)
        )
          forms.add(control.form);
      }
    }
    let listening = false;
    // A submit is only an attempt. The browser can keep this document alive
    // after a dismissed prompt, a cancelled navigation or a 204 response.
    let submitting: SubmitEvent | undefined;
    let reset: number | undefined;
    const clearAttempt = () => {
      window.clearTimeout(reset);
      submitting = undefined;
    };
    const navigation =
      'navigation' in window && window.navigation instanceof EventTarget ? window.navigation : null;
    const navigate = (event: Event) => {
      if (!submitting) return;
      // GET submissions carry no formData. Match the source form or submitter
      // by identity so a link, reload or history traversal cannot borrow it.
      if ('sourceElement' in event) {
        const source = event.sourceElement;
        if (source !== submitting.target && (!source || source !== submitting.submitter))
          clearAttempt();
      } else if (
        'navigationType' in event &&
        (event.navigationType === 'reload' || event.navigationType === 'traverse')
      )
        clearAttempt();
    };
    const beforeUnload = (event: BeforeUnloadEvent) => {
      const form = submitting?.defaultPrevented ? null : submitting?.target;
      clearAttempt();
      if (
        forms.size === 0 ||
        (forms.size === 1 && form instanceof HTMLFormElement && forms.has(form))
      )
        return;
      event.preventDefault();
      // Older browsers still require returnValue alongside preventDefault.
      event.returnValue = '';
    };
    const synchronize = () => {
      const changed = forms.size > 0;
      setDirty(changed);
      if (changed && !listening) window.addEventListener('beforeunload', beforeUnload);
      if (!changed && listening) window.removeEventListener('beforeunload', beforeUnload);
      listening = changed;
    };
    const edit = (event: Event) => {
      clearAttempt();
      const form = editedForm(event);
      if (!form || !root.contains(form)) return;
      forms.add(form);
      synchronize();
    };
    const submit = (event: SubmitEvent) => {
      clearAttempt();
      const form = event.target;
      if (event.defaultPrevented || !(form instanceof HTMLFormElement) || !forms.has(form)) return;
      const target = event.submitter?.getAttribute('formtarget') ?? form.target;
      if (target && target.toLowerCase() !== '_self') return;
      submitting = event;
      // Native form navigation runs in a later task. Bound a submission that
      // never reaches beforeunload, including in browsers without navigate.
      reset = window.setTimeout(clearAttempt, 1000);
    };
    root.addEventListener(draftEditEvent, edit);
    root.addEventListener('input', edit);
    root.addEventListener('change', edit);
    // React delegates submit to its root. A descendant's validation can still
    // cancel the event after it has bubbled past the protected container.
    window.addEventListener('submit', submit);
    window.addEventListener('click', clearAttempt, true);
    window.addEventListener('keydown', clearAttempt, true);
    navigation?.addEventListener('navigate', navigate);
    synchronize();
    // pagehide confirms departure. A cached protected document returns veiled
    // and must be able to revalidate without asking about the old edits again.
    const retire = () => {
      clearAttempt();
      window.removeEventListener('pagehide', retire);
      root.removeEventListener(draftEditEvent, edit);
      root.removeEventListener('input', edit);
      root.removeEventListener('change', edit);
      window.removeEventListener('submit', submit);
      window.removeEventListener('click', clearAttempt, true);
      window.removeEventListener('keydown', clearAttempt, true);
      navigation?.removeEventListener('navigate', navigate);
      window.removeEventListener('beforeunload', beforeUnload);
      forms.clear();
      setDirty(false);
    };
    window.addEventListener('pagehide', retire);
    return retire;
  }, [initial, children, ended]);
  useEffect(() => {
    const changed =
      ended !== previousView.current.ended ||
      (ended && failure !== previousView.current.failure) ||
      (recovery && !previousView.current.recovery);
    previousView.current = { ended, recovery, failure };
    if (!changed) return;
    // A removed focused descendant falls back to body. Recover that focus, but
    // never interrupt a user who moved to another part of the document.
    const focused = document.activeElement;
    if (focused !== document.body && !container.current?.contains(focused)) return;
    if (ended) alert.current?.focus();
    else if (recovery) status.current?.focus();
    else extendButton.current?.focus();
  }, [ended, recovery, failure]);
  const warning = !ended && now !== null && session.expiresAt - now <= warningLeadMs;
  const signin = '/api/auth/signin?returnTo=' + encodeURIComponent(returnTo);
  async function extend() {
    if (inFlight.current) return;
    // Revalidation must still remove protected controls on failure. Obtain an
    // explicit choice before risking DOM-local edits; never copy them to storage.
    if (dirty && !window.confirm(labels.extend_unsaved)) return;
    inFlight.current = true;
    setBusy(true);
    // A failed check withholds protected content until a later positive result.
    // Starting a retry must not briefly restore the previous projection.
    setOutcome((previous) => (previous === 'failed' ? previous : null));
    const current = generation.current;
    try {
      const updated = await extendBffSession(session.csrfToken);
      if (!alive.current || current !== generation.current) return;
      setOutcome(updated.expiresAt > session.expiresAt ? 'extended' : 'unchanged');
      setSession(updated);
      setNow(Date.now());
    } catch {
      if (alive.current && current === generation.current) {
        setOutcome('failed');
        setFailure((previous) => previous + 1);
      }
    } finally {
      inFlight.current = false;
      if (alive.current) setBusy(false);
    }
  }
  return (
    <div data-bff-protected="true" ref={container}>
      <div aria-live="polite" aria-atomic="true">
        {warning && <p>{labels.warning}</p>}
        {busy && <p>{labels.extending}</p>}
        {!ended && !warning && !busy && outcome === 'extended' && <p>{labels.extended}</p>}
        {!ended && dirty && <p>{labels.unsaved}</p>}
      </div>
      <p>
        {labels.until}: <time dateTime={new Date(session.expiresAt).toISOString()}>{deadline}</time>
      </p>
      {ended ? (
        <>
          <p key={failure} role="alert" tabIndex={-1} ref={alert}>
            {expired ? labels.expired : labels.failed} <a href={signin}>{labels.reauthenticate}</a>
          </p>
          {interactive && !session.limitedByAbsolute && (
            <button type="button" onClick={extend} aria-disabled={busy} aria-busy={busy}>
              {busy ? labels.extending : labels.retry}
            </button>
          )}
        </>
      ) : (
        <>
          {recovery ? (
            <output aria-atomic="true" tabIndex={-1} ref={status}>
              {session.limitedByAbsolute ? labels.maximum : labels.unchanged}{' '}
              <a href={signin}>{labels.reauthenticate}</a>
            </output>
          ) : (
            interactive && (
              <button
                ref={extendButton}
                type="button"
                onClick={extend}
                aria-disabled={busy}
                aria-busy={busy}
              >
                {busy ? labels.extending : labels.extend}
              </button>
            )
          )}
          <div inert={busy}>{children}</div>
        </>
      )}
      {recoveryActions}
      <noscript>
        <p>{labels.javascript_required}</p>
        <a href={signin}>{labels.reauthenticate}</a>
      </noscript>
    </div>
  );
}
