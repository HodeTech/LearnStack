import 'server-only';

import { parseCustomFieldJson } from '@learnstack/sdk';

import { getAdministrationCatalogue } from '@/i18n/administration-catalogues';
import { createAuthTranslator } from '@/i18n/auth-catalogues';
import type { NativeActionPage, PageSite } from '@/server/auth/page-contract';
import { isNativeReturnPath } from '@/server/auth/session-path';

import { AnswerError, readAnswer } from './custom-field-answer';
import type { FieldCopy } from './custom-field-controls';
import {
  customFieldHidden,
  invalidAnswerId,
  customFieldTextareaContent,
  customFieldOptions,
  escapeCustomFieldHtml,
  renderStaticCustomFieldControls,
  renderCustomFieldAuthorText,
} from './custom-field-native-html';
import { authoredText, fieldControlLabelsSupported, readFieldSchema } from './custom-field-schema';

function isLifecycleAction(path: string): boolean {
  return (
    path === '/api/studio/custom-field-publish' ||
    path === '/api/studio/custom-field-retire' ||
    path === '/api/studio/custom-field-discard' ||
    path === '/api/account/consent-grant' ||
    path === '/api/account/consent-withdraw'
  );
}

type RecoveryPage = Extract<NativeActionPage, { kind: 'mutation_error' }>;
const isControl = (name: string) => /^(?:answer|presence|count|textmode)_/.test(name);
const escape = escapeCustomFieldHtml;

function preparedPatch(payload: string, count: number) {
  const patch = parseCustomFieldJson(payload) as {
    set: readonly { envelope: { value: unknown } }[];
    remove: readonly unknown[];
  };
  if (!Array.isArray(patch.set) || patch.set.length !== count || !Array.isArray(patch.remove))
    throw new Error('Prepared form unavailable');
  return patch;
}

function postedAnswers(page: RecoveryPage) {
  const controls = page.fields.filter(([name]) => isControl(name));
  if (controls.length === 0) return null;
  const fields = new URLSearchParams();
  const legacy = controls[0]![0].includes('_root');
  for (const [name, value] of controls) {
    if (name.includes('_root') !== legacy) throw new Error('Inconsistent form');
    const key = name.replace('_root', '');
    if (fields.has(key)) throw new Error('Duplicate control');
    fields.set(key, value);
  }
  if (legacy) {
    // A free-text answer has a text-mode control. Never interpret its contents as an option.
    for (const [key, value] of fields) {
      if (
        key.startsWith('answer_') &&
        !fields.has(key.replace('answer_', 'textmode_')) &&
        /^choice-(?:\d|1\d)$/.test(value)
      )
        fields.set(key, value.replace('choice-', 'c'));
    }
  }
  return fields;
}

function memberRecovery(
  page: RecoveryPage,
  locale: string,
  site: PageSite,
  text: FieldCopy,
  payload: string,
) {
  const descriptors = page.customFieldControls;
  if (!descriptors?.length || descriptors.length > 20) return null;
  try {
    const fields = postedAnswers(page);
    const submitted = fields ? Object.fromEntries(fields) : undefined;
    const patch = fields ? null : preparedPatch(payload, descriptors.length);
    const preparedPayload = patch
      ? JSON.stringify({
          ...patch,
          set: patch.set.map((operation) => ({ ...operation, envelope: { value: null } })),
        })
      : payload;
    let summary = '';
    const controls = descriptors
      .map((entry, index) => {
        const schema = readFieldSchema(entry.schema)?.properties.value;
        if (
          entry.index !== index ||
          !schema ||
          !fieldControlLabelsSupported(schema, entry.formLabels)
        )
          throw new Error('Prepared form unavailable');
        let issue;
        if (fields && !summary) {
          try {
            readAnswer(schema, fields, String(index), true);
          } catch (error) {
            if (!(error instanceof AnswerError)) throw error;
            issue = error;
            const label = authoredText(entry.labels, locale, site.defaultLocale);
            summary = `${escape(text[error.code])} <a href="#${invalidAnswerId}">${escape(text.go_to_answer)} <bdi lang="${escape(label.lang)}">${escape(label.text)}</bdi></a>`;
          }
        }
        return renderStaticCustomFieldControls(
          {
            schema,
            labels: entry.labels,
            formLabels: entry.formLabels,
            locale,
            defaultLocale: site.defaultLocale,
            copy: text,
            prefix: String(index),
            submitted,
            value: patch?.set[index]?.envelope.value,
          },
          issue,
        );
      })
      .join('');
    return { controls, preparedPayload, summary };
  } catch {
    return null;
  }
}

