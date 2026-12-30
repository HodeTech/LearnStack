'use client';

import type { CustomFieldPatch } from '@learnstack/sdk/administration-server';
import { useEffect, useId, useLayoutEffect, useRef, useState } from 'react';
import type { ReactNode } from 'react';

import { AnswerError, readAnswer } from './custom-field-answer';
import type { AnswerIssue } from './custom-field-answer';
import {
  ActiveAnswerValidation,
  AnswerFeedback,
  HydratingAnswers,
} from './custom-field-control-node';
import type { FieldCopy } from './custom-field-controls';
import type { FieldEnvelopeSchema } from './custom-field-schema';
import { selectChanged } from './select-changed';

const answerName = /^(?:answer|presence|count|textmode)_/;

// React 19 initializes a prefilled textarea before refs and effects run. Read
// only this editor's changed answer controls, never proof fields or metadata.
function editedAnswers(editor: HTMLElement | null) {
  if (!editor) return null;
  const edits = new Map<string, string>();
  for (const control of editor.querySelectorAll<
    HTMLInputElement | HTMLTextAreaElement | HTMLSelectElement
  >('input, textarea, select')) {
    if (!answerName.test(control.name)) continue;
    if (control instanceof HTMLSelectElement) {
      if (!selectChanged(control)) continue;
    } else if (control.value === control.defaultValue) continue;
    edits.set(control.name, control.value);
  }
  return edits.size ? edits : null;
}

function answerControl(form: HTMLFormElement, name: string) {
  const control = name ? form.elements.namedItem(name) : null;
  if (
    control instanceof HTMLInputElement ||
    control instanceof HTMLTextAreaElement ||
    control instanceof HTMLSelectElement
  )
    return control;
  return null;
}

function answerLocation(form: HTMLFormElement, name: string) {
  const control = answerControl(form, name);
  if (!control) return '';
  const labels = [control.labels?.[0]?.textContent];
  let group = control.closest('fieldset.custom-field-group');
  while (group) {
    labels.unshift(group.querySelector(':scope > legend')?.textContent);
    group = group.parentElement?.closest('fieldset.custom-field-group') ?? null;
  }
  return labels.filter(Boolean).join(' › ');
}

// WebKit can leave focus outside the viewport after a long form changes
// height. Scroll once, after the target and its ancestors are visible.
function focusAndReveal(target: HTMLElement) {
  target.focus({ preventScroll: true });
  target.scrollIntoView?.({ block: 'center' });
}

function focusAnswer(form: HTMLFormElement, name: string) {
  const control = answerControl(form, name);
  if (!control) return;
  for (
    let parent = control.parentElement;
    parent && parent !== form;
    parent = parent.parentElement
  ) {
    if (parent instanceof HTMLDetailsElement) parent.open = true;
  }
  focusAndReveal(control);
}

type CustomFieldNativeFormProps = Readonly<{
  action: string;
  patch: CustomFieldPatch;
  schemata: readonly FieldEnvelopeSchema[];
  complex: boolean;
  copy: FieldCopy;
  children: ReactNode;
  nativeFallback?: ReactNode;
}>;

function prepareSubmission(
  form: HTMLFormElement,
  patch: CustomFieldPatch,
  schemata: readonly FieldEnvelopeSchema[],
) {
  const fields = new FormData(form);
  const complete = {
    ...patch,
    set: patch.set.map((operation, index) => ({
      ...operation,
      envelope: {
        value: readAnswer(schemata[index]!.properties.value, fields, String(index), true),
      },
    })),
  };
  const payload = JSON.stringify(complete);
  if (new TextEncoder().encode(payload).length > 4096) throw new AnswerError('', 'answer_size');
  const encoded = new URLSearchParams();
  for (const [name, value] of fields) {
    if (typeof value !== 'string') throw new Error('Unsupported answer');
    if (!answerName.test(name) && name !== 'payload') encoded.append(name, value);
  }
  encoded.set('payload', payload);
  if (new TextEncoder().encode(encoded.toString()).length > 16384)
    throw new AnswerError('', 'answer_size');
  return payload;
}

