import { decodeCustomFieldText } from '@learnstack/sdk';
import { act, fireEvent } from '@testing-library/react';
import { StrictMode } from 'react';
import { hydrateRoot } from 'react-dom/client';
import type { Root } from 'react-dom/client';
import { renderToString } from 'react-dom/server';
import { expect, it, vi } from 'vitest';

import enAdmin from '@/i18n/messages/en/admin.json';
import enAuth from '@/i18n/messages/en/auth.json';

import { FieldControls, StaticFieldControls } from './custom-field-controls';
import { CustomFieldNativeForm } from './custom-field-native-form';
import { envelopeSchema } from './custom-field-schema';
import { SessionControls } from './session';

const operation = {
  conceptKey: 'example',
  definitionId: '019a154b-0000-7000-8000-000000000011',
  schemaVersion: 1,
  envelope: { value: null },
  consentEvidenceId: null,
};
const patch = { set: [operation], remove: [] };
const proof = { csrfToken: 'A'.repeat(43), idempotencyKey: 'K'.repeat(43), version: '7' };

// Exercise native constraint validation and our submit handler, stopping only
// the final navigation which jsdom cannot perform.
function requestSubmission(form: HTMLFormElement) {
  let accepted: boolean | undefined;
  const observe = (event: SubmitEvent) => {
    accepted = !event.defaultPrevented;
    event.preventDefault();
  };
  form.addEventListener('submit', observe);
  act(() => form.requestSubmit());
  form.removeEventListener('submit', observe);
  return accepted;
}

// jsdom does not emit the browser's formdata event on native submission.
function submittedFields(form: HTMLFormElement) {
  expect(requestSubmission(form)).toBe(true);
  const data = new FormData(form);
  const event = new Event('formdata');
  Object.defineProperty(event, 'formData', { value: data });
  form.dispatchEvent(event);
  return data;
}

it.each([
  { initial: 'old', typed: 'new\\text\nline', mode: 'plain', focused: true },
  { initial: 'old', typed: 'new\\text\nline', mode: 'plain', focused: false },
  { initial: '', typed: 'answer', mode: 'plain', focused: false },
  { initial: 'old', typed: '', mode: 'plain', focused: false },
  { initial: 'old', typed: 'a\\nb', mode: 'escaped', focused: false },
] as const)(
  'retains a $mode textarea edit on hydration and conversion (focused $focused, initial "$initial", draft "$typed")',
  async ({ initial, typed, mode, focused }) => {
    const props = {
      schema: {
        type: 'array',
        minItems: 1,
        maxItems: 2,
        items: { type: 'string', minLength: 1, maxLength: 32 },
      },
      labels: { en: 'Group' },
      formLabels: [{ location: '/0', labels: { en: 'Item' }, choices: null }],
      locale: 'en',
      defaultLocale: 'en',
      copy: enAdmin.custom_fields,
      prefix: '0',
      value: [initial],
    } as const;
    const editor = (
      <StrictMode>
        <SessionControls
          initial={{
            state: 'authenticated',
            displayName: 'School',
            csrfToken: 'A'.repeat(43),
            expiresAt: Date.now() + 300_000,
            limitedByAbsolute: false,
          }}
          initialDeadline="Server deadline"
          locale="en"
          labels={enAuth.session}
          returnTo="/portal/profile"
        >
          <CustomFieldNativeForm
            action="/api/account/custom-fields"
            patch={patch}
            schemata={[envelopeSchema(props.schema)]}
            complex
            copy={props.copy}
            nativeFallback={
              <form action="/api/account/custom-fields" method="post">
                <input type="hidden" name="payload" value={JSON.stringify(patch)} />
                <StaticFieldControls {...props} />
              </form>
            }
          >
            <FieldControls {...props} />
          </CustomFieldNativeForm>
        </SessionControls>
      </StrictMode>
    );
    const host = document.createElement('div');
    let root: Root | undefined;
    document.body.append(host);
    try {
      host.innerHTML = renderToString(editor);
      const answer = host.querySelector('textarea')!;
      const select = host.querySelector<HTMLSelectElement>('[name="textmode_0_0"]')!;
      if (focused) {
        host.querySelector<HTMLSelectElement>('[name="count_0"]')!.value = '2';
        answer.focus();
      }
      select.value = mode;
      answer.value = typed;
      const before = new FormData(answer.form!);
      const recoverable = vi.fn();
      await act(async () => {
        root = hydrateRoot(host, editor, { onRecoverableError: recoverable });
      });
      expect(recoverable).not.toHaveBeenCalled();
      expect(answer).toBeVisible();
      if (focused) expect(answer).toHaveFocus();
      expect([...new FormData(answer.form!)]).toEqual([...before]);
      expect(host.querySelector('.custom-field-editor')).not.toBeVisible();
      expect(host).toHaveTextContent(enAuth.session.unsaved);
      fireEvent.change(select, { target: { value: mode === 'plain' ? 'escaped' : 'plain' } });
      expect(select.value).not.toBe(mode);
      expect(decodeCustomFieldText(answer.value, select.value)).toBe(
        decodeCustomFieldText(typed, mode),
      );
      const form = answer.form!;
      if (focused || !typed) {
        expect(fireEvent.submit(form)).toBe(false);
        expect(host.querySelector('[role="alert"]')).toBeVisible();
        expect(host).toHaveTextContent(enAuth.session.unsaved);
        expect(decodeCustomFieldText(answer.value, select.value)).toBe(
          decodeCustomFieldText(typed, mode),
        );
        if (focused)
          fireEvent.change(form.querySelector('[name="answer_0_1"]')!, {
            target: { value: 'Second' },
          });
        if (!typed) fireEvent.change(answer, { target: { value: 'Filled' } });
      }
      const value = [typed ? decodeCustomFieldText(typed, mode) : 'Filled'];
      if (focused) value.push('Second');
      expect([...submittedFields(form)]).toEqual([
        ['payload', JSON.stringify({ set: [{ ...operation, envelope: { value } }], remove: [] })],
      ]);
      expect(host.querySelector('[role="alert"]')).toBeNull();
      expect(host).toHaveTextContent(enAuth.session.unsaved);
    } finally {
      act(() => root?.unmount());
      host.remove();
    }
  },
);

