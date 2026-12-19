import { readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { describe, expect, it } from 'vitest';
import en from './en.json';
import mk from './mk.json';
import { errorKey, flattenKeys, hasKey } from './index';

describe('translations', () => {
  it('Macedonian and English have exactly the same keys', () => {
    expect(flattenKeys(mk).sort()).toEqual(flattenKeys(en).sort());
  });

  it('no translation is empty', () => {
    for (const translation of [en, mk]) {
      for (const key of flattenKeys(translation)) {
        expect(hasKey(translation, key), key).toBe(true);
      }
    }
  });

  it('every error code the backend can return has a translation', () => {
    // Scans the C# sources for error codes ("tenancy.gym_not_found", "common.validation_failed", ...), so adding an
    // error in the API without translating it fails this test.
    const modules = 'common|tenancy|identity|billing|scheduling|checkin|notifications|messaging|training|waivers|sales|analytics';
    const pattern = new RegExp(`"((?:${modules})\\.[a-z_]+)"`, 'g');
    const apiSource = join(import.meta.dirname, '../../../../apps/api/src');

    const codes = new Set<string>();
    for (const file of readdirSync(apiSource, { recursive: true, encoding: 'utf8' })) {
      // Migrations and the demo data writer (#206) name tables as "schema.table", which looks like a code.
      if (file.endsWith('.cs') && !file.includes('Migrations') && !file.includes('Demo')) {
        const code = readFileSync(join(apiSource, file), 'utf8')
          .split('\n')
          .filter((line) => !line.trimStart().startsWith('//')) // skip comments and XML docs
          .filter((line) => !line.includes('[EventName(')) // outbox event names look like codes but aren't errors
          .join('\n');
        for (const match of code.matchAll(pattern)) {
          codes.add(match[1]!);
        }
      }
    }

    expect(codes.size).toBeGreaterThan(5);
    const missing = [...codes].filter((code) => !hasKey(en, `errors.${code}`) || !hasKey(mk, `errors.${code}`));
    expect(missing).toEqual([]);
  });

  it('maps codes to keys and falls back for unknown codes', () => {
    expect(errorKey('tenancy.gym_not_found')).toBe('errors.tenancy.gym_not_found');
    expect(errorKey('billing.something_new')).toBe('errors.common.unexpected_error');
    expect(errorKey(undefined)).toBe('errors.common.unexpected_error');
  });
});
