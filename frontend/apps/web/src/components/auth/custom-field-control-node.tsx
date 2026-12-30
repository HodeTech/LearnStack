'use client';

import {
  customFieldChoiceToken,
  customFieldTextMode,
  decodeCustomFieldText,
  encodeCustomFieldText,
  normalizeCustomFieldEditorLines,
} from '@learnstack/sdk';
import type { CustomFieldTextMode } from '@learnstack/sdk';
import { createContext, use, useContext, useLayoutEffect, useState } from 'react';
import type { ReactNode } from 'react';

import { numericAnswerPattern } from './custom-field-answer';
import type { AnswerIssue } from './custom-field-answer';
import type { FieldControlsProps, FieldCopy } from './custom-field-controls';
import { authoredText, fieldPropertyKeys } from './custom-field-schema';
import type { FieldSchema } from './custom-field-schema';

/** Edited controls of this one form, only during the first hydration commit. */
export const HydratingAnswers = createContext<ReadonlyMap<string, string> | null>(null);

export const AnswerFeedback = createContext<AnswerIssue | null>(null);

/** Only the hydrated member editor validates and serializes active answers on submit. */
export const ActiveAnswerValidation = createContext(false);

type ControlNodeProps = Omit<FieldControlsProps, 'schema' | 'value' | 'required'> &
  Readonly<{
    node: FieldSchema;
    location: string;
    path: string;
    current: unknown;
    mandatory: boolean;
    itemLabel?: string;
  }>;

export function InteractiveFieldControls({
  schema,
  value,
  required = true,
  ...props
}: FieldControlsProps) {
  return (
    <ControlNode
      key={JSON.stringify(schema)}
      {...props}
      node={schema}
      location="/"
      path=""
      current={value}
      mandatory={required}
    />
  );
}

/** Keep drafts mounted while inactive controls are hidden and excluded from native submission. */
function RetainedControls({
  active,
  children,
}: Readonly<{ active: boolean; children: ReactNode }>) {
  return (
    <fieldset className="custom-field-control-body" hidden={!active} disabled={!active}>
      {children}
    </fieldset>
  );
}

