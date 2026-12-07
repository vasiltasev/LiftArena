import { z } from 'zod';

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

export const emailSchema = z.email('common.email_invalid');

/** E.164, e.g. +38970123456 (needed for SMS). */
export const phoneSchema = z.string().regex(/^\+[1-9]\d{7,14}$/, 'common.phone_invalid');

export const requiredText = (max: number) =>
  z.string().trim().min(1, 'common.required').max(max, 'common.too_long');
