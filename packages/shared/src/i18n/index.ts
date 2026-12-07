import en from './en.json';
import mk from './mk.json';

/**
 * Translations for react-i18next in both apps. Macedonian is the default; English is complete too (a test keeps the
 * two files in step). API error codes map to keys: "tenancy.gym_not_found" → "errors.tenancy.gym_not_found".
 */
export const languages = ['mk', 'en'] as const;
export type Language = (typeof languages)[number];
export const defaultLanguage: Language = 'mk';

export const resources = {
  mk: { translation: mk },
  en: { translation: en },
} as const;

export type Translation = typeof en;

const fallbackErrorKey = 'errors.common.unexpected_error';

/** Translation key for an API or validation error code; unknown codes fall back to a generic message. */
export function errorKey(code: string | undefined): string {
  if (!code) {
    return fallbackErrorKey;
  }

  const key = `errors.${code}`;
  return hasKey(en, key) ? key : fallbackErrorKey;
}

/** Whether a dotted key exists in a translation object. */
export function hasKey(translation: object, key: string): boolean {
  let node: unknown = translation;
  for (const part of key.split('.')) {
    if (typeof node !== 'object' || node === null || !(part in node)) {
      return false;
    }

    node = (node as Record<string, unknown>)[part];
  }

  return typeof node === 'string';
}

/** Every dotted key with a string value, e.g. "common.save". */
export function flattenKeys(translation: object, prefix = ''): string[] {
  return Object.entries(translation).flatMap(([key, value]) =>
    typeof value === 'object' && value !== null ? flattenKeys(value, `${prefix}${key}.`) : [`${prefix}${key}`],
  );
}
