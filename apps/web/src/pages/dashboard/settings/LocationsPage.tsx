import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Clock, MapPin, Plus, Users } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { toast } from 'sonner';
import {
  createLocation,
  deactivateLocation,
  getGetLocationsQueryKey,
  setLocationHours,
  updateLocation,
  useGetLocations,
  type DayHoursDto,
  type LocationResponse,
} from '@liftarena/shared/api';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Skeleton } from '@/components/Skeleton';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { useGymAccess } from '@/gym/useGymAccess';
import { endsNextDay, HoursEditor, isAllDay } from './HoursEditor';
import { LocationForm, toFormValues, type LocationFormValues } from './LocationForm';

const toRequest = (values: LocationFormValues) => ({
  name: values.name,
  address: values.address || null,
  city: values.city || null,
  timeZone: values.timeZone,
  maxCapacity: values.maxCapacity ? Number(values.maxCapacity) : null,
});

/**
 * Settings → Locations & hours (#24, design/screens.md). Buttons follow the caller's permissions from the API (#25):
 * the Owner adds and edits locations; Owner or Manager edit hours, a Manager only at their own locations; other staff
 * only look.
 */
export default function LocationsPage() {
  const { t } = useTranslation();
  const access = useGymAccess();
  const gymId = access.gym?.gymId ?? '';
  const locations = useGetLocations(gymId, { query: { enabled: Boolean(gymId) } });
  const [adding, setAdding] = useState(false);
  const canManage = access.can('Locations.Manage');

  return (
    <div className="mx-auto max-w-4xl space-y-6">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div className="space-y-1">
          <h1 className="font-heading text-2xl font-bold">{t('settings.locations')}</h1>
          <p className="text-muted-foreground">{t('settings.locationsHint')}</p>
        </div>
        {canManage && !adding && (
          <Button onClick={() => setAdding(true)}>
            <Plus aria-hidden />
            {t('settings.addLocation')}
          </Button>
        )}
      </div>

      {!access.isPending && !access.gym && <p className="text-muted-foreground">{t('settings.noGym')}</p>}
      {access.error && <ErrorMessage error={access.error} />}
      {locations.isError && <ErrorMessage error={locations.error} onRetry={() => void locations.refetch()} />}
      {(access.isPending || locations.isPending) && access.gym && <Skeleton className="h-40 w-full" />}

      {adding && <NewLocationCard gymId={gymId} onDone={() => setAdding(false)} />}

      {locations.data?.length === 0 && !adding && <p className="text-muted-foreground">{t('settings.noLocations')}</p>}
      {locations.data?.map((location) => (
        <LocationCard
          key={location.id}
          gymId={gymId}
          location={location}
          canManage={canManage}
          canEditHours={access.can('LocationHours.Edit') && access.canActAt(location.id)}
        />
      ))}
    </div>
  );
}

function NewLocationCard({ gymId, onDone }: { gymId: string; onDone: () => void }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const create = useMutation({
    mutationFn: (values: LocationFormValues) => createLocation(gymId, toRequest(values)),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: getGetLocationsQueryKey(gymId) });
      toast.success(t('settings.saved'));
      onDone();
    },
  });

  return (
    <Card>
      <CardHeader>
        <CardTitle>
          <h2 className="text-lg font-semibold">{t('settings.addLocation')}</h2>
        </CardTitle>
      </CardHeader>
      <CardContent>
        <LocationForm initial={toFormValues()} submitLabel={t('settings.addLocation')} pending={create.isPending} onSubmit={(v) => create.mutate(v)} onCancel={onDone} />
      </CardContent>
    </Card>
  );
}

