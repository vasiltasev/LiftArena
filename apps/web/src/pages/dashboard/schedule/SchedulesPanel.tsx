import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Pencil, Plus, Square } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { toast } from 'sonner';
import {
  ApiError,
  createClassSchedule,
  endClassSchedule,
  getGetClassSchedulesQueryKey,
  getGetClassSessionsQueryKey,
  updateClassSchedule,
  useGetClassSchedules,
  type ClassScheduleRequest,
  type ClassScheduleResponse,
  type ClassTypeResponse,
  type DayOfWeek,
  type LocationResponse,
  type SpaceResponse,
  type StaffMemberResponse,
} from '@liftarena/shared/api';
import { formatDate, formatDateTime, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Field, Select } from '@/components/form';
import { Skeleton } from '@/components/Skeleton';
import { Button } from '@/components/ui/button';
import { Card, CardContent } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { todayIn } from './time';

const weekdays: DayOfWeek[] = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'];

/**
 * Repeating classes at a location (#122, design/mockups p2 "Class schedules"). Saving creates the next 4 weeks of
 * classes at once; a clash with another class in the space is refused and says when. Editing sends the version read
 * (If-Match), so two people can't overwrite each other.
 */
export function SchedulesPanel({
  gymId,
  location,
  spaces,
  classTypes,
  trainers,
  trainerName,
  canManage,
}: {
  gymId: string;
  location: LocationResponse;
  spaces: SpaceResponse[];
  classTypes: ClassTypeResponse[];
  trainers: StaffMemberResponse[];
  trainerName: (gymUserId: string) => string | null;
  canManage: boolean;
}) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const [editing, setEditing] = useState<ClassScheduleResponse | 'new' | null>(null);
  const schedules = useGetClassSchedules(gymId, { locationId: location.id }, { query: { enabled: Boolean(gymId) } });
  const queryClient = useQueryClient();
  const refresh = () => {
    void queryClient.invalidateQueries({ queryKey: getGetClassSchedulesQueryKey(gymId) });
    void queryClient.invalidateQueries({ queryKey: getGetClassSessionsQueryKey(gymId) });
  };
  const end = useMutation({
    mutationFn: (id: string) => endClassSchedule(gymId, id),
    meta: { handlesErrors: true },
    onSuccess: () => {
      refresh();
      toast.success(t('schedule.ended'));
    },
  });
  const typeName = (id: string) => classTypes.find((c) => c.id === id)?.name ?? '…';
  const spaceName = (id: string) => spaces.find((s) => s.id === id)?.name ?? '…';
  const canAdd = canManage && spaces.length > 0 && classTypes.some((c) => c.isActive) && trainers.length > 0;

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <p className="text-sm text-muted-foreground">{t('schedule.schedulesHint')}</p>
        {canAdd && editing === null && (
          <Button onClick={() => setEditing('new')}>
            <Plus aria-hidden />
            {t('schedule.newSchedule')}
          </Button>
        )}
      </div>
      {canManage && !canAdd && <p className="text-sm">{t('schedule.needsSetup')}</p>}
      {editing !== null && (
        <Card>
          <CardContent className="pt-6">
            <ScheduleForm
              key={editing === 'new' ? 'new' : editing.id}
              gymId={gymId}
              location={location}
              schedule={editing === 'new' ? undefined : editing}
              spaces={spaces}
              classTypes={classTypes.filter((c) => c.isActive)}
              trainers={trainers}
              onDone={() => {
                setEditing(null);
                refresh();
              }}
            />
          </CardContent>
        </Card>
      )}
      {schedules.isPending && <Skeleton className="h-32 w-full" />}
      {schedules.isError && <ErrorMessage error={schedules.error} onRetry={() => void schedules.refetch()} />}
      {schedules.data?.length === 0 && editing === null && <p className="text-muted-foreground">{t('schedule.noSchedules')}</p>}
      {end.isError && <ErrorMessage error={end.error} />}
      <ul className="space-y-2">
        {schedules.data?.map((s) => (
          <li key={s.id} className="flex flex-wrap items-start justify-between gap-3 rounded-lg border bg-surface p-4">
            <div className="min-w-0 space-y-1">
              <p className="font-medium">
                {typeName(s.classTypeId)} · {s.startTimeLocal}
              </p>
              <p className="text-sm text-muted-foreground">
                {s.daysOfWeek.map((d) => t(`schedule.short.${d}`)).join(', ')} · {t('catalog.minutes', { count: s.durationMinutes })} · {spaceName(s.spaceId)}
                {trainerName(s.trainerGymUserId) ? ` · ${trainerName(s.trainerGymUserId)}` : ''}
              </p>
              <p className="text-sm text-muted-foreground">
                {t('schedule.spots', { count: s.capacity })}
                {s.minParticipants != null ? ` · ${t('schedule.minimum', { count: s.minParticipants })}` : ''} ·{' '}
                {s.validUntil
                  ? t('schedule.between', { from: formatDate(s.validFrom, language), until: formatDate(s.validUntil, language) })
                  : t('schedule.from', { from: formatDate(s.validFrom, language) })}
              </p>
            </div>
            {canManage && editing === null && (
              <div className="flex gap-1">
                <Button variant="ghost" size="sm" onClick={() => setEditing(s)}>
                  <Pencil aria-hidden />
                  {t('staff.edit')}
                  <span className="sr-only">: {typeName(s.classTypeId)} {s.startTimeLocal}</span>
                </Button>
                <Button
                  variant="ghost"
                  size="sm"
                  disabled={end.isPending}
                  onClick={() => window.confirm(t('schedule.endConfirm', { name: `${typeName(s.classTypeId)} ${s.startTimeLocal}` })) && end.mutate(s.id)}
                >
                  <Square aria-hidden />
                  {t('schedule.end')}
                  <span className="sr-only">: {typeName(s.classTypeId)} {s.startTimeLocal}</span>
                </Button>
              </div>
            )}
          </li>
        ))}
      </ul>
    </div>
  );
}

