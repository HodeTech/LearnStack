import { act } from '@testing-library/react';
import { hydrateRoot } from 'react-dom/client';
import type { Root } from 'react-dom/client';
import { renderToString } from 'react-dom/server';
import { expect, it } from 'vitest';

import enAdmin from '@/i18n/messages/en/admin.json';

import { CustomFieldNativeForm } from './custom-field-native-form';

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
