import {
  parseCustomFieldNumber,
  decodeCustomFieldChoice,
  decodeCustomFieldText,
} from '@learnstack/sdk';
import type { JsonValue } from '@learnstack/sdk/administration-server';

import { fieldPropertyKeys } from './custom-field-schema';
import type { FieldSchema } from './custom-field-schema';

// A tab is three bytes (%09) when posted natively. With 100 numeric
// controls even a valid, heavily padded number could exceed the body cap.
// Spaces stay one byte. Preserve the complete signed/exponent lexeme.
export const numericAnswerPattern = String.raw`[^\t]*`;

export type AnswerMessage =
  | 'answer_missing'
  | 'answer_choice'
  | 'answer_text'
  | 'answer_count'
  | 'answer_integer'
  | 'answer_number'
  | 'answer_padding'
  | 'answer_size'
  | 'answer_invalid';

export type AnswerIssue = Readonly<{ control: string; code: AnswerMessage }>;

/** Only a control identifier and a closed message code survive a failed attempt. */
export class AnswerError extends Error {
  constructor(
    readonly control: string,
    readonly code: AnswerMessage,
  ) {
    super('Invalid answer');
  }
}

function checkedNumber(
  raw: string,
  integer: boolean,
  min: number,
  max: number,
  name: string,
  code: AnswerMessage,
) {
  try {
    const value = parseCustomFieldNumber(raw, integer);
    if (value >= min && value <= max) return value;
  } catch {
    // Use the same field-specific feedback for malformed and out-of-range numbers.
  }
  throw new AnswerError(name, code);
}

function readString(
  schema: Extract<FieldSchema, { type: 'string' }>,
  raw: string,
  mode: FormDataEntryValue | null,
  name: string,
) {
  try {
    const textMode = typeof mode === 'string' ? mode : '';
    const value = schema.enum
      ? decodeCustomFieldChoice(raw, schema.enum)
      : decodeCustomFieldText(raw, textMode);
    const length = [...value].length;
    if (length >= schema.minLength && length <= schema.maxLength) return value;
  } catch {
    // No parser details or draft values cross the error boundary.
  }
  throw new AnswerError(name, schema.enum ? 'answer_choice' : 'answer_text');
}

/** Follow only active answers both on enhanced submit and in native recovery. */
export function readAnswer(
  schema: FieldSchema,
  fields: Pick<FormData, 'get'>,
  path: string,
  required: boolean,
): JsonValue | undefined {
  const text = (name: string) => {
    const value = fields.get(name);
    if (typeof value !== 'string') throw new AnswerError(name, 'answer_missing');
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
    const count = checkedNumber(
      text('count_' + path),
      true,
      schema.minItems,
      schema.maxItems,
      'count_' + path,
      'answer_count',
    );
    return Array.from(
      { length: count },
      (_, index) => readAnswer(schema.items, fields, path + '_' + index, true) as JsonValue,
    );
  }
  const name = 'answer_' + path;
  const raw = text(name);
  if (!raw) throw new AnswerError(name, 'answer_missing');
  if (schema.type === 'string')
    return readString(schema, raw, fields.get('textmode_' + path), name);
  if (schema.type === 'boolean') {
    if (raw !== 'true' && raw !== 'false') throw new AnswerError(name, 'answer_choice');
    return raw === 'true';
  }
  if (raw.includes('\t')) throw new AnswerError(name, 'answer_padding');
  return checkedNumber(
    raw,
    schema.type === 'integer',
    schema.minimum,
    schema.maximum,
    name,
    schema.type === 'integer' ? 'answer_integer' : 'answer_number',
  );
}
