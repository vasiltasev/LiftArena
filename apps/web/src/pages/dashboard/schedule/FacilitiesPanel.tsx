import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { toast } from 'sonner';
import {
  cancelFacilityBooking,
  getGetFacilityBookingsQueryKey,
  useGetFacilities,
  useGetFacilityBookings,
  type FacilityBookingResponse,
  type FacilityResponse,
  type LocationResponse,
} from '@liftarena/shared/api';
import { formatTime, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Field } from '@/components/form';
import { Skeleton } from '@/components/Skeleton';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { zonedParts } from './time';

/**
 * Schedule → Facilities (#127): who booked each facility of the location on a day, for the desk. Walk-in facilities have
 * no bookings; their visits are recorded at the door (a kiosk for that service, or the desk's service choice).
 */
export function FacilitiesPanel({ gymId, location }: { gymId: string; location: LocationResponse }) {
  const { t } = useTranslation();
  const [date, setDate] = useState(() => zonedParts(new Date(), location.timeZone).date);
  const facilities = useGetFacilities(gymId, { query: { enabled: Boolean(gymId) } });
  const here = (facilities.data ?? []).filter((f) => f.locationId === location.id);
  const booked = here.filter((f) => f.requiresBooking);
  const walkIn = here.filter((f) => !f.requiresBooking);

  return (
    <div className="space-y-4">
      <Field id="facility-date" label={t('facilities.date')}>
        <Input id="facility-date" type="date" value={date} onChange={(e) => e.target.value && setDate(e.target.value)} className="w-44" />
      </Field>
      {facilities.isPending && <Skeleton className="h-32 w-full" />}
      {facilities.isError && <ErrorMessage error={facilities.error} onRetry={() => void facilities.refetch()} />}
      {facilities.isSuccess && here.length === 0 && <p className="text-muted-foreground">{t('facilities.none')}</p>}
      {booked.map((f) => (
        <FacilityDay key={`${f.spaceId}-${date}`} gymId={gymId} facility={f} date={date} zone={location.timeZone} />
      ))}
      {walkIn.length > 0 && <p className="text-sm text-muted-foreground">{t('facilities.walkInHint', { names: walkIn.map((f) => f.name).join(', ') })}</p>}
    </div>
  );
}

function FacilityDay({ gymId, facility, date, zone }: { gymId: string; facility: FacilityResponse; date: string; zone: string }) {
  const { t } = useTranslation();
  const params = { spaceId: facility.spaceId, date };
  const list = useGetFacilityBookings(gymId, params, { query: { enabled: Boolean(gymId) } });

  return (
    <Card>
      <CardHeader className="space-y-1">
        <CardTitle>
          <h2 className="text-lg font-semibold">{facility.name}</h2>
        </CardTitle>
        <p className="text-sm text-muted-foreground">
          {t('facilities.slotInfo', { minutes: facility.slotMinutes, places: facility.slotCapacity })}
        </p>
      </CardHeader>
      <CardContent>
        {list.isPending && <Skeleton className="h-16 w-full" />}
        {list.isError && <ErrorMessage error={list.error} onRetry={() => void list.refetch()} />}
        {list.isSuccess && list.data.length === 0 && <p className="text-sm text-muted-foreground">{t('facilities.noBookings')}</p>}
        <ul className="divide-y">
          {list.data?.map((b) => <Row key={b.id} gymId={gymId} booking={b} zone={zone} queryKey={getGetFacilityBookingsQueryKey(gymId, params)} />)}
        </ul>
      </CardContent>
    </Card>
  );
}

const statusVariant: Record<string, 'success' | 'danger' | 'neutral' | 'warning'> = {
  Booked: 'neutral',
  Attended: 'success',
  NoShow: 'danger',
  LateCancelled: 'warning',
  Cancelled: 'neutral',
};

function Row({ gymId, booking: b, zone, queryKey }: { gymId: string; booking: FacilityBookingResponse; zone: string; queryKey: readonly unknown[] }) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const queryClient = useQueryClient();
  const [openedAt] = useState(() => Date.now());
  const name = `${b.firstName} ${b.lastName}`.trim() || t('roster.unknown');
  const cancel = useMutation({
    mutationFn: () => cancelFacilityBooking(gymId, b.id),
    meta: { handlesErrors: true },
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey });
      toast.success(t('facilities.cancelled'));
    },
  });

  return (
    <li className="flex flex-wrap items-center gap-3 py-3">
      <span className="w-28 text-sm font-medium">
        {formatTime(b.startsAt, language, zone)}–{formatTime(b.endsAt, language, zone)}
      </span>
      <span className="flex-1">{name}</span>
      <Badge variant={statusVariant[b.status] ?? 'neutral'}>{t(`facilities.statuses.${b.status}`)}</Badge>
      {b.status === 'Booked' && Date.parse(b.startsAt) > openedAt && (
        <Button size="sm" variant="destructive" disabled={cancel.isPending} onClick={() => cancel.mutate()}>
          {t('facilities.cancel')}
          <span className="sr-only">: {name}</span>
        </Button>
      )}
      {cancel.isError && <ErrorMessage error={cancel.error} className="w-full" />}
    </li>
  );
}
