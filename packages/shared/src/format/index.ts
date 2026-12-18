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
  return new Intl.NumberFormat(locales[language], { style: 'currency', currency: money.currency }).format(toMajorUnits(money));
}

/**
 * Minor units → whole units of the currency (199000 MKD → 1990), by the currency's own decimals (ISO 4217 via Intl:
 * 0 for JPY, 3 for KWD), the same rule as the API's emails. For charts and inputs that need a plain number.
 */
export function toMajorUnits(money: Money): number {
  const digits = new Intl.NumberFormat('en', { style: 'currency', currency: money.currency }).resolvedOptions().maximumFractionDigits ?? 2;
  return money.amount / 10 ** digits;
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
