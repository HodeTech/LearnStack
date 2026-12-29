'use client';

import {
  parseCustomFieldNumber,
  decodeCustomFieldChoice,
  decodeCustomFieldText,
} from '@learnstack/sdk';
import type { CustomFieldPatch, JsonValue } from '@learnstack/sdk/administration-server';
import { useEffect, useId, useLayoutEffect, useRef, useState } from 'react';
import type { ReactNode } from 'react';

import { HydratingAnswers } from './custom-field-control-node';
import type { FieldCopy } from './custom-field-controls';
import { fieldPropertyKeys } from './custom-field-schema';
import type { FieldEnvelopeSchema, FieldSchema } from './custom-field-schema';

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
      const baseline = [...control.options].findIndex((option) => option.defaultSelected);
      if (control.selectedIndex === Math.max(0, baseline)) continue;
    } else if (control.value === control.defaultValue) continue;
    edits.set(control.name, control.value);
  }
  return edits.size ? edits : null;
}

function readAnswer(
  schema: FieldSchema,
  fields: FormData,
  path: string,
  required: boolean,
): JsonValue | undefined {
  const text = (name: string) => {
    const value = fields.get(name);
    if (typeof value !== 'string') throw new Error('Incomplete answer');
    return value;
  };
  if (!required && text('presence_' + path) === 'off') return undefined;
  if (schema.type === 'object')
    return Object.fromEntries(
      fieldPropertyKeys(schema).flatMap((key, index) => {
        const value = readAnswer(
          schema.properties[key]!,
          fields,
          path + '_' + index,
          schema.required.includes(key),
        );
        return value === undefined ? [] : [[key, value]];
      }),
    );
  if (schema.type === 'array') {
    const count = parseCustomFieldNumber(text('count_' + path), true);
    if (count < schema.minItems || count > schema.maxItems) throw new Error('Invalid item count');
    return Array.from(
      { length: count },
      (_, index) => readAnswer(schema.items, fields, path + '_' + index, true) as JsonValue,
    );
  }
  const raw = text('answer_' + path);
  if (schema.type === 'string') {
    const value = schema.enum
      ? decodeCustomFieldChoice(raw, schema.enum)
      : decodeCustomFieldText(raw, text('textmode_' + path));
    if ([...value].length < schema.minLength || [...value].length > schema.maxLength)
      throw new Error('Invalid text answer');
    return value;
  }
  if (schema.type === 'boolean') {
    if (raw !== 'true' && raw !== 'false') throw new Error('Invalid choice');
    return raw === 'true';
  }
  const value = parseCustomFieldNumber(raw, schema.type === 'integer');
  if (value < schema.minimum || value > schema.maximum) throw new Error('Invalid numeric answer');
  return value;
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
        value: readAnswer(schemata[index]!.properties.value, fields, index + '_root', true),
      },
    })),
  };
  const payload = JSON.stringify(complete);
  if (new TextEncoder().encode(payload).length > 4096) throw new Error('Answer exceeds its limit');
  const encoded = new URLSearchParams();
  for (const [name, value] of fields) {
    if (typeof value !== 'string') throw new Error('Unsupported answer');
    if (!answerName.test(name) && name !== 'payload') encoded.append(name, value);
  }
  encoded.set('payload', payload);
  if (new TextEncoder().encode(encoded.toString()).length > 16384)
    throw new Error('Request exceeds its limit');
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
  const [enhanced, setEnhanced] = useState(false);
  const [invalid, setInvalid] = useState(false);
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
        setInvalid(false);
      } catch {
        event.preventDefault();
        setInvalid(true);
      }
    };
    const serialize = (event: Event) => {
      if (payload === null || !('formData' in event)) return;
      const data = (event as FormDataEvent).formData;
      for (const name of [...data.keys()]) if (answerName.test(name)) data.delete(name);
      data.set('payload', payload);
      payload = null;
    };
    form.addEventListener('submit', submit);
    form.addEventListener('formdata', serialize);
    return () => {
      form.removeEventListener('submit', submit);
      form.removeEventListener('formdata', serialize);
    };
  }, [enhanced, patch, schemata]);
  useEffect(() => {
    // Never replace a native editor that was focused or changed before hydration.
    // A delayed bundle must not discard an answer the user has started typing.
    const fallback = native.current;
    if (
      !fallback ||
      (!fallback.contains(document.activeElement) &&
        !fallback.querySelector('form[data-edited-before-hydration]') &&
        !editedAnswers(fallback))
    )
      setEnhanced(true);
  }, []);
  return (
    <>
      {complex && !enhanced && (
        <div id={editorId} ref={native}>
          <HydratingAnswers.Provider value={edits}>{nativeFallback}</HydratingAnswers.Provider>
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
        <HydratingAnswers.Provider value={complex ? null : edits}>
          {children}
        </HydratingAnswers.Provider>
      </form>
      {invalid && (
        <p role="alert">
          {copy.errors} {copy.value_budget}
        </p>
      )}
    </>
  );
}
