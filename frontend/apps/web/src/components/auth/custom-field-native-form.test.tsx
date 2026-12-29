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
import { SessionControls } from './session';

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
            patch={{ set: [], remove: [] }}
            schemata={[]}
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
        </SessionControls>
      </StrictMode>
    );
    const host = document.createElement('div');
    let root: Root | undefined;
    document.body.append(host);
    try {
      host.innerHTML = renderToString(editor);
      const answer = host.querySelector('textarea')!;
      const select = host.querySelector<HTMLSelectElement>('[name="textmode_0_root_0"]')!;
      if (focused) {
        host.querySelector<HTMLSelectElement>('[name="count_0_root"]')!.value = '2';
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
      expect(fireEvent.submit(answer.form!)).toBe(true);
      expect(host).not.toHaveTextContent(enAuth.session.unsaved);
    } finally {
      act(() => root?.unmount());
      host.remove();
    }
  },
);

it('preserves a scalar answer edited in exact mode, including a carriage return', async () => {
  const editor = (
    <CustomFieldNativeForm
      action="/api/account/custom-fields"
      patch={{ set: [], remove: [] }}
      schemata={[]}
      complex={false}
      copy={enAdmin.custom_fields}
    >
      <FieldControls
        schema={{ type: 'string', minLength: 1, maxLength: 32 }}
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

it('keeps a complex answer entered before the enhancement bundle arrives', async () => {
  const editor = (
    <CustomFieldNativeForm
      action="/api/account/custom-fields"
      patch={{ set: [], remove: [] }}
      schemata={[]}
      complex
      copy={enAdmin.custom_fields}
      nativeFallback={
        <form>
          <label>
            Answer
            <input name="answer_0_root" defaultValue="original" />
          </label>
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
    const answer = host.querySelector('input')!;
    answer.value = 'in progress';
    await act(async () => {
      root = hydrateRoot(host, editor);
    });
    expect(answer).toBeVisible();
    expect(answer).toHaveValue('in progress');
    expect(host.querySelector('.custom-field-editor')).not.toBeVisible();
  } finally {
    act(() => root?.unmount());
    host.remove();
  }
});
