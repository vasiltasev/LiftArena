/**
 * Days at the gym (#123): sessions are UTC instants, people think in the location's days. Same rules as the web
 * calendar (apps/web …/schedule/time.ts); kept tiny here instead of a shared UI helper (packages/shared has no UI code).
 */
export function zonedDate(instant: string | Date, timeZone: string): string {
  const parts = Object.fromEntries(
    new Intl.DateTimeFormat('en-CA', { timeZone, year: 'numeric', month: '2-digit', day: '2-digit' }).formatToParts(new Date(instant)).map((p) => [p.type, p.value]),
  );
  return `${parts.year}-${parts.month}-${parts.day}`;
}

export function addDays(date: string, days: number): string {
  const d = new Date(`${date}T00:00:00Z`);
  d.setUTCDate(d.getUTCDate() + days);
  return d.toISOString().slice(0, 10);
}

/** A UTC window that surely covers these local days in any time zone (a day either side). */
export function window(firstDay: string, days: number): { from: string; to: string } {
  return { from: `${addDays(firstDay, -1)}T00:00:00Z`, to: `${addDays(firstDay, days + 1)}T00:00:00Z` };
}