it('preserves a scalar answer edited in exact mode, including a carriage return', async () => {
  const schema = envelopeSchema({ type: 'string', minLength: 1, maxLength: 32 });
  const editor = (
    <CustomFieldNativeForm
      action="/api/account/custom-fields"
      patch={patch}
      schemata={[schema]}
      complex={false}
      copy={enAdmin.custom_fields}
    >
      <FieldControls
        schema={schema.properties.value}
        labels={{ en: 'Answer' }}
        locale="en"
        defaultLocale="en"
        copy={enAdmin.custom_fields}
        prefix="0"
        value="old"
      />
    </CustomFieldNativeForm>
  );
  const host = document.createElement('div');
  let root: Root | undefined;
  document.body.append(host);
  try {
    host.innerHTML = renderToString(editor);
    const answer = host.querySelector('textarea')!;
    const mode = host.querySelector('select')!;
    mode.value = 'escaped';
    answer.value = 'a\\rb';
    await act(async () => {
      root = hydrateRoot(host, editor);
    });
    expect(decodeCustomFieldText(answer.value, mode.value)).toBe('a\rb');
    expect(mode.options[0]).toBeDisabled();
  } finally {
    act(() => root?.unmount());
    host.remove();
  }
});

const score = { type: 'integer', minimum: 0, maximum: 10 } as const;
it.each([
  {
    kind: 'unused item',
    schema: { type: 'array', minItems: 1, maxItems: 2, items: score },
    initial: [1],
    include: 'count_0',
    active: '2',
    inactive: '1',
  },
  {
    kind: 'optional answer',
    schema: {
      type: 'object',
      properties: { first: score, second: score },
      required: ['first'],
      additionalProperties: false,
    },
    initial: { first: 1 },
    include: 'presence_0_1',
    active: 'on',
    inactive: 'off',
  },
] as const)(
  'ignores a pasted tab in an excluded $kind only after hydration and until included',
  async ({ schema, initial, include, active, inactive }) => {
    const props = {
      schema,
      labels: { en: 'Group' },
      formLabels: [
        { location: '/0', labels: { en: 'Score' } },
        { location: '/1', labels: { en: 'Extra' } },
      ],
      locale: 'en',
      defaultLocale: 'en',
      copy: enAdmin.custom_fields,
      prefix: '0',
      value: initial,
    } as const;
    const editor = (
      <CustomFieldNativeForm
        action="/api/account/custom-fields"
        patch={patch}
        schemata={[envelopeSchema(schema)]}
        complex
        copy={props.copy}
        nativeFallback={
          <form>
            <StaticFieldControls {...props} />
          </form>
        }
      >
        <FieldControls {...props} />
      </CustomFieldNativeForm>
    );
    const host = document.createElement('div');
    let root: Root | undefined;
    document.body.append(host);
    try {
      host.innerHTML = renderToString(editor);
      const form = host.querySelector('form')!;
      const draft = form.querySelector<HTMLInputElement>('[name="answer_0_1"]')!;
      const selector = form.elements.namedItem(include) as HTMLSelectElement;
      draft.value = '\t1';
      expect(draft.validity.patternMismatch).toBe(true);
      expect(requestSubmission(form)).toBeUndefined();
      await act(async () => {
        root = hydrateRoot(host, editor);
      });
      expect(form).toBeVisible();
      expect(form.noValidate).toBe(false);
      expect(selector.value).toBe(inactive);
      expect(
        JSON.parse(String(submittedFields(form).get('payload'))).set[0].envelope.value,
      ).toEqual(initial);
      fireEvent.change(selector, { target: { value: active } });
      expect(requestSubmission(form)).toBe(false);
      expect(host.querySelector('[role="alert"]')).toHaveTextContent(props.copy.answer_padding);
      expect(draft).toHaveAttribute('aria-invalid', 'true');
      expect(draft).toHaveValue('\t1');
      fireEvent.change(selector, { target: { value: inactive } });
      expect(host.querySelector('[role="alert"]')).toBeNull();
      expect(requestSubmission(form)).toBe(true);
      expect(draft).toHaveValue('\t1');
    } finally {
      act(() => root?.unmount());
      host.remove();
    }
  },
);

