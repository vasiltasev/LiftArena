import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useSearchParams } from 'react-router';
import { ErrorMessage } from '@/components/ErrorMessage';
import { FacilitiesPanel } from './FacilitiesPanel';
import { Field, Select } from '@/components/form';
import { Skeleton } from '@/components/Skeleton';
import { cn } from 'cn';
import { SchedulesPanel } from './SchedulesPanel';
import { useScheduleData } from './useScheduleData';
import { WeekCalendar } from './WeekCalendar';

/**
 * Schedule (#122, design/screens.md → Schedule): the week calendar of classes and the repeating class schedules, per
 * location. Facilities (#127) show who booked each facility on a day. The tab is in the URL.
 */
export default function SchedulePage() {
  const { t } = useTranslation();
  const [params, setParams] = useSearchParams();
  const requested = params.get('tab');
  const tab = requested === 'schedules' || requested === 'facilities' ? requested : 'calendar';
  const [locationId, setLocationId] = useState('');
  const data = useScheduleData(locationId);
  const location = data.location;
  const canManage = Boolean(location) && data.access.can('Schedule.Manage') && data.access.canActAt(location!.id);

  return (
    <div className="mx-auto max-w-6xl space-y-6">
      <div className="space-y-1">
        <h1 className="font-heading text-2xl font-bold">{t('nav.schedule')}</h1>
        <p className="text-muted-foreground">{t('schedule.hint')}</p>
      </div>
      {data.error && <ErrorMessage error={data.error} />}
      {data.isPending && <Skeleton className="h-64 w-full" />}
      {!data.isPending && !location && <p className="text-muted-foreground">{t('spaces.noLocations')}</p>}
      {location && (
        <>
          <div className="flex flex-wrap items-end justify-between gap-4">
            <div role="tablist" aria-label={t('nav.schedule')} className="flex gap-1 border-b">
              {(['calendar', 'schedules', ...(data.access.can('Bookings.Manage') ? (['facilities'] as const) : [])] as const).map((key) => (
                <button
                  key={key}
                  role="tab"
                  type="button"
                  aria-selected={tab === key}
                  onClick={() => setParams(key === 'calendar' ? {} : { tab: key }, { replace: true })}
                  className={cn(
                    '-mb-px border-b-2 px-3 py-2 text-sm font-medium outline-none focus-visible:ring-2 focus-visible:ring-ring',
                    tab === key ? 'border-primary text-foreground' : 'border-transparent text-muted-foreground hover:text-foreground',
                  )}
                >
                  {t(`schedule.tabs.${key}`)}
                </button>
              ))}
            </div>
            {data.locations.length > 1 && (
              <Field id="schedule-location" label={t('spaces.location')}>
                <Select id="schedule-location" value={location.id} onChange={(e) => setLocationId(e.target.value)}>
                  {data.locations.map((l) => (
                    <option key={l.id} value={l.id}>
                      {l.name}
                    </option>
                  ))}
                </Select>
              </Field>
            )}
          </div>
          <div role="tabpanel">
            {tab === 'facilities' && data.access.can('Bookings.Manage') ? (
              <FacilitiesPanel key={location.id} gymId={data.gymId} location={location} />
            ) : tab === 'calendar' ? (
              <WeekCalendar key={location.id} gymId={data.gymId} location={location} spaces={data.spaces} classTypes={data.classTypes} trainerName={data.trainerName} />
            ) : (
              <SchedulesPanel
                key={location.id}
                gymId={data.gymId}
                location={location}
                spaces={data.spaces}
                classTypes={data.classTypes}
                trainers={data.trainers}
                trainerName={data.trainerName}
                canManage={canManage}
              />
            )}
          </div>
        </>
      )}
    </div>
  );
}
