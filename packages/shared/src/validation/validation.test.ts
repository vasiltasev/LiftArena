import { describe, expect, it } from 'vitest';
import { hasKey } from '../i18n';
import en from '../i18n/en.json';
import { emailSchema, phoneSchema, requiredText, slugSchema } from './index';

describe('slugSchema (same rule as the API validator)', () => {
  it.each(['iron-peak', 'zen-flow', 'gym24', 'abc'])('accepts %s', (slug) => {
    expect(slugSchema.safeParse(slug).success).toBe(true);
  });

  it.each(['ab', 'Iron-Peak', 'iron--peak', '-iron', 'iron-', 'теретана', 'a'.repeat(51)])('rejects %s', (slug) => {
    const result = slugSchema.safeParse(slug);
    expect(result.success).toBe(false);
    expect(result.error?.issues[0]?.message).toBe('tenancy.slug_invalid');
  });
});

describe('messages are translatable error codes', () => {
  it('every message used by the schemas has a translation', () => {
    const failures = [
      slugSchema.safeParse('X'),
      emailSchema.safeParse('not-an-email'),
      phoneSchema.safeParse('070123456'),
      requiredText(5).safeParse(''),
      requiredText(5).safeParse('far too long'),
    ];

    for (const failure of failures) {
      expect(failure.success).toBe(false);
      for (const issue of failure.error!.issues) {
        expect(hasKey(en, `errors.${issue.message}`), issue.message).toBe(true);
      }
    }
  });
});