function authorInputs(fields: ReadonlyMap<string, string>, site: PageSite, text: FieldCopy) {
  const labels: Readonly<Record<string, string>> = {
    schemaVersion: text.revision,
    authorKey: text.key,
    authorMinLength: text.string + ' · ' + text.min,
    authorMaxLength: text.string + ' · ' + text.max,
    authorMinimum: text.number + ' · ' + text.min,
    authorMaximum: text.number + ' · ' + text.max,
    authorSort: text.order,
    authorPurpose: text.purpose,
  };
  return (
    Object.entries(labels)
      .map(
        ([name, label]) =>
          `<div><label for="${escape('recover-' + name)}">${escape(label)}</label><input id="${escape('recover-' + name)}" name="${escape(name)}" maxlength="128" value="${escape(fields.get(name) ?? '')}"></div>`,
      )
      .join('') +
    `<label for="recover-authorType">${escape(text.type)}</label><select id="recover-authorType" name="authorType">${customFieldOptions(
      [
        { value: 'string', label: text.string },
        { value: 'integer', label: text.integer },
        { value: 'number', label: text.number },
        { value: 'boolean', label: text.boolean },
      ],
      fields.get('authorType') ?? '',
    )}</select>` +
    `<label for="recover-authorCategory">${escape(text.category)}</label><select id="recover-authorCategory" name="authorCategory">${customFieldOptions(
      [
        { value: '', label: text.choose },
        { value: 'None', label: text.none },
        { value: 'Identity', label: text.identity },
        { value: 'Behaviour', label: text.behaviour },
        { value: 'Sensitive', label: text.sensitive },
      ],
      fields.get('authorCategory') ?? '',
    )}</select>` +
    `<label><input type="checkbox" name="authorRequired"${fields.get('authorRequired') === 'on' ? ' checked' : ''}> ${escape(text.required)}</label>` +
    site.enabledLocales
      .map(
        (tag) =>
          `<fieldset><legend>${escape(tag)}</legend><label for="${escape('recover-label-' + tag)}">${escape(text.label)}</label>${renderCustomFieldAuthorText({ id: 'recover-label-' + tag, name: 'authorLabel_' + tag, modeName: 'authorTextMode_Label_' + tag, source: fields.get('authorLabel_' + tag) ?? '', mode: fields.get('authorTextMode_Label_' + tag) ?? '', maxBytes: 128, copy: text })}<label for="${escape('recover-notice-' + tag)}">${escape(text.notice)}</label>${renderCustomFieldAuthorText({ id: 'recover-notice-' + tag, name: 'authorNotice_' + tag, modeName: 'authorTextMode_Notice_' + tag, source: fields.get('authorNotice_' + tag) ?? '', mode: fields.get('authorTextMode_Notice_' + tag) ?? '', maxBytes: 512, copy: text })}</fieldset>`,
      )
      .join('')
  );
}

