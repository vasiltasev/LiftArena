import { useMutation, useQueryClient } from '@tanstack/react-query';
import { ArrowLeft, Ban, Users } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { toast } from 'sonner';
import {
  cancelClassSession,
  editClassSession,
  getGetClassSessionQueryKey,
  getGetClassSessionsQueryKey,
  runClassAnyway,
  useGetClassSession,
  type ClassSessionResponse,
  type StaffMemberResponse,
} from '@liftarena/shared/api';
import { formatDateTime, formatTime, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Field, Select } from '@/components/form';
import { Skeleton } from '@/components/Skeleton';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { useGymAccess } from '@/gym/useGymAccess';
import { RosterCard } from './RosterCard';
import { useWatch } from '@/live/live';
import { useScheduleData } from './useScheduleData';

/**
 * One class (#122, design/mockups p2 "Session detail"): when and where, who teaches, spots. Owners and Managers change
 * this class only (substitute trainer, spots) or cancel it; the schedule it came from stays as it is. Who booked and
 * the waitlist join with booking (#123, #124).
 */
export default function SessionPage() {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const { sessionId = '' } = useParams();
  const gymId = useGymAccess().gym?.gymId ?? '';
  const session = useGetClassSession(gymId, sessionId, { query: { enabled: Boolean(gymId && sessionId) } });
  const data = useScheduleData(session.data?.locationId ?? '');
  const s = session.data;
  useWatch('Session', gymId, sessionId); // spots and the roster refresh live (#170)
  const zone = data.location?.timeZone ?? 'Europe/Skopje';
  const kind = s ? data.classTypes.find((c) => c.id === s.classTypeId) : undefined;
  const [openedAt] = useState(() => Date.now()); // read once: a class that ends while the page is open needs a reload
  const open = s?.status === 'Scheduled' && Date.parse(s.endsAt) > openedAt;
  const canManage = Boolean(s) && data.access.can('Schedule.Manage') && data.access.canActAt(s!.locationId);

  return (
    <div className="mx-auto max-w-3xl space-y-6">
      <Link to="/dashboard/schedule" className="inline-flex items-center gap-1 text-sm text-muted-foreground hover:text-foreground">
        <ArrowLeft aria-hidden className="size-4" />
        {t('nav.schedule')}
      </Link>
      {session.isPending && <Skeleton className="h-40 w-full" />}
      {session.isError && <ErrorMessage error={session.error} onRetry={() => void session.refetch()} />}
      {s && (
        <>
          <div className="space-y-1">
            <div className="flex flex-wrap items-center gap-3">
              <span aria-hidden className="size-4 rounded" style={{ backgroundColor: kind?.color ?? '#64748B' }} />
              <h1 className="font-heading text-2xl font-bold">{kind?.name ?? '…'}</h1>
              <Badge variant={s.status === 'Cancelled' ? 'danger' : 'neutral'}>{t(`schedule.statuses.${s.status}`)}</Badge>
              {s.isEdited && <Badge variant="info">{t('schedule.edited')}</Badge>}
            </div>
            <p className="text-muted-foreground">
              {formatDateTime(s.startsAt, language, zone)}–{formatTime(s.endsAt, language, zone)} ·{' '}
              {data.spaces.find((x) => x.id === s.spaceId)?.name ?? '…'} · {data.location?.name}
            </p>
            {s.cancellationReason && (
              <p className="text-sm">
                {s.cancellationReason === 'MinimumNotReached' ? t('schedule.minimumNotReached') : t('schedule.cancelReason', { reason: s.cancellationReason })}
              </p>
            )}
          </div>
          <dl className="grid gap-4 sm:grid-cols-3">
            {[
              [t('schedule.bookedTitle'), `${s.bookedCount}/${s.capacity}`],
              [t('classTypes.minimum'), s.minParticipants?.toString() ?? '—'],
              [t('schedule.trainer'), data.trainerName(s.trainerGymUserId) ?? '—'],
            ].map(([label, value]) => (
              <div key={label} className="rounded-lg border bg-surface p-4">
                <dt className="text-sm text-muted-foreground">{label}</dt>
                <dd className="text-xl font-semibold">{value}</dd>
              </div>
            ))}
          </dl>
          {s.minParticipants != null && open && (
            <MinimumCard gymId={data.gymId} session={s} canDecide={canManage || s.trainerGymUserId === data.access.gymUserId} />
          )}
          {data.access.can('Bookings.Manage') && <RosterCard gymId={data.gymId} session={s} />}
          {canManage && open && (
            <ManageCard
              key={`${s.trainerGymUserId}-${s.capacity}-${s.minParticipants}`}
              gymId={data.gymId}
              session={s}
              trainers={data.trainers}
              spaceCapacity={data.spaces.find((x) => x.id === s.spaceId)?.capacity}
            />
          )}
        </>
      )}
    </div>
  );
}

