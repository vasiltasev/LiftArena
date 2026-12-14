/**
 * Dates and times at a location (#122). Sessions are UTC instants; people read them in the location's time zone, so
 * every conversion names the zone (the browser's own zone may differ, e.g. a manager abroad).
 */

/** An instant's local date (YYYY-MM-DD) and minutes after midnight in a time zone. */
export function zonedParts(instant: string | Date, timeZone: string): { date: string; minutes: number } {
  const parts = Object.fromEntries(
    new Intl.DateTimeFormat('en-CA', { timeZone, year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', hourCycle: 'h23' })
      .formatToParts(new Date(instant))
      .map((p) => [p.type, p.value]),
  );
  return { date: `${parts.year}-${parts.month}-${parts.day}`, minutes: Number(parts.hour) * 60 + Number(parts.minute) };
}

export function addDays(date: string, days: number): string {
  const d = new Date(`${date}T00:00:00Z`);
  d.setUTCDate(d.getUTCDate() + days);
  return d.toISOString().slice(0, 10);
}

/** The Monday of a date's week (the week as the gym counts it). */
export function mondayOf(date: string): string {
  return addDays(date, -((new Date(`${date}T00:00:00Z`).getUTCDay() + 6) % 7));
}

export const todayIn = (timeZone: string) => zonedParts(new Date(), timeZone).date;

/** "HH:mm" for minutes after midnight. */
export const clock = (minutes: number) => `${String(Math.floor(minutes / 60)).padStart(2, '0')}:${String(minutes % 60).padStart(2, '0')}`;

/**
 * A query window that surely covers a local week in any time zone: from a day before Monday to a day after Sunday
 * (UTC). Sessions are then placed by their local date, so the extra edges are simply not shown.
 */
export function weekWindow(monday: string): { from: string; to: string } {
  return { from: `${addDays(monday, -1)}T00:00:00Z`, to: `${addDays(monday, 8)}T00:00:00Z` };
}