/** Native controls preserve numeric lexemes. Requiredness is validated on the explicit save only. */
function ControlNode({
  node,
  location,
  path,
  current,
  mandatory,
  itemLabel,
  labels,
  formLabels,
  locale,
  defaultLocale,
  copy,
  prefix,
  submitted,
  staticControls,
  idPrefix,
}: ControlNodeProps) {
  const metadata = formLabels?.find((entry) => entry.location === location);
  const label = authoredText(
    location === '/' ? labels : (metadata?.labels ?? {}),
    locale,
    defaultLocale,
  );
  const id = (idPrefix ?? prefix) + '-root' + path;
  const name = prefix + path;
  const hint = id + '-hint';
  const issue = useContext(AnswerFeedback);
  const controlName = (node.type === 'array' ? 'count_' : 'answer_') + name;
  const error = issue?.control === controlName ? copy[issue.code] : null;
  const feedback = {
    'aria-invalid': error ? true : undefined,
    'aria-describedby': error ? id + '-error ' + hint : hint,
  };
  const title = (
    <>
      <span lang={label.lang}>{label.text}</span>
      {itemLabel && <> · {itemLabel}</>}
      {mandatory && <> · {copy.required}</>}
    </>
  );
  const [present, setPresent] = useState(
    mandatory ||
      (submitted?.['presence_' + name] ?? (current === undefined ? 'off' : 'on')) === 'on',
  );
  const { items, count, setCount, retainedCount } = useListCount(node, current, submitted, name);
  const active = present || staticControls === true;
  const edits = useContext(HydratingAnswers);
  useLayoutEffect(() => {
    const presence = edits?.get('presence_' + name);
    if (presence !== undefined && !mandatory) setPresent(presence === 'on');
  }, [edits, name, mandatory]);
  const optional = !mandatory && (
    <div className="auth-field">
      <label id={id + '-present-label'} htmlFor={id + '-present'}>
        {copy.include}
      </label>
      <select
        id={id + '-present'}
        aria-labelledby={id + '-title ' + id + '-present-label'}
        name={'presence_' + name}
        value={present ? 'on' : 'off'}
        onChange={(event) => setPresent(event.target.value === 'on')}
      >
        <option value="off">{copy.no}</option>
        <option value="on">{copy.yes}</option>
      </select>
    </div>
  );
  const childLocation = (index: number) => location + (location === '/' ? '' : '/') + index;
  if (node.type === 'object') {
    const object =
      typeof current === 'object' && current !== null && !Array.isArray(current)
        ? (current as Readonly<Record<string, unknown>>)
        : {};
    return (
      <fieldset key={id} className="custom-field-group">
        <legend id={id + '-title'}>{title}</legend>
        {optional}
        <RetainedControls active={active}>
          {fieldPropertyKeys(node).map((key, index) => (
            <ControlNode
              key={key}
              node={node.properties[key]!}
              location={childLocation(index)}
              path={path + '_' + index}
              current={object[key]}
              mandatory={node.required.includes(key)}
              labels={labels}
              formLabels={formLabels}
              locale={locale}
              defaultLocale={defaultLocale}
              copy={copy}
              prefix={prefix}
              submitted={submitted}
              staticControls={staticControls}
              idPrefix={idPrefix}
            />
          ))}
        </RetainedControls>
      </fieldset>
    );
  }
  if (node.type === 'array') {
    return (
      <fieldset key={id} className="custom-field-group">
        <legend id={id + '-title'}>{title}</legend>
        {optional}
        <RetainedControls active={active}>
          <label htmlFor={id + '-count'}>{copy.count}</label>
          <select
            id={id + '-count'}
            name={'count_' + name}
            value={String(count)}
            onChange={(event) => setCount(Number(event.target.value))}
            {...feedback}
          >
            {Array.from(
              { length: node.maxItems - node.minItems + 1 },
              (_, index) => node.minItems + index,
            ).map((length) => (
              <option key={length} value={length}>
                {length}
              </option>
            ))}
          </select>
          {error && <p id={id + '-error'}>{error}</p>}
          <p id={hint} aria-live="polite">
            {copy.count}: {count} · {copy.min}: {node.minItems} · {copy.max}: {node.maxItems}
          </p>
          {Array.from({ length: staticControls ? node.maxItems : retainedCount }, (_, index) => (
            <details key={index} open={index < count} hidden={!staticControls && index >= count}>
              <summary>
                {copy.item} {index + 1}
              </summary>
              <RetainedControls active={staticControls === true || index < count}>
                <ControlNode
                  node={node.items}
                  location={childLocation(0)}
                  path={path + '_' + index}
                  current={items[index]}
                  mandatory
                  labels={labels}
                  formLabels={formLabels}
                  locale={locale}
                  defaultLocale={defaultLocale}
                  copy={copy}
                  prefix={prefix}
                  submitted={submitted}
                  staticControls={staticControls}
                  idPrefix={idPrefix}
                  itemLabel={copy.item + ' ' + (index + 1)}
                />
              </RetainedControls>
            </details>
          ))}
        </RetainedControls>
      </fieldset>
    );
  }
  return (
    <div className="auth-field" key={id}>
      <label id={id + '-title'} htmlFor={id}>
        {title}
      </label>
      {optional}
      <RetainedControls active={active}>
        <ScalarInput
          id={id}
          node={node}
          name={name}
          current={current}
          mandatory={mandatory}
          copy={copy}
          feedback={feedback}
          submitted={submitted}
          choices={metadata?.choices}
          locale={locale}
          defaultLocale={defaultLocale}
        />
        {error && <p id={id + '-error'}>{error}</p>}
        <p id={hint}>
          <ScalarHint node={node} copy={copy} />
        </p>
      </RetainedControls>
    </div>
  );
}

function useListCount(
  node: FieldSchema,
  current: unknown,
  submitted: ControlNodeProps['submitted'],
  name: string,
) {
  const items = Array.isArray(current) ? current : [];
  const minimumCount = node.type === 'array' ? node.minItems : 0;
  const maximumCount = node.type === 'array' ? node.maxItems : 0;
  const postedCount = submitted?.['count_' + name];
  const initialCount =
    postedCount && /^\d+$/.test(postedCount)
      ? Number(postedCount)
      : Math.max(minimumCount, items.length);
  const [count, setCount] = useState(Math.min(maximumCount, Math.max(minimumCount, initialCount)));
  const [retainedCount, setRetainedCount] = useState(count);
  const edits = useContext(HydratingAnswers);
  function update(next: number) {
    setCount(next);
    setRetainedCount((previous) => Math.max(previous, next));
  }
  useLayoutEffect(() => {
    const length = edits?.get('count_' + name);
    if (length === undefined || node.type !== 'array') return;
    const next = Number(length);
    if (Number.isInteger(next) && next >= minimumCount && next <= maximumCount) update(next);
  }, [edits, name, node.type, minimumCount, maximumCount]);
  return { items, count, setCount: update, retainedCount };
}

type ScalarNode = Exclude<FieldSchema, { type: 'array' | 'object' }>;
type ScalarProps = Pick<ControlNodeProps, 'current' | 'mandatory' | 'copy' | 'submitted'> &
  Readonly<{
    id: string;
    name: string;
    feedback: Readonly<{ 'aria-invalid': boolean | undefined; 'aria-describedby': string }>;
  }>;