function LocationCard({ gymId, location, canManage, canEditHours }: { gymId: string; location: LocationResponse; canManage: boolean; canEditHours: boolean }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const [mode, setMode] = useState<'view' | 'edit' | 'hours'>('view');
  const refresh = () => void queryClient.invalidateQueries({ queryKey: getGetLocationsQueryKey(gymId) });
  const done = (message: string) => {
    refresh();
    toast.success(message);
    setMode('view');
  };

  const update = useMutation({
    // PATCH: null would mean "unchanged", so cleared fields go as "" (address, city) or 0 (capacity) to remove them.
    mutationFn: (values: LocationFormValues) =>
      updateLocation(gymId, location.id, {
        name: values.name,
        address: values.address,
        city: values.city,
        timeZone: values.timeZone,
        maxCapacity: values.maxCapacity ? Number(values.maxCapacity) : 0,
        isActive: null,
      }),
    onSuccess: () => done(t('settings.saved')),
  });
  const hours = useMutation({
    mutationFn: (days: DayHoursDto[]) => setLocationHours(gymId, location.id, { days }),
    onSuccess: () => done(t('settings.saved')),
  });
  const close = useMutation({ mutationFn: () => deactivateLocation(gymId, location.id), onSuccess: () => done(t('settings.locationClosed')) });
  const reopen = useMutation({
    mutationFn: () => updateLocation(gymId, location.id, { name: null, address: null, city: null, timeZone: null, maxCapacity: null, isActive: true }),
    onSuccess: () => done(t('settings.saved')),
  });

  return (
    <Card className={location.isActive ? undefined : 'opacity-75'}>
      <CardHeader>
        <CardTitle>
          <h2 className="flex flex-wrap items-center gap-2 text-lg font-semibold">
            {location.name}
            <Badge variant={location.isActive ? 'success' : 'neutral'}>{location.isActive ? t('settings.active') : t('settings.inactive')}</Badge>
          </h2>
        </CardTitle>
      </CardHeader>
      <CardContent className="space-y-4">
        {mode === 'edit' && (
          <LocationForm
            initial={toFormValues(location)}
            submitLabel={t('common.save')}
            pending={update.isPending}
            onSubmit={(v) => update.mutate(v)}
            onCancel={() => setMode('view')}
          />
        )}
        {mode === 'hours' && <HoursEditor hours={location.hours} pending={hours.isPending} onSave={(days) => hours.mutate(days)} onCancel={() => setMode('view')} />}
        {mode === 'view' && (
          <>
            <dl className="grid gap-3 text-sm sm:grid-cols-3">
              <Detail icon={<MapPin />} label={t('settings.address')} value={[location.address, location.city].filter(Boolean).join(', ') || '—'} />
              <Detail icon={<Clock />} label={t('settings.timeZone')} value={location.timeZone} />
              <Detail icon={<Users />} label={t('settings.maxCapacity')} value={location.maxCapacity ? String(location.maxCapacity) : '—'} />
            </dl>
            <div className="space-y-1">
              <h3 className="text-sm font-medium">{t('settings.hours')}</h3>
              <ul className="grid gap-x-6 text-sm sm:grid-cols-2">
                {(['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'] as const).map((day) => {
                  const intervals = location.hours.find((x) => x.dayOfWeek === day)?.intervals ?? [];
                  const text =
                    intervals.length === 0
                      ? t('settings.closedDay')
                      : isAllDay(intervals)
                        ? t('settings.allDay')
                        : intervals
                            .map((i) => `${i.opensTimeLocal}–${i.closesTimeLocal}${endsNextDay(i) ? ` (${t('settings.nextDay')})` : ''}`)
                            .join(', ');
                  return (
                    <li key={day} className="flex justify-between gap-4 border-b py-1 last:border-0">
                      <span>{t(`settings.days.${day}`)}</span>
                      <span className={intervals.length > 0 ? 'text-right tabular-nums' : 'text-muted-foreground'}>{text}</span>
                    </li>
                  );
                })}
              </ul>
            </div>
            <div className="flex flex-wrap gap-2">
              {canEditHours && (
                <Button variant="outline" size="sm" onClick={() => setMode('hours')}>
                  {t('settings.editHours')}
                  <span className="sr-only">: {location.name}</span>
                </Button>
              )}
              {canManage && (
                <Button variant="outline" size="sm" onClick={() => setMode('edit')}>
                  {t('settings.editLocation')}
                  <span className="sr-only">: {location.name}</span>
                </Button>
              )}
              {canManage && location.isActive && (
                <Button variant="destructive" size="sm" disabled={close.isPending} onClick={() => close.mutate()}>
                  {t('settings.closeLocation')}
                  <span className="sr-only">: {location.name}</span>
                </Button>
              )}
              {canManage && !location.isActive && (
                <Button variant="outline" size="sm" disabled={reopen.isPending} onClick={() => reopen.mutate()}>
                  {t('settings.reopen')}
                </Button>
              )}
            </div>
            {!canManage && !canEditHours && <p className="text-sm text-muted-foreground">{t('settings.notAllowed')}</p>}
          </>
        )}
      </CardContent>
    </Card>
  );
}

function Detail({ icon, label, value }: { icon: React.ReactNode; label: string; value: string }) {
  return (
    <div className="flex items-start gap-2">
      <span aria-hidden className="mt-0.5 text-muted-foreground [&_svg]:size-4">
        {icon}
      </span>
      <div>
        <dt className="text-muted-foreground">{label}</dt>
        <dd className="font-medium">{value}</dd>
      </div>
    </div>
  );
}