/** Keep native navigation while submitting only the canonical answer, not hundreds of control names. */
export function CustomFieldNativeForm({
  action,
  patch,
  schemata,
  complex,
  copy,
  children,
  nativeFallback,
}: CustomFieldNativeFormProps) {
  const formRef = useRef<HTMLFormElement>(null);
  const native = useRef<HTMLDivElement>(null);
  const editorId = useId();
  const [edits, setEdits] = useState(() =>
    typeof document === 'undefined' ? null : editedAnswers(document.getElementById(editorId)),
  );
  const [editor, setEditor] = useState<'native' | 'retained' | 'enhanced'>('native');
  const enhanced = editor === 'enhanced';
  const [issue, setIssue] = useState<(AnswerIssue & { location: string }) | null>(null);
  const summary = useRef<HTMLParagraphElement>(null);
  // A newly inserted live region can go unheard. Only a rejected submission
  // creates a new issue, including a retry of the same invalid answer.
  useLayoutEffect(() => {
    if (issue && summary.current) focusAndReveal(summary.current);
  }, [issue]);
  function goToAnswer(control: string) {
    const form = native.current?.querySelector('form') ?? formRef.current;
    if (form) focusAnswer(form, control);
  }
  useLayoutEffect(() => {
    if (!edits) return;
    const form = complex ? native.current?.querySelector('form') : formRef.current;
    if (form) form.dataset.editedBeforeHydration = '';
    // Each controlled field has adopted its own edit. Retain just the form's
    // dirty marker for session navigation and discard the temporary handoff.
    setEdits(null);
  }, [complex, edits]);
  useLayoutEffect(() => {
    // Whichever editor stays visible owns both validation and the one-shot
    // payload. Never submit the full list of fallback controls after hydration.
    const form = native.current?.querySelector('form') ?? formRef.current;
    if (!form) return;
    let payload: string | null = null;
    const submit = (event: Event) => {
      // FormData construction itself can dispatch formdata.
      payload = null;
      try {
        payload = prepareSubmission(form, patch, schemata);
        setIssue(null);
      } catch (error) {
        event.preventDefault();
        const { control, code } =
          error instanceof AnswerError ? error : new AnswerError('', 'answer_invalid');
        setIssue({ control, code, location: answerLocation(form, control) });
      }
    };
    const serialize = (event: Event) => {
      if (payload === null || !('formData' in event)) return;
      const data = (event as FormDataEvent).formData;
      // Deleting while iterating a live FormData skips the next field.
      const controls = [...data.keys()].filter((name) => answerName.test(name));
      for (const name of controls) data.delete(name);
      data.set('payload', payload);
      payload = null;
    };
    const clearFeedback = (event: Event) => {
      const control = event.target;
      if (
        !(
          control instanceof HTMLSelectElement ||
          control instanceof HTMLInputElement ||
          control instanceof HTMLTextAreaElement
        )
      )
        return;
      setIssue((previous) => {
        if (!previous?.control || previous.control === control.name) return null;
        // Only a change to this answer or one of its ancestors can hide the error.
        const path = control.name.replace(/^(?:count|presence|textmode)_/, '');
        const affected = previous.control.replace(/^(?:count|answer)_/, '');
        if (affected === path || affected.startsWith(path + '_')) return null;
        return previous;
      });
    };
    form.addEventListener('input', clearFeedback);
    form.addEventListener('change', clearFeedback);
    form.addEventListener('submit', submit);
    form.addEventListener('formdata', serialize);
    return () => {
      form.removeEventListener('input', clearFeedback);
      form.removeEventListener('change', clearFeedback);
      form.removeEventListener('submit', submit);
      form.removeEventListener('formdata', serialize);
    };
  }, [enhanced, patch, schemata]);
  useEffect(() => {
    // Never replace a native editor that was focused or changed before hydration.
    // A delayed bundle must not discard an answer the user has started typing.
    const fallback = native.current;
    const retain =
      fallback &&
      (fallback.contains(document.activeElement) ||
        fallback.querySelector('form[data-edited-before-hydration]') ||
        editedAnswers(fallback));
    // Once the submit listener owns numeric padding checks, the native pattern
    // would reject even an unused draft before the listener could exclude it.
    setEditor(retain ? 'retained' : 'enhanced');
  }, []);
  return (
    <ActiveAnswerValidation.Provider value={editor !== 'native'}>
      {complex && !enhanced && (
        <div id={editorId} ref={native}>
          <AnswerFeedback.Provider value={issue}>
            <HydratingAnswers.Provider value={edits}>{nativeFallback}</HydratingAnswers.Provider>
          </AnswerFeedback.Provider>
        </div>
      )}
      <form
        id={complex ? undefined : editorId}
        ref={formRef}
        action={action}
        method="post"
        className="custom-field-editor"
        hidden={complex && !enhanced}
      >
        <AnswerFeedback.Provider value={complex && !enhanced ? null : issue}>
          <HydratingAnswers.Provider value={complex ? null : edits}>
            {children}
          </HydratingAnswers.Provider>
        </AnswerFeedback.Provider>
      </form>
      {issue && (
        <div role="alert" aria-live="polite">
          <p ref={summary} tabIndex={-1}>
            {copy[issue.code]}
          </p>
          {issue.location && (
            <button type="button" onClick={() => goToAnswer(issue.control)}>
              {copy.go_to_answer} <bdi>{issue.location}</bdi>
            </button>
          )}
        </div>
      )}
    </ActiveAnswerValidation.Provider>
  );
}
