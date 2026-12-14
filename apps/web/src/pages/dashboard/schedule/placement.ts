import type { ClassSessionResponse } from '@liftarena/shared/api';
import { zonedParts } from './time';

export type Placed = ClassSessionResponse & { day: number; start: number; end: number; lane: number; lanes: number };

/** Sessions of a week by local day, each with a lane so classes at the same time in different spaces sit side by side. */
export function place(sessions: ClassSessionResponse[], monday: string, timeZone: string): Placed[] {
  const placed = sessions
    .map((s) => {
      const start = zonedParts(s.startsAt, timeZone);
      const end = zonedParts(s.endsAt, timeZone);
      const day = Math.round((Date.parse(`${start.date}T00:00:00Z`) - Date.parse(`${monday}T00:00:00Z`)) / 86_400_000);
      return { ...s, day, start: start.minutes, end: end.date === start.date ? end.minutes : 24 * 60, lane: 0, lanes: 1 };
    })
    .filter((s) => s.day >= 0 && s.day < 7)
    .sort((a, b) => a.day - b.day || a.start - b.start);
  for (let day = 0; day < 7; day++) {
    const today = placed.filter((s) => s.day === day);
    const laneEnds: number[] = [];
    for (const s of today) {
      const free = laneEnds.findIndex((end) => end <= s.start);
      s.lane = free === -1 ? laneEnds.length : free;
      laneEnds[s.lane] = s.end;
    }
    today.forEach((s) => (s.lanes = Math.max(1, laneEnds.length)));
  }
  return placed;
}