const whole = (value: string, min: number, max: number) => /^\d+$/.test(value) && +value >= min && +value <= max;

function ScheduleForm({
  gymId,
  location,
  schedule,
  spaces,
  classTypes,
  trainers,
  onDone,
}: {
  gymId: string;
  location: LocationResponse;
  schedule?: ClassScheduleResponse;
  spaces: SpaceResponse[];
  classTypes: ClassTypeResponse[];
  trainers: StaffMemberResponse[];
  onDone: () => void;
}) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const first = classTypes[0];
  const [classTypeId, setClassTypeId] = useState(schedule?.classTypeId ?? first?.id ?? '');
  const [spaceId, setSpaceId] = useState(schedule?.spaceId ?? spaces[0]?.id ?? '');
  const [trainerId, setTrainerId] = useState(schedule?.trainerGymUserId ?? trainers[0]?.gymUserId ?? '');
  const [days, setDays] = useState<DayOfWeek[]>(schedule?.daysOfWeek ?? []);
  const [start, setStart] = useState(schedule?.startTimeLocal ?? '18:00');
  const [duration, setDuration] = useState(String(schedule?.durationMinutes ?? first?.defaultDurationMinutes ?? 60));
  const [capacity, setCapacity] = useState(String(schedule?.capacity ?? first?.defaultCapacity ?? 12));
  const [minimum, setMinimum] = useState(schedule ? (schedule.minParticipants?.toString() ?? '') : (first?.defaultMinParticipants?.toString() ?? ''));
  const [validFrom, setValidFrom] = useState(schedule?.validFrom ?? todayIn(location.timeZone));
  const [validUntil, setValidUntil] = useState(schedule?.validUntil ?? '');
  const [tried, setTried] = useState(false);
  const space = spaces.find((s) => s.id === spaceId);

  const errors = {
    days: days.length > 0 ? undefined : 'scheduling.days_invalid',
    duration: whole(duration, 5, 480) ? undefined : 'scheduling.duration_invalid',
    capacity: !whole(capacity, 1, 1000) ? 'scheduling.capacity_invalid' : space && +capacity > space.capacity ? 'scheduling.capacity_over_space' : undefined,
    minimum: minimum === '' || (whole(minimum, 1, 1000) && +minimum <= +capacity) ? undefined : 'scheduling.min_participants_invalid',
    until: !validUntil || validUntil >= validFrom ? undefined : 'scheduling.availability_dates_invalid',
  };
  const fieldError = (code: string | undefined) => (tried && code ? { type: 'invalid', message: code } : undefined);

  /** A new class type brings its defaults (length, spots, minimum) into a new schedule. */
  const chooseType = (id: string) => {
    setClassTypeId(id);
    const kind = classTypes.find((c) => c.id === id);
    if (!schedule && kind) {
      setDuration(String(kind.defaultDurationMinutes));
      setCapacity(String(Math.min(kind.defaultCapacity, space?.capacity ?? kind.defaultCapacity)));
      setMinimum(kind.defaultMinParticipants?.toString() ?? '');
    }
  };

  const save = useMutation({
    mutationFn: () => {
      const body: ClassScheduleRequest = {
        classTypeId,
        spaceId,
        trainerGymUserId: trainerId,
        daysOfWeek: weekdays.filter((d) => days.includes(d)),
        startTimeLocal: start,
        durationMinutes: Number(duration),
        capacity: Number(capacity),
        minParticipants: minimum === '' ? null : Number(minimum),
        validFrom,
        validUntil: validUntil || null,
      };
      return schedule
        ? updateClassSchedule(gymId, schedule.id, body, { headers: { 'If-Match': `"${schedule.version}"` } })
        : createClassSchedule(gymId, body);
    },
    meta: { handlesErrors: true },
    onSuccess: () => {
      toast.success(t('common.saved'));
      onDone();
    },
  });
  const clashAt = save.error instanceof ApiError && typeof save.error.problem?.at === 'string' ? save.error.problem.at : null;

  return (
    <form
      noValidate
      className="space-y-4"
      onSubmit={(event) => {
        event.preventDefault();
        setTried(true);
        if (Object.values(errors).every((e) => !e) && classTypeId && spaceId && trainerId) {
          save.mutate();
        }
      }}
    >
      <div className="grid gap-4 sm:grid-cols-3">
        <Field id="schedule-type" label={t('schedule.classType')}>
          <Select id="schedule-type" value={classTypeId} onChange={(e) => chooseType(e.target.value)}>
            {classTypes.map((c) => (
              <option key={c.id} value={c.id}>
                {c.name}
              </option>
            ))}
          </Select>
        </Field>
        <Field id="schedule-space" label={t('schedule.space')}>
          <Select id="schedule-space" value={spaceId} onChange={(e) => setSpaceId(e.target.value)}>
            {spaces.map((s) => (
              <option key={s.id} value={s.id}>
                {s.name} ({t('spaces.people', { count: s.capacity })})
              </option>
            ))}
          </Select>
        </Field>
        <Field id="schedule-trainer" label={t('schedule.trainer')}>
          <Select id="schedule-trainer" value={trainerId} onChange={(e) => setTrainerId(e.target.value)}>
            {trainers.map((s) => (
              <option key={s.gymUserId} value={s.gymUserId}>
                {`${s.firstName} ${s.lastName}`.trim() || s.email}
              </option>
            ))}
          </Select>
        </Field>
      </div>
      <fieldset className="space-y-2">
        <legend className="text-sm font-medium">{t('schedule.days')}</legend>
        <div className="flex flex-wrap gap-2">
          {weekdays.map((d) => (
            <label key={d} className="flex items-center gap-1.5 rounded-md border px-2.5 py-1.5 text-sm">
              <input
                type="checkbox"
                className="size-4 accent-primary"
                checked={days.includes(d)}
                onChange={(e) => setDays(e.target.checked ? [...days, d] : days.filter((x) => x !== d))}
              />
              {t(`settings.days.${d}`)}
            </label>
          ))}
        </div>
        {tried && errors.days && <p className="text-sm text-danger-text">{t(`errors.${errors.days}`)}</p>}
      </fieldset>
      <div className="grid gap-4 sm:grid-cols-4">
        <Field id="schedule-start" label={t('schedule.startsAt')}>
          <Input id="schedule-start" type="time" value={start} onChange={(e) => setStart(e.target.value)} />
        </Field>
        <Field id="schedule-duration" label={t('classTypes.duration')} error={fieldError(errors.duration)}>
          <Input id="schedule-duration" inputMode="numeric" value={duration} onChange={(e) => setDuration(e.target.value.trim())} />
        </Field>
        <Field id="schedule-capacity" label={t('classTypes.capacity')} error={fieldError(errors.capacity)}>
          <Input id="schedule-capacity" inputMode="numeric" value={capacity} onChange={(e) => setCapacity(e.target.value.trim())} />
        </Field>
        <Field id="schedule-minimum" label={t('classTypes.minimum')} optional error={fieldError(errors.minimum)}>
          <Input id="schedule-minimum" inputMode="numeric" value={minimum} onChange={(e) => setMinimum(e.target.value.trim())} />
        </Field>
      </div>
      <div className="grid gap-4 sm:grid-cols-2">
        <Field id="schedule-from" label={t('schedule.firstDay')}>
          <Input id="schedule-from" type="date" value={validFrom} onChange={(e) => setValidFrom(e.target.value)} />
        </Field>
        <Field id="schedule-until" label={t('schedule.lastDay')} optional error={fieldError(errors.until)}>
          <Input id="schedule-until" type="date" value={validUntil} onChange={(e) => setValidUntil(e.target.value)} />
        </Field>
      </div>
      <p className="text-xs text-muted-foreground">{t(schedule ? 'schedule.editHint' : 'schedule.createHint')}</p>
      {save.isError && <ErrorMessage error={save.error} />}
      {clashAt && <p className="text-sm text-danger-text">{t('schedule.clashAt', { when: formatDateTime(clashAt, language, location.timeZone) })}</p>}
      <div className="flex gap-2">
        <Button type="submit" disabled={save.isPending}>
          {schedule ? t('common.save') : t('schedule.newSchedule')}
        </Button>
        <Button type="button" variant="ghost" onClick={onDone}>
          {t('common.cancel')}
        </Button>
      </div>
    </form>
  );
}