it.each([false, true])(
  'submits the visible complex editor after hydration (native input edited beforehand: %s)',
  async (edited) => {
    const props = {
      schema: {
        type: 'array',
        minItems: 1,
        maxItems: 1,
        items: { type: 'integer', minimum: 0, maximum: 10 },
      },
      labels: { en: 'Group' },
      formLabels: [{ location: '/0', labels: { en: 'Item' } }],
      locale: 'en',
      defaultLocale: 'en',
      copy: enAdmin.custom_fields,
      prefix: '0',
      value: [1],
    } as const;
    const editor = (
      <CustomFieldNativeForm
        action="/api/account/custom-fields"
        patch={patch}
        schemata={[envelopeSchema(props.schema)]}
        complex
        copy={props.copy}
        nativeFallback={
          <form>
            <StaticFieldControls {...props} />
          </form>
        }
      >
        <FieldControls {...props} />
      </CustomFieldNativeForm>
    );
    const host = document.createElement('div');
    let root: Root | undefined;
    document.body.append(host);
    try {
      host.innerHTML = renderToString(editor);
      const native = host.querySelector<HTMLInputElement>('[name="answer_0_0"]')!;
      if (edited) native.value = '2.00';
      await act(async () => {
        root = hydrateRoot(host, editor);
      });
      const answer = host.querySelector<HTMLInputElement>('[name="answer_0_0"]')!;
      expect(answer === native).toBe(edited);
      expect(answer).toBeVisible();
      expect(answer).toHaveValue(edited ? '2.00' : '1');
      const value = [edited ? 2 : 1];
      expect([...submittedFields(answer.form!)]).toEqual([
        ['payload', JSON.stringify({ set: [{ ...operation, envelope: { value } }], remove: [] })],
      ]);
    } finally {
      act(() => root?.unmount());
      host.remove();
    }
  },
);