function retainedInputs(page: RecoveryPage, payload: string, text: FieldCopy) {
  const submittedInputs: string[] = [];
  if (page.fields.some(([name]) => isControl(name))) {
    for (const [name, value] of page.fields)
      if (name.startsWith('answer_') && value !== '') submittedInputs.push(value);
  } else {
    try {
      const original = parseCustomFieldJson(payload) as {
        set?: readonly { envelope?: { value?: unknown } }[];
      };
      const visit = (value: unknown): void => {
        if (typeof value === 'string' && value !== '') submittedInputs.push(value);
        else if (typeof value === 'number') submittedInputs.push(String(value));
        else if (typeof value === 'boolean') submittedInputs.push(value ? text.yes : text.no);
        else if (Array.isArray(value)) value.forEach(visit);
        else if (value !== null && typeof value === 'object') Object.values(value).forEach(visit);
      };
      if (Array.isArray(original.set))
        original.set.forEach((operation) => visit(operation?.envelope?.value));
    } catch {
      /* Unreadable input grants no inferred answer or field metadata. */
    }
  }

  const list =
    submittedInputs.length > 0
      ? '<ol>' + submittedInputs.map((value) => '<li>' + escape(value) + '</li>').join('') + '</ol>'
      : '';
  return `<section aria-labelledby="custom-field-submitted-inputs"><h2 id="custom-field-submitted-inputs">${escape(text.submitted_inputs)}</h2><p>${escape(text.recovery_unavailable)}</p>${list}</section>`;
}

/** Transient submitted edits remain in this private response only, never in a receipt or cache. */
export function customFieldMutationContent(
  page: RecoveryPage,
  locale: string,
  site: PageSite,
): string | null {
  const member =
    page.action === '/api/account/custom-fields' ||
    page.action === '/api/studio/membership-custom-fields';
  const author =
    page.action === '/api/studio/custom-field-create' ||
    page.action === '/api/studio/custom-field-revise';
  if (page.reason !== 'validation' || !(member || author || isLifecycleAction(page.action)))
    return null;
  const { copy } = createAuthTranslator(locale);
  const text = getAdministrationCatalogue(locale).messages.admin.custom_fields;
  const fields = new Map(page.fields);
  const hiddenFields = page.fields.filter(([name]) => !isControl(name));
  const payload = fields.get('payload') ?? '';
  const recovery = member ? memberRecovery(page, locale, site, text, payload) : null;
  let controls: string | null = recovery?.controls ?? null;
  const preparedPayload = recovery?.preparedPayload ?? payload;

  const scalarAuthor = author && fields.has('authorType');
  if (scalarAuthor) controls = authorInputs(fields, site, text);

  const editable = controls !== null || author;
  const proof = hiddenFields
    .filter(
      ([name]) =>
        (controls !== null || name !== 'payload') &&
        (!scalarAuthor ||
          name === 'authorFormLabels' ||
          (!name.startsWith('author') && name !== 'schemaVersion')),
    )
    .map(([name, value]) => customFieldHidden(name, name === 'payload' ? preparedPayload : value))
    .join('');
  const advanced = `<label for="recover-custom-field-payload">${escape(text.advanced)}</label><p>${escape(text.advanced_hint)}</p><textarea id="recover-custom-field-payload" name="payload" rows="20" maxlength="4096">${customFieldTextareaContent(fields.get('payload') ?? '')}</textarea>`;
  const submitLabel = member ? text.save : text.save_draft;
  const form = editable
    ? `<form action="${escape(page.action)}" method="post">${proof}${controls ?? advanced}<button type="submit">${escape(submitLabel)}</button></form>`
    : '';
  const retained = member && controls === null ? retainedInputs(page, payload, text) : '';
  const destination = isNativeReturnPath(page.destination) ? page.destination : '/portal/profile';
  const summary = recovery?.summary || escape(copy('mutation.custom_field_refused'));
  const hint = recovery ? `<p>${escape(text.no_js_answers_hint)}</p>` : '';
  const budget = author
    ? `<p>${escape(text.input_budget)}</p><p>${escape(text.value_budget)}</p>`
    : '';
  return `<p role="alert">${summary}</p>${form}${retained}<p><a href="${escape(destination)}">${escape(copy('mutation.lookup'))}</a></p>${hint}${budget}<p>${escape(site.displayName)}</p>`;
}
