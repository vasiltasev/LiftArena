import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { toast } from 'sonner';
import {
  approveAppointment,
  cancelAppointment,
  declineAppointment,
  getGetAppointmentsQueryKey,
  useGetAppointments,
  useGetLocations,
  type AppointmentResponse,
} from '@liftarena/shared/api';
import { formatDateTime, formatTime, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Skeleton } from '@/components/Skeleton';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';

const statusVariant: Record<string, 'success' | 'danger' | 'neutral' | 'warning' | 'info'> = {
  Requested: 'warning',
  Confirmed: 'success',
  Declined: 'neutral',
  Expired: 'neutral',
  Cancelled: 'neutral',
  Completed: 'info',
  NoShow: 'danger',
};

/**
 * A provider's appointments for the next two weeks (#126, "appointments per provider"), on the staff page. The provider
 * answers requests here too; the desk, Managers and Owners can cancel (the member gets the session back).
 */
export function ProviderAppointments({ gymId, gymUserId, isSelf, canCancel }: { gymId: string; gymUserId: string; isSelf: boolean; canCancel: boolean }) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const [range] = useState(() => {
    const from = new Date();
    from.setHours(0, 0, 0, 0);
    return { from: from.toISOString(), to: new Date(from.getTime() + 14 * 86_400_000).toISOString() };
  });
  const params = { providerGymUserId: gymUserId, ...range };
  const list = useGetAppointments(gymId, params, { query: { enabled: Boolean(gymId) } });
  const locations = useGetLocations(gymId, { query: { enabled: Boolean(gymId) } });
  const zoneOf = (id: string) => locations.data?.find((l) => l.id === id)?.timeZone ?? 'Europe/Skopje';
  const shown = (list.data ?? []).filter((a) => a.status !== 'Cancelled' && a.status !== 'Declined' && a.status !== 'Expired');

  return (
    <Card>
      <CardHeader className="space-y-1">
        <CardTitle>
          <h2 className="text-lg font-semibold">{t('appointments.title')}</h2>
        </CardTitle>
        <p className="text-sm text-muted-foreground">{t('appointments.hint')}</p>
      </CardHeader>
      <CardContent>
        {list.isPending && <Skeleton className="h-24 w-full" />}
        {list.isError && <ErrorMessage error={list.error} onRetry={() => void list.refetch()} />}
        {list.isSuccess && shown.length === 0 && <p className="text-sm text-muted-foreground">{t('appointments.empty')}</p>}
        <ul className="divide-y">
          {shown.map((a) => (
            <Row
              key={a.id}
              gymId={gymId}
              appointment={a}
              when={`${formatDateTime(a.startsAt, language, zoneOf(a.locationId))}–${formatTime(a.endsAt, language, zoneOf(a.locationId))}`}
              isSelf={isSelf}
              canCancel={canCancel || isSelf}
              queryKey={getGetAppointmentsQueryKey(gymId, params)}
            />
          ))}
        </ul>
      </CardContent>
    </Card>
  );
}

function Row({
  gymId,
  appointment: a,
  when,
  isSelf,
  canCancel,
  queryKey,
}: {
  gymId: string;
  appointment: AppointmentResponse;
  when: string;
  isSelf: boolean;
  canCancel: boolean;
  queryKey: readonly unknown[];
}) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const name = `${a.otherFirstName} ${a.otherLastName}`.trim() || t('roster.unknown');
  const act = useMutation({
    mutationFn: (action: 'approve' | 'decline' | 'cancel') =>
      action === 'approve' ? approveAppointment(gymId, a.id) : action === 'decline' ? declineAppointment(gymId, a.id, {}) : cancelAppointment(gymId, a.id, {}),
    meta: { handlesErrors: true },
    onSuccess: (_, action) => {
      void queryClient.invalidateQueries({ queryKey });
      toast.success(t(`appointments.done.${action}`));
    },
  });
  const [openedAt] = useState(() => Date.now());
  const upcoming = Date.parse(a.startsAt) > openedAt && (a.status === 'Requested' || a.status === 'Confirmed');

  return (
    <li className="flex flex-wrap items-center gap-3 py-3">
      <div className="min-w-0 flex-1">
        <p className="font-medium">{name}</p>
        <p className="text-sm text-muted-foreground">
          {a.serviceName} · {when}
        </p>
        {a.notes && <p className="text-sm">{a.notes}</p>}
      </div>
      <Badge variant={statusVariant[a.status] ?? 'neutral'}>{t(`appointments.statuses.${a.status}`)}</Badge>
      {upcoming && (
        <div className="flex gap-1">
          {isSelf && a.status === 'Requested' && (
            <>
              <Button size="sm" disabled={act.isPending} onClick={() => act.mutate('approve')}>
                {t('appointments.approve')}
                <span className="sr-only">: {name}</span>
              </Button>
              <Button size="sm" variant="outline" disabled={act.isPending} onClick={() => act.mutate('decline')}>
                {t('appointments.decline')}
                <span className="sr-only">: {name}</span>
              </Button>
            </>
          )}
          {canCancel && a.status === 'Confirmed' && (
            <Button size="sm" variant="destructive" disabled={act.isPending} onClick={() => act.mutate('cancel')}>
              {t('appointments.cancel')}
              <span className="sr-only">: {name}</span>
            </Button>
          )}
        </div>
      )}
      {act.isError && <ErrorMessage error={act.error} className="w-full" />}
    </li>
  );
}
