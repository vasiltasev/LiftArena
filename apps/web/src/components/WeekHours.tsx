import { useTranslation } from 'react-i18next';
import type { DayHoursDto } from '@liftarena/shared/api';
import { endsNextDay, isAllDay } from '@/pages/dashboard/settings/HoursEditor';

const week = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'] as const;

/** A location's week: split hours, past midnight ("next day"), 24 hours, closed days. Used in Settings and on the public page. */
export function WeekHours({ hours }: { hours: readonly DayHoursDto[] }) {
  const { t } = useTranslation();
  return (
    <ul className="grid gap-x-6 text-sm sm:grid-cols-2">
      {week.map((day) => {
        const intervals = hours.find((x) => x.dayOfWeek === day)?.intervals ?? [];
        const text =
          intervals.length === 0
            ? t('settings.closedDay')
            : isAllDay(intervals)
              ? t('settings.allDay')
              : intervals.map((i) => `${i.opensTimeLocal}–${i.closesTimeLocal}${endsNextDay(i) ? ` (${t('settings.nextDay')})` : ''}`).join(', ');
        return (
          <li key={day} className="flex justify-between gap-4 border-b py-1 last:border-0">
            <span>{t(`settings.days.${day}`)}</span>
            <span className={intervals.length > 0 ? 'text-right tabular-nums' : 'text-muted-foreground'}>{text}</span>
          </li>
        );
      })}
    </ul>
  );
}