function ScalarHint({ node, copy }: Readonly<{ node: ScalarNode; copy: FieldCopy }>) {
  if (node.type === 'boolean') return copy.choose;
  if (node.type === 'string')
    return (
      <>
        {copy.min}: {node.minLength} · {copy.max}: {node.maxLength}.{' '}
        {!node.enum && copy.text_entry_hint}
      </>
    );
  return (
    <>
      {copy.min}: {node.minimum} · {copy.max}: {node.maximum}. {copy.numeric_hint}{' '}
      {copy.answer_padding}
    </>
  );
}

function ScalarInput({
  node,
  choices,
  locale,
  defaultLocale,
  ...props
}: ScalarProps &
  Pick<ControlNodeProps, 'locale' | 'defaultLocale'> &
  Readonly<{
    node: ScalarNode;
    choices?: readonly Readonly<Record<string, string>>[] | null;
  }>) {
  const { id, name, copy, mandatory, submitted, current, feedback } = props;
  const common = { id, name: 'answer_' + name, 'aria-required': mandatory, ...feedback };
  const posted = submitted?.[common.name];
  if (node.type === 'boolean') {
    const stored = typeof current === 'boolean' ? String(current) : '';
    return (
      <select {...common} defaultValue={posted ?? stored}>
        <option value="">{copy.choose}</option>
        <option value="true">{copy.yes}</option>
        <option value="false">{copy.no}</option>
      </select>
    );
  }
  if (node.type === 'string') {
    if (!node.enum) return <TextInput {...props} node={node} />;
    const index = typeof current === 'string' ? node.enum.indexOf(current) : -1;
    const stored = index < 0 ? '' : customFieldChoiceToken(index);
    return (
      <select {...common} defaultValue={posted ?? stored}>
        <option value="">{copy.choose}</option>
        {node.enum.map((choice, position) => {
          const text = authoredText(choices?.[position] ?? {}, locale, defaultLocale);
          return (
            <option key={choice} value={customFieldChoiceToken(position)} lang={text.lang}>
              {text.text}
            </option>
          );
        })}
      </select>
    );
  }
  // Subscribe only numeric controls to the post-hydration handoff.
  const validateOnSubmit = use(ActiveAnswerValidation);
  const stored = typeof current === 'number' ? String(current) : '';
  return (
    <input
      {...common}
      type="text"
      inputMode="decimal"
      pattern={validateOnSubmit ? undefined : numericAnswerPattern}
      title={copy.answer_padding}
      defaultValue={posted ?? stored}
      maxLength={128}
    />
  );
}

function TextInput({
  node,
  id,
  name,
  current,
  copy,
  mandatory,
  submitted,
  feedback,
}: ScalarProps & Readonly<{ node: Extract<FieldSchema, { type: 'string' }> }>) {
  const hint = id + '-hint';
  const storedText = typeof current === 'string' ? current : '';
  const requestedTextMode = submitted?.['textmode_' + name];
  const [textMode, setTextMode] = useState<CustomFieldTextMode>(
    requestedTextMode === 'plain' || requestedTextMode === 'escaped'
      ? requestedTextMode
      : customFieldTextMode(storedText),
  );
  const [textSource, setTextSource] = useState(() =>
    submitted?.['answer_' + name] === undefined
      ? encodeCustomFieldText(storedText, textMode)
      : normalizeCustomFieldEditorLines(submitted['answer_' + name]!),
  );
  const edits = useContext(HydratingAnswers);
  useLayoutEffect(() => {
    if (!edits) return;
    const source = edits.get('answer_' + name);
    const mode = edits.get('textmode_' + name);
    if (source !== undefined) setTextSource(source);
    if (mode === 'plain' || mode === 'escaped') setTextMode(mode);
  }, [edits, name]);
  let allowsPlainText = false;
  try {
    allowsPlainText = !decodeCustomFieldText(textSource, textMode).includes('\r');
  } catch {
    /* Keep malformed exact text editable without conversion. */
  }
  function changeTextMode(mode: string) {
    if (mode !== 'plain' && mode !== 'escaped') return;
    try {
      const value = decodeCustomFieldText(textSource, textMode);
      if (mode === 'plain' && value.includes('\r')) return;
      setTextSource(encodeCustomFieldText(value, mode));
      setTextMode(mode);
    } catch {
      /* Correct the text before changing its representation. */
    }
  }
  return (
    <>
      <label htmlFor={id + '-textmode'}>{copy.text_entry_mode}</label>
      <select
        id={id + '-textmode'}
        name={'textmode_' + name}
        value={textMode}
        onChange={(event) => changeTextMode(event.target.value)}
        aria-describedby={hint}
      >
        <option value="plain" disabled={!allowsPlainText}>
          {copy.text_plain}
        </option>
        <option value="escaped">{copy.text_exact}</option>
      </select>
      <textarea
        id={id}
        name={'answer_' + name}
        value={edits?.get('answer_' + name) ?? textSource}
        onChange={(event) => setTextSource(event.target.value)}
        maxLength={node.maxLength * 2}
        rows={3}
        aria-required={mandatory}
        {...feedback}
      />
    </>
  );
}
