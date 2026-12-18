import { z } from 'zod';

// No code generation: Zod would otherwise test whether it may compile validators with `new Function`, which the web
// app's Content Security Policy forbids (no 'unsafe-eval', #205). Plain validation is fast enough for forms.
z.config({ jitless: true });

/**
 * Validation shared by web and mobile forms. Each message is an error code, the same codes the API returns, so one
 * translation (i18n `errors.*`) covers both the instant check in the form and the server's answer.
 * Rules mirror the backend's FluentValidation validators; the server stays the authority.
 */

/** Public gym address /g/{slug}: 3–50 characters, lower-case Latin letters, digits and single hyphens. */
export const slugSchema = z
  .string()
  .min(3, 'tenancy.slug_invalid')
  .max(50, 'tenancy.slug_invalid')
  .regex(/^[a-z0-9]+(-[a-z0-9]+)*$/, 'tenancy.slug_invalid');

export { slugFromName, slugMaxLength } from './slug';

/** IANA names the API accepts ("Europe/Skopje"); the forms pick from the browser's list, so only "chosen" is checked. */
const timeZoneSchema = z.string().min(1, 'tenancy.time_zone_invalid');
const gymLanguageSchema = z.enum(['mk', 'en'], { error: 'tenancy.language_invalid' });

/** Onboarding step 1 (POST /gyms). Reserved and taken addresses are only known by the API. */
export const createGymSchema = z.object({
  name: z.string().trim().min(1, 'common.required').max(100, 'common.too_long'),
  slug: z.string().trim().pipe(z.string().min(3, 'tenancy.slug_invalid').max(50, 'tenancy.slug_invalid').regex(/^[a-z0-9]+(-[a-z0-9]+)*$/, 'tenancy.slug_invalid')),
  defaultTimeZone: timeZoneSchema,
  defaultLanguage: gymLanguageSchema,
});
export type CreateGymValues = z.infer<typeof createGymSchema>;

/** Settings → General and step 1 when coming back (PATCH /gyms/{id}). The slug is shown, never edited. */
export const gymDetailsSchema = z.object({
  name: z.string().trim().min(1, 'common.required').max(100, 'common.too_long'),
  tagline: z.string().trim().max(200, 'common.too_long'),
  defaultTimeZone: timeZoneSchema,
  defaultLanguage: gymLanguageSchema,
});
export type GymDetailsValues = z.infer<typeof gymDetailsSchema>;

export const emailSchema = z.email('common.email_invalid');

/** E.164, e.g. +38970123456 (so the gym can reach the person). */
export const phoneSchema = z.string().regex(/^\+[1-9]\d{7,14}$/, 'common.phone_invalid');

export const requiredText = (max: number) =>
  z.string().trim().min(1, 'common.required').max(max, 'common.too_long');

/** Same rule as the API (current NIST guidance): length over complexity, 10–128 characters of anything. */
export const passwordSchema = z.string().min(10, 'identity.password_too_short').max(128, 'common.too_long');

/** The API's `Gender` enum names (sent as strings). */
export const genders = ['Male', 'Female', 'Other', 'PreferNotToSay'] as const;
export type Gender = (typeof genders)[number];

export const genderSchema = z.enum(genders, { error: 'identity.gender_invalid' });
export const languageSchema = z.enum(['mk', 'en'], { error: 'identity.language_invalid' });

/**
 * Date of birth as the API takes it: `YYYY-MM-DD`, a real calendar date, in the past, from 1900 on.
 * `today` is a parameter so tests don't depend on the clock.
 */
export const dateOfBirthSchema = (today: Date = new Date()) =>
  z
    .string()
    .regex(/^\d{4}-\d{2}-\d{2}$/, 'identity.date_of_birth_invalid')
    .refine((value) => isPastCalendarDate(value, today), 'identity.date_of_birth_invalid');

function isPastCalendarDate(value: string, today: Date): boolean {
  const [year, month, day] = value.split('-').map(Number) as [number, number, number];
  const date = new Date(Date.UTC(year, month - 1, day));
  const isRealDate = date.getUTCFullYear() === year && date.getUTCMonth() === month - 1 && date.getUTCDate() === day;
  const todayUtc = Date.UTC(today.getFullYear(), today.getMonth(), today.getDate());
  return isRealDate && year >= 1900 && date.getTime() < todayUtc;
}

/** Optional phone: empty means "not given" (emergency contact is optional for staff). */
export const optionalPhoneSchema = z.union([z.literal(''), phoneSchema]);
const optionalText = (max: number) => z.string().trim().max(max, 'common.too_long');

/**
 * Personal details, shared by registration and the profile screen. Emergency contact: name and phone go together
 * (one without the other is useless at the desk); required for members is enforced when joining a gym, not here,
 * because staff accounts don't need it (CLAUDE.md, Module 1).
 */
export const personalDetailsSchema = (today?: Date) =>
  z
    .object({
      firstName: requiredText(100),
      lastName: requiredText(100),
      phoneNumber: phoneSchema,
      dateOfBirth: dateOfBirthSchema(today),
      gender: genderSchema,
      preferredLanguage: languageSchema,
      emergencyContactName: optionalText(200),
      emergencyContactPhone: optionalPhoneSchema,
    })
    .superRefine((value, context) => {
      if (value.emergencyContactName && !value.emergencyContactPhone) {
        context.addIssue({ code: 'custom', path: ['emergencyContactPhone'], message: 'common.required' });
      }
      if (value.emergencyContactPhone && !value.emergencyContactName) {
        context.addIssue({ code: 'custom', path: ['emergencyContactName'], message: 'common.required' });
      }
    });

export type PersonalDetails = z.infer<ReturnType<typeof personalDetailsSchema>>;

export const accountSchema = z.object({ email: emailSchema, password: passwordSchema });

/** Everything POST /auth/register takes. Mobile validates it step by step with the parts above. */
export const registerSchema = (today?: Date) => z.intersection(accountSchema, personalDetailsSchema(today));

export const signInSchema = z.object({ email: emailSchema, password: requiredText(128) });

export const changePasswordSchema = z.object({ currentPassword: requiredText(128), newPassword: passwordSchema });

export const resetPasswordSchema = z.object({ newPassword: passwordSchema });

/** For POST /auth/register: empty optional fields become null ("not given"). */
export function toApiPersonalDetails(details: PersonalDetails) {
  return {
    ...details,
    firstName: details.firstName.trim(),
    lastName: details.lastName.trim(),
    emergencyContactName: details.emergencyContactName.trim() || null,
    emergencyContactPhone: details.emergencyContactPhone || null,
  };
}

/**
 * For PATCH /me: every field is sent. In a PATCH, null means "leave as it is", so a cleared emergency contact is sent
 * as an empty string, which the API stores as "none".
 */
export function toApiProfileUpdate(details: PersonalDetails) {
  return {
    ...toApiPersonalDetails(details),
    emergencyContactName: details.emergencyContactName.trim(),
    emergencyContactPhone: details.emergencyContactPhone,
  };
}

/**
 * A validation error from the API (400 with `errors: { field: [codes] }`) as one code per form field, ready for React
 * Hook Form's `setError`. Field names are camelCase on both sides.
 */
export function fieldErrorCodes(fieldErrors: Record<string, string[]>): Record<string, string> {
  return Object.fromEntries(
    Object.entries(fieldErrors)
      .filter(([, codes]) => codes.length > 0)
      .map(([field, codes]) => [field, codes[0]!]),
  );
}
