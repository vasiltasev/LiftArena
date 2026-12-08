import { describe, expect, it } from 'vitest';
import { hasKey } from '../i18n';
import en from '../i18n/en.json';
import {
  changePasswordSchema,
  dateOfBirthSchema,
  fieldErrorCodes,
  passwordSchema,
  personalDetailsSchema,
  registerSchema,
  toApiPersonalDetails,
  toApiProfileUpdate,
} from './index';

const today = new Date(2026, 11, 8); // 8 Dec 2026, local time

const details = {
  firstName: ' Ana ',
  lastName: 'Petrova',
  phoneNumber: '+38970123456',
  dateOfBirth: '1998-04-21',
  gender: 'Female',
  preferredLanguage: 'mk',
  emergencyContactName: '',
  emergencyContactPhone: '',
};

const firstMessage = (result: { success: boolean; error?: { issues: { message: string }[] } }) => result.error?.issues[0]?.message;

describe('passwordSchema (same rule as the API)', () => {
  it('needs 10 characters, nothing else', () => {
    expect(passwordSchema.safeParse('aaaaaaaaaa').success).toBe(true);
    expect(firstMessage(passwordSchema.safeParse('short'))).toBe('identity.password_too_short');
    expect(firstMessage(passwordSchema.safeParse('a'.repeat(129)))).toBe('common.too_long');
  });
});

describe('dateOfBirthSchema', () => {
  it.each(['1998-04-21', '1900-01-01', '2026-12-07', '2000-02-29'])('accepts %s', (value) => {
    expect(dateOfBirthSchema(today).safeParse(value).success).toBe(true);
  });

  it.each(['2026-12-08', '2030-01-01', '1899-12-31', '2001-02-29', '1998-13-01', '21.04.1998', ''])('rejects %s', (value) => {
    expect(firstMessage(dateOfBirthSchema(today).safeParse(value))).toBe('identity.date_of_birth_invalid');
  });
});

describe('personalDetailsSchema', () => {
  it('accepts details without an emergency contact', () => {
    expect(personalDetailsSchema(today).safeParse(details).success).toBe(true);
  });

  it('wants emergency name and phone together', () => {
    const result = personalDetailsSchema(today).safeParse({ ...details, emergencyContactName: 'Marko' });
    expect(result.error?.issues).toEqual([expect.objectContaining({ path: ['emergencyContactPhone'], message: 'common.required' })]);
  });

  it('rejects unknown gender and language with their own codes', () => {
    const result = personalDetailsSchema(today).safeParse({ ...details, gender: 'Robot', preferredLanguage: 'de' });
    expect(result.error?.issues.map((i) => i.message)).toEqual(['identity.gender_invalid', 'identity.language_invalid']);
  });
});

describe('API shapes', () => {
  it('register sends null for a missing emergency contact', () => {
    const parsed = personalDetailsSchema(today).parse(details);
    expect(toApiPersonalDetails(parsed)).toMatchObject({ firstName: 'Ana', emergencyContactName: null, emergencyContactPhone: null });
  });

  it('profile update sends empty strings so the API clears the contact', () => {
    const parsed = personalDetailsSchema(today).parse(details);
    expect(toApiProfileUpdate(parsed)).toMatchObject({ emergencyContactName: '', emergencyContactPhone: '' });
  });

  it('maps API field errors to one code per field', () => {
    expect(fieldErrorCodes({ email: ['common.email_invalid', 'x'], phoneNumber: [] })).toEqual({ email: 'common.email_invalid' });
  });
});

describe('every message is translated', () => {
  it('covers all schema messages', () => {
    const failures = [
      registerSchema(today).safeParse({ ...details, email: 'no', password: 'x', gender: '', dateOfBirth: 'x', emergencyContactName: 'a' }),
      changePasswordSchema.safeParse({ currentPassword: '', newPassword: '' }),
    ];
    for (const failure of failures) {
      expect(failure.success).toBe(false);
      for (const issue of failure.error!.issues) {
        expect(hasKey(en, `errors.${issue.message}`), issue.message).toBe(true);
      }
    }
  });
});