it('validates and compacts a large native editor retained by focus alone before hydration', async () => {
  const choices = [...'abcdefghijz'];
  const schema = envelopeSchema({
    type: 'array',
    minItems: 10,
    maxItems: 10,
    items: {
      type: 'array',
      minItems: 10,
      maxItems: 10,
      items: { type: 'string', minLength: 1, maxLength: 1, enum: choices },
    },
  });
  const value = Array.from({ length: 10 }, () => Array.from({ length: 10 }, () => 'z'));
  const set = Array.from({ length: 5 }, (_, index) => ({
    ...operation,
    conceptKey: 'f'.repeat(71) + index,
    definitionId: '019a154b-0000-7000-8000-00000000001' + index,
  }));
  const largePatch = { set, remove: [] };
  const encodedLength = (data: FormData) =>
    new URLSearchParams([...data].map(([key, entry]) => [key, String(entry)])).toString().length;
  const editor = (
    <CustomFieldNativeForm
      action="/api/account/custom-fields"
      patch={largePatch}
      schemata={set.map(() => schema)}
      complex
      copy={enAdmin.custom_fields}
      nativeFallback={
        <form action="/api/account/custom-fields" method="post">
          {Object.entries(proof).map(([name, entry]) => (
            <input key={name} type="hidden" name={name} value={entry} />
          ))}
          <input type="hidden" name="payload" value={JSON.stringify(largePatch)} />
          {set.map((field, index) => (
            <StaticFieldControls
              key={field.definitionId}
              schema={schema.properties.value}
              labels={{ en: 'Answer ' + index }}
              formLabels={[
                { location: '/0', labels: { en: 'Row' } },
                {
                  location: '/0/0',
                  labels: { en: 'Choice' },
                  choices: choices.map((en) => ({ en })),
                },
              ]}
              locale="en"
              defaultLocale="en"
              copy={enAdmin.custom_fields}
              prefix={String(index)}
              value={value}
            />
          ))}
          <button type="submit">Save</button>
        </form>
      }
    >
      <button type="submit">Enhanced</button>
    </CustomFieldNativeForm>
  );
  const host = document.createElement('div');
  let root: Root | undefined;
  document.body.append(host);
  try {
    host.innerHTML = renderToString(editor);
    const form = host.querySelector('form')!;
    const answer = form.querySelector<HTMLSelectElement>('[name="answer_0_2_6"]')!;
    answer.focus();
    await act(async () => {
      root = hydrateRoot(host, editor);
    });
    expect(answer).toHaveFocus();
    expect(host.querySelector('.custom-field-editor')).not.toBeVisible();
    expect(encodedLength(new FormData(form))).toBeLessThanOrEqual(16384);
    const selected = answer.value;
    fireEvent.change(answer, { target: { value: '' } });
    expect(fireEvent.submit(form)).toBe(false);
    const alert = host.querySelector('[role="alert"]');
    expect(alert).toBeVisible();
    expect(alert!.querySelector('p')).toHaveFocus();
    expect(alert!.querySelector('p')).toHaveAttribute('tabindex', '-1');
    expect(alert).toHaveTextContent(enAdmin.custom_fields.answer_missing);
    expect(alert).not.toHaveTextContent(enAdmin.custom_fields.value_budget);
    expect(alert).not.toHaveTextContent(enAdmin.custom_fields.errors);
    expect(alert).toHaveTextContent('Answer 0');
    expect(alert).toHaveTextContent('Row · Item 3');
    expect(alert).toHaveTextContent('Choice · Item 7');
    expect(answer).toHaveAttribute('aria-invalid', 'true');
    expect(answer).toHaveAccessibleDescription(
      expect.stringContaining(enAdmin.custom_fields.answer_missing),
    );
    const details = answer.closest('details')!;
    details.open = false;
    const jump = alert!.querySelector('button')!;
    const revealAnswer = vi.fn(() => {
      expect(details.open).toBe(true);
      expect(answer).toHaveFocus();
    });
    answer.scrollIntoView = revealAnswer;
    jump.focus();
    fireEvent.click(jump);
    expect(revealAnswer).toHaveBeenCalledExactlyOnceWith({ block: 'center' });
    expect(details.open).toBe(true);
    expect(answer).toHaveFocus();
    fireEvent.change(answer, { target: { value: selected } });
    expect(answer).not.toHaveAttribute('aria-invalid');
    const data = submittedFields(form);
    expect(host.querySelector('[role="alert"]')).toBeNull();
    const payload = JSON.stringify({
      set: set.map((field) => ({ ...field, envelope: { value } })),
      remove: [],
    });
    expect(Object.fromEntries(data)).toEqual({ ...proof, payload });
    expect(new TextEncoder().encode(payload).length).toBeLessThanOrEqual(4096);
    expect(encodedLength(data)).toBeLessThanOrEqual(16384);
    expect(new FormData(form).get(answer.name)).toBe(selected);
  } finally {
    act(() => root?.unmount());
    host.remove();
  }
}, 15_000);
