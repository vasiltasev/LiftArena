import { ChevronLeft, ChevronRight, Users } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useGetClassSessions, type ClassTypeResponse, type LocationResponse, type SpaceResponse } from '@liftarena/shared/api';
import { formatDate, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Skeleton } from '@/components/Skeleton';
import { Button } from '@/components/ui/button';
import { cn } from 'cn';
import { place } from './placement';
import { addDays, clock, mondayOf, todayIn, weekWindow, zonedParts } from './time';

const FIRST_HOUR = 6;
const LAST_HOUR = 23;
const HOUR_PX = 44;

/**
 * Week calendar of classes (#122, design/mockups p2 "Week calendar"): one location, all spaces or one, Monday to
 * Sunday in the location's time zone. Cancelled classes stay visible (struck through); a class below its minimum says
 * how many are missing. A class opens its detail page.
 */
export function WeekCalendar({
  gymId,
  location,
  spaces,
  classTypes,
  trainerName,
}: {
  gymId: string;
  location: LocationResponse;
  spaces: SpaceResponse[];
  classTypes: ClassTypeResponse[];
  trainerName: (gymUserId: string) => string | null;
}) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const today = todayIn(location.timeZone);
  const [monday, setMonday] = useState(() => mondayOf(today));
  const [spaceId, setSpaceId] = useState('');
  const sessions = useGetClassSessions(gymId, { ...weekWindow(monday), locationId: location.id }, { query: { enabled: Boolean(gymId) } });
  const shown = place((sessions.data ?? []).filter((s) => !spaceId || s.spaceId === spaceId), monday, location.timeZone);
  const type = (id: string) => classTypes.find((c) => c.id === id);
  const days = Array.from({ length: 7 }, (_, i) => addDays(monday, i));
  const hours = Array.from({ length: LAST_HOUR - FIRST_HOUR }, (_, i) => FIRST_HOUR + i);
  const now = zonedParts(new Date(), location.timeZone);

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="flex items-center gap-2">
          <Button variant="outline" size="icon" aria-label={t('schedule.previousWeek')} onClick={() => setMonday(addDays(monday, -7))}>
            <ChevronLeft aria-hidden />
          </Button>
          <h2 className="min-w-48 text-center font-semibold" aria-live="polite">
            {formatDate(monday, language)} – {formatDate(addDays(monday, 6), language)}
          </h2>
          <Button variant="outline" size="icon" aria-label={t('schedule.nextWeek')} onClick={() => setMonday(addDays(monday, 7))}>
            <ChevronRight aria-hidden />
          </Button>
          <Button variant="outline" size="sm" onClick={() => setMonday(mondayOf(today))}>
            {t('schedule.thisWeek')}
          </Button>
        </div>
        {spaces.length > 1 && (
          <div role="group" aria-label={t('schedule.space')} className="flex flex-wrap gap-1">
            {[{ id: '', name: t('schedule.allSpaces') }, ...spaces].map((s) => (
              <button
                key={s.id}
                type="button"
                aria-pressed={spaceId === s.id}
                onClick={() => setSpaceId(s.id)}
                className={cn(
                  'rounded-full border px-3 py-1 text-sm',
                  spaceId === s.id ? 'border-foreground bg-foreground text-background' : 'text-muted-foreground hover:text-foreground',
                )}
              >
                {s.name}
              </button>
            ))}
          </div>
        )}
      </div>
      {sessions.isError && <ErrorMessage error={sessions.error} onRetry={() => void sessions.refetch()} />}
      {sessions.isPending && <Skeleton className="h-96 w-full" />}
      {sessions.isSuccess && (
        <div className="overflow-x-auto rounded-lg border bg-surface">
          <div className="grid min-w-[56rem] grid-cols-[3.5rem_repeat(7,1fr)]">
            <div />
            {days.map((d) => (
              <div key={d} className={cn('border-l px-2 py-2 text-sm font-medium', d === today ? 'text-primary' : 'text-muted-foreground')}>
                {new Intl.DateTimeFormat(language === 'mk' ? 'mk-MK' : 'en-GB', { weekday: 'short', day: 'numeric', timeZone: 'UTC' }).format(new Date(`${d}T00:00:00Z`))}
              </div>
            ))}
            <div className="relative border-t" style={{ height: hours.length * HOUR_PX }}>
              {hours.map((h, i) => (
                <span key={h} className="absolute left-2 text-xs text-muted-foreground" style={{ top: i * HOUR_PX + 2 }}>
                  {clock(h * 60)}
                </span>
              ))}
            </div>
            {days.map((d, dayIndex) => (
              <div key={d} className={cn('relative border-l border-t', d === today && 'bg-primary/5')} style={{ height: hours.length * HOUR_PX }}>
                {hours.map((h, i) => (
                  <span key={h} aria-hidden className="absolute inset-x-0 border-t border-border/60" style={{ top: i * HOUR_PX }} />
                ))}
                {d === today && now.minutes >= FIRST_HOUR * 60 && now.minutes < LAST_HOUR * 60 && (
                  <span aria-hidden className="absolute inset-x-0 h-0.5 bg-danger-text" style={{ top: ((now.minutes - FIRST_HOUR * 60) / 60) * HOUR_PX }} />
                )}
                <ul aria-label={formatDate(d, language)}>
                  {shown
                    .filter((s) => s.day === dayIndex)
                    .map((s) => {
                      const kind = type(s.classTypeId);
                      const color = kind?.color ?? '#64748B';
                      const top = Math.max(0, ((s.start - FIRST_HOUR * 60) / 60) * HOUR_PX);
                      const height = Math.max(20, ((s.end - Math.max(s.start, FIRST_HOUR * 60)) / 60) * HOUR_PX - 2);
                      const cancelled = s.status === 'Cancelled';
                      const missing = s.minParticipants != null && !cancelled ? s.minParticipants - s.bookedCount : 0;
                      const trainer = trainerName(s.trainerGymUserId);
                      return (
                        <li
                          key={s.id}
                          className="absolute px-0.5"
                          style={{ top, height, left: `${(s.lane / s.lanes) * 100}%`, width: `${100 / s.lanes}%` }}
                        >
                          <Link
                            to={`/dashboard/schedule/sessions/${s.id}`}
                            className={cn('block h-full overflow-hidden rounded-md border-l-4 px-1.5 py-0.5 text-xs hover:brightness-95', cancelled && 'opacity-60')}
                            style={{ borderLeftColor: color, backgroundColor: `color-mix(in srgb, ${color} 15%, var(--color-bg-surface))` }}
                          >
                            <span className="flex items-center gap-1">
                              <span className={cn('truncate font-semibold', cancelled && 'line-through')}>{kind?.name ?? '…'}</span>
                              {missing > 0 && (
                                <span className="ml-auto flex shrink-0 items-center gap-0.5 font-medium text-warning-text" title={t('schedule.needsMore', { count: missing })}>
                                  <Users aria-hidden className="size-3" />
                                  {missing}
                                  <span className="sr-only">{t('schedule.needsMore', { count: missing })}</span>
                                </span>
                              )}
                            </span>
                            <span className="block truncate text-muted-foreground">
                              {clock(s.start)} · {cancelled ? t('schedule.cancelled') : t('schedule.booked', { booked: s.bookedCount, capacity: s.capacity })}
                              {trainer ? ` · ${trainer}` : ''}
                            </span>
                          </Link>
                        </li>
                      );
                    })}
                </ul>
              </div>
            ))}
          </div>
        </div>
      )}
      {sessions.isSuccess && shown.length === 0 && <p className="text-sm text-muted-foreground">{t('schedule.noClassesThisWeek')}</p>}
    </div>
  );
}
