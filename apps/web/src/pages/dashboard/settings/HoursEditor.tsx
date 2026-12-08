import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Weekday, type HoursDto } from '@liftarena/shared/api';
import { errorKey } from '@liftarena/shared/i18n';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';

interface DayRow {
  open: boolean;
  opens: string;
  closes: string;
}

const days = Object.values(Weekday);

/**
 * The whole week on one screen: each day is open (with times) or closed. Saved as one PUT, so the week can never be
 * half-updated. Times are local to the location (`<input type="time">` gives HH:mm).
 */
export function HoursEditor({
  hours,
  pending,
  onSave,
  onCancel,
}: {
  hours: readonly HoursDto[];
  pending: boolean;
  onSave: (days: HoursDto[]) => void;
  onCancel: () => void;
}) {
  const { t } = useTranslation();
  const [rows, setRows] = useState<Record<Weekday, DayRow>>(() =>
    Object.fromEntries(
      days.map((day) => {
        const existing = hours.find((h) => h.dayOfWeek === day);
        return [day, { open: Boolean(existing), opens: existing?.opensTimeLocal ?? '07:00', closes: existing?.closesTimeLocal ?? '22:00' }];
      }),
    ) as Record<Weekday, DayRow>,
  );

  const invalid = days.filter((day) => rows[day].open && !(rows[day].opens && rows[day].closes && rows[day].opens < rows[day].closes));
  const update = (day: Weekday, change: Partial<DayRow>) => setRows((current) => ({ ...current, [day]: { ...current[day], ...change } }));

  return (
    <form
      noValidate
      className="space-y-3"
      onSubmit={(event) => {
        event.preventDefault();
        if (invalid.length > 0) return;
        onSave(days.filter((day) => rows[day].open).map((day) => ({ dayOfWeek: day, opensTimeLocal: rows[day].opens, closesTimeLocal: rows[day].closes })));
      }}
    >
      <fieldset className="space-y-2">
        <legend className="sr-only">{t('settings.hours')}</legend>
        {days.map((day) => {
          const row = rows[day];
          const label = t(`settings.days.${day}`);
          return (
            <div key={day} className="flex flex-wrap items-center gap-3">
              <label className="flex w-40 items-center gap-2 text-sm font-medium">
                <input type="checkbox" checked={row.open} onChange={(event) => update(day, { open: event.target.checked })} className="size-4" />
                {label}
              </label>
              {row.open ? (
                <div className="flex items-center gap-2">
                  <Input
                    type="time"
                    aria-label={`${label}: ${t('settings.opens')}`}
                    value={row.opens}
                    onChange={(event) => update(day, { opens: event.target.value })}
                    aria-invalid={invalid.includes(day)}
                    className="w-32"
                  />
                  <span aria-hidden>–</span>
                  <Input
                    type="time"
                    aria-label={`${label}: ${t('settings.closes')}`}
                    value={row.closes}
                    onChange={(event) => update(day, { closes: event.target.value })}
                    aria-invalid={invalid.includes(day)}
                    className="w-32"
                  />
                </div>
              ) : (
                <span className="text-sm text-muted-foreground">{t('settings.closedDay')}</span>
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
