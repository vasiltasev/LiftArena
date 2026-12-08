import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Plus, X } from 'lucide-react';
import { Weekday, type DayHoursDto, type IntervalDto } from '@liftarena/shared/api';
import { errorKey } from '@liftarena/shared/i18n';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';

interface DayRow {
  open: boolean;
  allDay: boolean;
  intervals: IntervalDto[];
}

const days = Object.values(Weekday);
const maxIntervals = 4;
const allDayInterval: IntervalDto = { opensTimeLocal: '00:00', closesTimeLocal: '00:00' };

/** 00:00–00:00 is the API's "open 24 hours". */
export function isAllDay(intervals: readonly IntervalDto[]): boolean {
  return intervals.length === 1 && intervals[0]!.opensTimeLocal === '00:00' && intervals[0]!.closesTimeLocal === '00:00';
}

/** Closing at or before opening means the next day (e.g. 18:00–02:00). "HH:mm" strings compare correctly as text. */
export function endsNextDay(interval: IntervalDto): boolean {
  return interval.closesTimeLocal <= interval.opensTimeLocal;
}

function rowFor(day: Weekday, hours: readonly DayHoursDto[]): DayRow {
  const intervals = hours.find((h) => h.dayOfWeek === day)?.intervals ?? [];
  if (intervals.length === 0) return { open: false, allDay: false, intervals: [{ opensTimeLocal: '07:00', closesTimeLocal: '22:00' }] };
  if (isAllDay(intervals)) return { open: true, allDay: true, intervals: [{ opensTimeLocal: '07:00', closesTimeLocal: '22:00' }] };
  return { open: true, allDay: false, intervals: [...intervals] };
}

/**
 * The whole week on one screen (#77): each day is closed, open 24 hours, or open in up to four intervals (split hours
 * like 07–12 and 16–22). A closing time at or before the opening time runs into the next day (18:00–02:00), shown
 * as "next day". Saved as one PUT, so the week is never half-updated; overlaps (also across midnight) are checked by
 * the API and shown as a translated error. Times are local to the location (`<input type="time">` gives HH:mm).
 */
export function HoursEditor({
  hours,
  pending,
  onSave,
  onCancel,
}: {
  hours: readonly DayHoursDto[];
  pending: boolean;
  onSave: (days: DayHoursDto[]) => void;
  onCancel: () => void;
}) {
  const { t } = useTranslation();
  const [rows, setRows] = useState<Record<Weekday, DayRow>>(
    () => Object.fromEntries(days.map((day) => [day, rowFor(day, hours)])) as Record<Weekday, DayRow>,
  );

  const invalid = days.filter((day) => {
    const row = rows[day];
    return row.open && !row.allDay && row.intervals.some((i) => !i.opensTimeLocal || !i.closesTimeLocal);
  });
  const update = (day: Weekday, change: Partial<DayRow>) => setRows((current) => ({ ...current, [day]: { ...current[day], ...change } }));
  const updateInterval = (day: Weekday, index: number, change: Partial<IntervalDto>) =>
    update(day, { intervals: rows[day].intervals.map((interval, i) => (i === index ? { ...interval, ...change } : interval)) });

  return (
    <form
      noValidate
      className="space-y-3"
      onSubmit={(event) => {
        event.preventDefault();
        if (invalid.length > 0) return;
        onSave(
          days
            .filter((day) => rows[day].open)
            .map((day) => ({ dayOfWeek: day, intervals: rows[day].allDay ? [allDayInterval] : rows[day].intervals })),
        );
      }}
    >
      <fieldset className="space-y-3">
        <legend className="sr-only">{t('settings.hours')}</legend>
        {days.map((day) => {
          const row = rows[day];
          const label = t(`settings.days.${day}`);
          return (
            <div key={day} className="flex flex-wrap items-start gap-3 border-b pb-3 last:border-0">
              <label className="flex w-40 items-center gap-2 pt-2 text-sm font-medium">
                <input type="checkbox" checked={row.open} onChange={(event) => update(day, { open: event.target.checked })} className="size-4" />
                {label}
              </label>
              {row.open ? (
                <div className="space-y-2">
                  <label className="flex items-center gap-2 pt-2 text-sm">
                    <input
                      type="checkbox"
                      checked={row.allDay}
                      onChange={(event) => update(day, { allDay: event.target.checked })}
                      className="size-4"
                      aria-label={`${label}: ${t('settings.allDay')}`}
                    />
                    {t('settings.allDay')}
                  </label>
                  {!row.allDay &&
                    row.intervals.map((interval, index) => (
                      <div key={index} className="flex flex-wrap items-center gap-2">
                        <Input
                          type="time"
                          aria-label={`${label} ${index + 1}: ${t('settings.opens')}`}
                          value={interval.opensTimeLocal}
                          onChange={(event) => updateInterval(day, index, { opensTimeLocal: event.target.value })}
                          aria-invalid={invalid.includes(day) && !interval.opensTimeLocal}
                          className="w-32"
                        />
                        <span aria-hidden>–</span>
                        <Input
                          type="time"
                          aria-label={`${label} ${index + 1}: ${t('settings.closes')}`}
                          value={interval.closesTimeLocal}
                          onChange={(event) => updateInterval(day, index, { closesTimeLocal: event.target.value })}
                          aria-invalid={invalid.includes(day) && !interval.closesTimeLocal}
                          className="w-32"
                        />
                        {interval.opensTimeLocal && interval.closesTimeLocal && endsNextDay(interval) && (
                          <span className="text-xs text-muted-foreground">{t('settings.nextDay')}</span>
                        )}
                        {row.intervals.length > 1 && (
                          <Button
                            type="button"
                            variant="ghost"
                            size="icon"
                            aria-label={`${label} ${index + 1}: ${t('settings.removeInterval')}`}
                            onClick={() => update(day, { intervals: row.intervals.filter((_, i) => i !== index) })}
                          >
                            <X aria-hidden />
                          </Button>
                        )}
                      </div>
                    ))}
                  {!row.allDay && row.intervals.length < maxIntervals && (
                    <Button
                      type="button"
                      variant="ghost"
                      size="sm"
                      onClick={() => update(day, { intervals: [...row.intervals, { opensTimeLocal: '', closesTimeLocal: '' }] })}
                    >
                      <Plus aria-hidden />
                      {t('settings.addInterval')}
                      <span className="sr-only">: {label}</span>
                    </Button>
                  )}
                </div>
              ) : (
                <span className="pt-2 text-sm text-muted-foreground">{t('settings.closedDay')}</span>
              )}
            </div>
          );
        })}
      </fieldset>
      {invalid.length > 0 && <p className="text-sm text-danger-text">{t(errorKey('tenancy.hours_invalid'))}</p>}
      <div className="flex gap-2">
        <Button type="submit" disabled={pending || invalid.length > 0}>
          {t('common.save')}
        </Button>
        <Button type="button" variant="ghost" onClick={onCancel}>
          {t('common.cancel')}
        </Button>
      </div>
    </form>
  );
}
