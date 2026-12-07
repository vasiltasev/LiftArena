/**
 * Formatting with Intl, never hand-built strings: "1.990,00 ден." in Macedonian, "MKD 1,990.00" in English.
 * Times are shown in the location's time zone (schedules are stored in UTC).
 */

export type Language = 'mk' | 'en';

/** en-GB rather than en-US: 24-hour clock and day-month order, as people in North Macedonia expect. */
const locales: Record<Language, string> = { mk: 'mk-MK', en: 'en-GB' };

/** Money as the API sends it: integer minor units + ISO 4217 currency. */
export interface Money {
  amount: number;
  currency: string;
}

export function formatMoney(money: Money, language: Language): string {
  const formatter = new Intl.NumberFormat(locales[language], { style: 'currency', currency: money.currency });
  const digits = formatter.resolvedOptions().maximumFractionDigits ?? 2;
  return formatter.format(money.amount / 10 ** digits);
}

/** A calendar date ("YYYY-MM-DD"): no time zone involved, so it never shifts by a day. */
export function formatDate(date: string, language: Language): string {
  return new Intl.DateTimeFormat(locales[language], { dateStyle: 'medium', timeZone: 'UTC' }).format(new Date(`${date}T00:00:00Z`));
}

/** A moment (UTC ISO 8601) as date + time in the given IANA time zone, e.g. "Europe/Skopje". */
export function formatDateTime(instant: string, language: Language, timeZone: string): string {
  return new Intl.DateTimeFormat(locales[language], { dateStyle: 'medium', timeStyle: 'short', timeZone }).format(new Date(instant));
}

/** Just the time ("18:00") of a moment in the given time zone. */
export function formatTime(instant: string, language: Language, timeZone: string): string {
  return new Intl.DateTimeFormat(locales[language], { timeStyle: 'short', timeZone }).format(new Date(instant));
}