function ManageCard({ gymId, session, trainers, spaceCapacity }: { gymId: string; session: ClassSessionResponse; trainers: StaffMemberResponse[]; spaceCapacity?: number }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const [trainerId, setTrainerId] = useState(session.trainerGymUserId);
  const [capacity, setCapacity] = useState(String(session.capacity));
  const [minimum, setMinimum] = useState(session.minParticipants?.toString() ?? '');
  const [reason, setReason] = useState('');
  const [cancelling, setCancelling] = useState(false);
  const saved = (updated: ClassSessionResponse) => {
    queryClient.setQueryData(getGetClassSessionQueryKey(gymId, session.id), updated);
    void queryClient.invalidateQueries({ queryKey: getGetClassSessionsQueryKey(gymId) });
  };
  const edit = useMutation({
    mutationFn: () =>
      editClassSession(gymId, session.id, { trainerGymUserId: trainerId, capacity: Number(capacity), minParticipants: minimum ? Number(minimum) : null }),
    meta: { handlesErrors: true },
    onSuccess: (updated) => {
      saved(updated);
      toast.success(t('common.saved'));
    },
  });
  const cancel = useMutation({
    mutationFn: () => cancelClassSession(gymId, session.id, { reason: reason.trim() || null }),
    meta: { handlesErrors: true },
    onSuccess: (updated) => {
      saved(updated);
      toast.success(t('schedule.cancelledToast'));
    },
  });
  const capacityValid = /^\d+$/.test(capacity) && +capacity >= 1 && (spaceCapacity === undefined || +capacity <= spaceCapacity);
  const minimumValid = minimum === '' || (/^\d+$/.test(minimum) && +minimum >= 1 && +minimum <= +capacity);

  return (
    <Card>
      <CardHeader className="space-y-1">
        <CardTitle>
          <h2 className="text-lg font-semibold">{t('schedule.thisClassOnly')}</h2>
        </CardTitle>
        <p className="text-sm text-muted-foreground">{t('schedule.thisClassOnlyHint')}</p>
      </CardHeader>
      <CardContent className="space-y-6">
        <form
          className="grid items-end gap-4 sm:grid-cols-[1fr_7rem_7rem_auto]"
          onSubmit={(e) => {
            e.preventDefault();
            if (capacityValid && minimumValid) edit.mutate();
          }}
        >
          <Field id="session-trainer" label={t('schedule.trainer')}>
            <Select id="session-trainer" value={trainerId} onChange={(e) => setTrainerId(e.target.value)}>
              {trainers.map((s) => (
                <option key={s.gymUserId} value={s.gymUserId}>
                  {`${s.firstName} ${s.lastName}`.trim() || s.email}
                </option>
              ))}
            </Select>
          </Field>
          <Field id="session-capacity" label={t('classTypes.capacity')} error={capacityValid ? undefined : { type: 'invalid', message: 'scheduling.capacity_over_space' }}>
            <Input id="session-capacity" inputMode="numeric" value={capacity} onChange={(e) => setCapacity(e.target.value.trim())} />
          </Field>
          <Field id="session-minimum" label={t('classTypes.minimum')} optional error={minimumValid ? undefined : { type: 'invalid', message: 'scheduling.min_participants_invalid' }}>
            <Input id="session-minimum" inputMode="numeric" value={minimum} onChange={(e) => setMinimum(e.target.value.trim())} />
          </Field>
          <Button type="submit" disabled={edit.isPending}>
            {t('common.save')}
          </Button>
        </form>
        {edit.isError && <ErrorMessage error={edit.error} />}
        <div className="space-y-3 border-t pt-4">
          {!cancelling ? (
            <Button variant="destructive" onClick={() => setCancelling(true)}>
              <Ban aria-hidden />
              {t('schedule.cancelClass')}
            </Button>
          ) : (
            <>
              <Field id="cancel-reason" label={t('schedule.cancelReasonLabel')} optional>
                <Input id="cancel-reason" maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} />
              </Field>
              <p className="text-sm text-muted-foreground">{t('schedule.cancelWarning')}</p>
              <div className="flex gap-2">
                <Button variant="destructive" disabled={cancel.isPending} onClick={() => cancel.mutate()}>
                  {t('schedule.cancelConfirm')}
                </Button>
                <Button variant="ghost" onClick={() => setCancelling(false)}>
                  {t('common.back')}
                </Button>
              </div>
            </>
          )}
          {cancel.isError && <ErrorMessage error={cancel.error} />}
        </div>
      </CardContent>
    </Card>
  );
}

/**
 * Minimum group size (#49): until the decision time, a class with too few bookings shows how many are missing; its
 * trainer or a manager can keep it anyway. After the check it says it runs (or it was cancelled, shown above).
 */
function MinimumCard({ gymId, session, canDecide }: { gymId: string; session: ClassSessionResponse; canDecide: boolean }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const missing = Math.max(0, (session.minParticipants ?? 0) - session.bookedCount);
  const run = useMutation({
    mutationFn: () => runClassAnyway(gymId, session.id),
    meta: { handlesErrors: true },
    onSuccess: (updated) => {
      queryClient.setQueryData(getGetClassSessionQueryKey(gymId, session.id), updated);
      void queryClient.invalidateQueries({ queryKey: getGetClassSessionsQueryKey(gymId) });
      toast.success(t('schedule.runsAnywayToast'));
    },
  });
  const text = session.runAnyway
    ? t('schedule.runsAnyway')
    : session.minCheckedAt || missing === 0
      ? t('schedule.minimumReached')
      : t('schedule.minimumMissing', { count: missing });

  return (
    <div className="flex flex-wrap items-center gap-3 rounded-lg border bg-info-subtle p-4 text-info-text">
      <Users aria-hidden className="size-5 shrink-0" />
      <p className="flex-1 text-sm font-medium">{text}</p>
      {canDecide && !session.runAnyway && !session.minCheckedAt && missing > 0 && (
        <Button variant="outline" size="sm" disabled={run.isPending} onClick={() => run.mutate()}>
          {t('schedule.runAnyway')}
        </Button>
      )}
      {run.isError && <ErrorMessage error={run.error} className="w-full" />}
    </div>
  );
}
