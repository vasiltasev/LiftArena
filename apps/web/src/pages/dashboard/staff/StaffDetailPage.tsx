import { useMutation, useQueryClient } from '@tanstack/react-query';
import { ArrowLeft, Plus, Trash2, X } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { toast } from 'sonner';
import {
  getGetStaffAvailabilityQueryKey,
  getGetStaffProfileQueryKey,
  getGetStaffServicesQueryKey,
  setStaffAvailability,
  setStaffProfile,
  setStaffServices,
  useGetLocations,
  useGetServices,
  useGetStaffAvailability,
  useGetStaffProfile,
  useGetStaffServices,
  type AvailabilityDto,
  type DayOfWeek,
  type LocationResponse,
  type StaffProfileResponse,
} from '@liftarena/shared/api';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Field, Select } from '@/components/form';
import { Skeleton } from '@/components/Skeleton';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { useGymAccess } from '@/gym/useGymAccess';
import { ProviderAppointments } from './ProviderAppointments';

/** Monday first, like the gym's week. */
const weekdays: DayOfWeek[] = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'];

/**
 * A staff member's details (#121, design/mockups p2 "Staff detail"): the public profile members see (bio, specialties,
 * bookable), the appointment services they offer, and their weekly hours per location. Owners and Managers edit
 * anyone's; the photo is the person's own account photo.
 */
export default function StaffDetailPage() {
  const { t } = useTranslation();
  const { gymUserId = '' } = useParams();
  const access = useGymAccess();
  const gymId = access.gym?.gymId ?? '';
  const profile = useGetStaffProfile(gymId, gymUserId, { query: { enabled: Boolean(gymId) } });
  const canEdit = access.can('Staff.EditProfile') || access.gymUserId === gymUserId;

  return (
    <div className="mx-auto max-w-5xl space-y-6">
      <Link to="/dashboard/staff" className="inline-flex items-center gap-1 text-sm text-muted-foreground hover:text-foreground">
        <ArrowLeft aria-hidden className="size-4" />
        {t('nav.staff')}
      </Link>
      {profile.isPending && <Skeleton className="h-40 w-full" />}
      {profile.isError && <ErrorMessage error={profile.error} onRetry={() => void profile.refetch()} />}
      {profile.data && (
        <>
          <Header profile={profile.data} />
          <div className="grid items-start gap-6 lg:grid-cols-2">
            <ProfileCard key={JSON.stringify([profile.data.bio, profile.data.specialties, profile.data.isBookable])} gymId={gymId} profile={profile.data} canEdit={canEdit} />
            <ServicesCard gymId={gymId} gymUserId={gymUserId} canEdit={canEdit} />
          </div>
          <AvailabilityCard gymId={gymId} profile={profile.data} canEdit={canEdit} />
          {(access.can('Bookings.Manage') || access.gymUserId === gymUserId) && (
            <ProviderAppointments gymId={gymId} gymUserId={gymUserId} isSelf={access.gymUserId === gymUserId} canCancel={access.can('Schedule.Manage')} />
          )}
        </>
      )}
    </div>
  );
}

function Header({ profile }: { profile: StaffProfileResponse }) {
  const { t } = useTranslation();
  const name = `${profile.firstName} ${profile.lastName}`.trim();
  return (
    <div className="flex items-center gap-4">
      {profile.photoUrl ? (
        <img src={profile.photoUrl} alt="" className="size-16 rounded-full object-cover" />
      ) : (
        <span aria-hidden className="flex size-16 items-center justify-center rounded-full bg-secondary text-xl font-semibold text-secondary-foreground">
          {(profile.firstName[0] ?? '') + (profile.lastName[0] ?? '')}
        </span>
      )}
      <div className="space-y-1">
        <h1 className="font-heading text-2xl font-bold">{name}</h1>
        <div className="flex flex-wrap gap-1">
          {profile.roles.filter((r) => r !== 'Member').map((role) => (
            <Badge key={role} variant="brand">
              {t(`account.roles.${role}`)}
            </Badge>
          ))}
        </div>
      </div>
    </div>
  );
}

function ProfileCard({ gymId, profile, canEdit }: { gymId: string; profile: StaffProfileResponse; canEdit: boolean }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const [bio, setBio] = useState(profile.bio ?? '');
  const [specialties, setSpecialties] = useState<string[]>(profile.specialties);
  const [next, setNext] = useState('');
  const [isBookable, setIsBookable] = useState(profile.isBookable);
  const add = () => {
    const value = next.trim();
    if (value && value.length <= 40 && specialties.length < 10 && !specialties.some((s) => s.toLowerCase() === value.toLowerCase())) {
      setSpecialties([...specialties, value]);
    }
    setNext('');
  };

  const save = useMutation({
    mutationFn: () => setStaffProfile(gymId, profile.gymUserId, { bio: bio || null, specialties, isBookable }),
    meta: { handlesErrors: true },
    onSuccess: (saved) => {
      queryClient.setQueryData(getGetStaffProfileQueryKey(gymId, profile.gymUserId), saved);
      toast.success(t('common.saved'));
    },
  });

  return (
    <Card>
      <CardHeader className="space-y-1">
        <CardTitle>
          <h2 className="text-lg font-semibold">{t('staffDetail.profile')}</h2>
        </CardTitle>
        <p className="text-sm text-muted-foreground">{t('staffDetail.profileHint')}</p>
      </CardHeader>
      <CardContent>
        <form
          className="space-y-4"
          onSubmit={(event) => {
            event.preventDefault();
            save.mutate();
          }}
        >
          <Field id="staff-bio" label={t('staffDetail.bio')} optional>
            <textarea
              id="staff-bio"
              rows={4}
              maxLength={1000}
              disabled={!canEdit}
              value={bio}
              onChange={(e) => setBio(e.target.value)}
              className="w-full rounded-md border border-input bg-transparent px-3 py-2 text-sm shadow-xs outline-none focus-visible:ring-2 focus-visible:ring-ring disabled:opacity-60"
            />
          </Field>
          <fieldset className="space-y-2">
            <legend className="text-sm font-medium">{t('staffDetail.specialties')}</legend>
            <ul className="flex flex-wrap gap-2">
              {specialties.map((s) => (
                <li key={s} className="flex items-center gap-1 rounded-full border px-3 py-1 text-sm">
                  {s}
                  {canEdit && (
                    <button type="button" className="text-muted-foreground hover:text-foreground" onClick={() => setSpecialties(specialties.filter((x) => x !== s))}>
                      <X aria-hidden className="size-3.5" />
                      <span className="sr-only">{t('staffDetail.removeSpecialty', { name: s })}</span>
                    </button>
                  )}
                </li>
              ))}
            </ul>
            {canEdit && specialties.length < 10 && (
              <div className="flex gap-2">
                <Input
                  aria-label={t('staffDetail.newSpecialty')}
                  placeholder={t('staffDetail.newSpecialty')}
                  maxLength={40}
                  className="max-w-xs"
                  value={next}
                  onChange={(e) => setNext(e.target.value)}
                  onKeyDown={(e) => {
                    if (e.key === 'Enter') {
                      e.preventDefault();
                      add();
                    }
                  }}
                />
                <Button type="button" variant="outline" onClick={add}>
                  <Plus aria-hidden />
                  {t('staffDetail.addSpecialty')}
                </Button>
              </div>
            )}
          </fieldset>
          <label className="flex items-start gap-2 text-sm">
            <input type="checkbox" className="mt-0.5 size-4 accent-primary" disabled={!canEdit} checked={isBookable} onChange={(e) => setIsBookable(e.target.checked)} />
            <span>
              <span className="font-medium">{t('staffDetail.bookable')}</span>
              <span className="block text-muted-foreground">{t('staffDetail.bookableHint')}</span>
            </span>
          </label>
          {save.isError && <ErrorMessage error={save.error} />}
          {canEdit && (
            <Button type="submit" disabled={save.isPending}>
              {t('common.save')}
            </Button>
          )}
        </form>
      </CardContent>
    </Card>
  );
}

function ServicesCard({ gymId, gymUserId, canEdit }: { gymId: string; gymUserId: string; canEdit: boolean }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const offered = useGetStaffServices(gymId, gymUserId, { query: { enabled: Boolean(gymId) } });
  const services = useGetServices(gymId, undefined, { query: { enabled: Boolean(gymId) } });
  const appointments = (services.data ?? []).filter((s) => s.kind === 'Appointment' && s.isActive);
  const save = useMutation({
    mutationFn: (serviceIds: string[]) => setStaffServices(gymId, gymUserId, { serviceIds }),
    meta: { handlesErrors: true },
    onSuccess: (saved) => queryClient.setQueryData(getGetStaffServicesQueryKey(gymId, gymUserId), saved),
  });
  const ids = (offered.data ?? []).map((s) => s.serviceId);

  return (
    <Card>
      <CardHeader className="space-y-1">
        <CardTitle>
          <h2 className="text-lg font-semibold">{t('staffDetail.services')}</h2>
        </CardTitle>
        <p className="text-sm text-muted-foreground">{t('staffDetail.servicesHint')}</p>
      </CardHeader>
      <CardContent className="space-y-3">
        {(offered.isPending || services.isPending) && <Skeleton className="h-20 w-full" />}
        {services.isSuccess && appointments.length === 0 && <p className="text-sm text-muted-foreground">{t('staffDetail.noAppointmentServices')}</p>}
        {offered.isSuccess && (
          <ul className="space-y-2">
            {appointments.map((s) => (
              <li key={s.id}>
                <label className="flex items-start gap-2 text-sm">
                  <input
                    type="checkbox"
                    className="mt-0.5 size-4 accent-primary"
                    disabled={!canEdit || save.isPending}
                    checked={ids.includes(s.id)}
                    onChange={(e) => save.mutate(e.target.checked ? [...ids, s.id] : ids.filter((id) => id !== s.id))}
                  />
                  <span>
                    <span className="font-medium">{s.name}</span>
                    <span className="block text-muted-foreground">
                      {t('catalog.minutes', { count: s.durationMinutes ?? 60 })} · {t(s.requiresApproval ? 'staffDetail.approvalFirst' : 'staffDetail.instant')}
                    </span>
                  </span>
                </label>
              </li>
            ))}
          </ul>
        )}
        {save.isError && <ErrorMessage error={save.error} />}
      </CardContent>
    </Card>
  );
}

type Row = AvailabilityDto & { key: string };
const byWeek = (a: AvailabilityDto, b: AvailabilityDto) =>
  weekdays.indexOf(a.dayOfWeek) - weekdays.indexOf(b.dayOfWeek) || a.startTimeLocal.localeCompare(b.startTimeLocal);

function AvailabilityCard({ gymId, profile, canEdit }: { gymId: string; profile: StaffProfileResponse; canEdit: boolean }) {
  const { t } = useTranslation();
  const availability = useGetStaffAvailability(gymId, profile.gymUserId, { query: { enabled: Boolean(gymId) } });
  const locations = useGetLocations(gymId, { query: { enabled: Boolean(gymId) } });
  // Where this person works: Owners everywhere, others at their assigned open locations.
  const workLocations = (locations.data ?? []).filter((l) => l.isActive && (profile.roles.includes('Owner') || profile.locationIds.includes(l.id)));

  return (
    <Card>
      <CardHeader className="space-y-1">
        <CardTitle>
          <h2 className="text-lg font-semibold">{t('staffDetail.availability')}</h2>
        </CardTitle>
        <p className="text-sm text-muted-foreground">{t('staffDetail.availabilityHint')}</p>
      </CardHeader>
      <CardContent>
        {(availability.isPending || locations.isPending) && <Skeleton className="h-32 w-full" />}
        {availability.isError && <ErrorMessage error={availability.error} onRetry={() => void availability.refetch()} />}
        {availability.isSuccess && locations.isSuccess && workLocations.length === 0 && (
          <p className="text-sm text-muted-foreground">{t('staffDetail.noWorkLocations')}</p>
        )}
        {availability.data && workLocations.length > 0 && (
          <AvailabilityEditor
            key={JSON.stringify(availability.data)}
            gymId={gymId}
            gymUserId={profile.gymUserId}
            saved={availability.data}
            locations={workLocations}
            canEdit={canEdit}
          />
        )}
      </CardContent>
    </Card>
  );
}

function AvailabilityEditor({
  gymId,
  gymUserId,
  saved,
  locations,
  canEdit,
}: {
  gymId: string;
  gymUserId: string;
  saved: AvailabilityDto[];
  locations: LocationResponse[];
  canEdit: boolean;
}) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const [rows, setRows] = useState<Row[]>(() => saved.map((a, i) => ({ ...a, key: String(i) })));
  const update = (key: string, change: Partial<AvailabilityDto>) => setRows(rows.map((r) => (r.key === key ? { ...r, ...change } : r)));
  const addRow = () =>
    setRows([...rows, { key: crypto.randomUUID(), locationId: locations[0]!.id, dayOfWeek: 'Monday', startTimeLocal: '09:00', endTimeLocal: '17:00' }]);
  const locationName = (id: string) => locations.find((l) => l.id === id)?.name ?? '…';

  const save = useMutation({
    mutationFn: () =>
      setStaffAvailability(gymId, gymUserId, {
        intervals: [...rows].sort(byWeek).map((row) => ({
          locationId: row.locationId,
          dayOfWeek: row.dayOfWeek,
          startTimeLocal: row.startTimeLocal,
          endTimeLocal: row.endTimeLocal,
          validFrom: row.validFrom || null,
          validUntil: row.validUntil || null,
        })),
      }),
    meta: { handlesErrors: true },
    onSuccess: (week) => {
      queryClient.setQueryData(getGetStaffAvailabilityQueryKey(gymId, gymUserId), week);
      toast.success(t('common.saved'));
    },
  });

  if (!canEdit) {
    return rows.length === 0 ? (
      <p className="text-sm text-muted-foreground">{t('staffDetail.noHours')}</p>
    ) : (
      <ul className="space-y-1 text-sm">
        {[...rows].sort(byWeek).map((r) => (
          <li key={r.key}>
            {t(`settings.days.${r.dayOfWeek}`)} {r.startTimeLocal}–{r.endTimeLocal} · {locationName(r.locationId)}
          </li>
        ))}
      </ul>
    );
  }

  return (
    <form
      className="space-y-4"
      onSubmit={(event) => {
        event.preventDefault();
        save.mutate();
      }}
    >
      {rows.length === 0 && <p className="text-sm text-muted-foreground">{t('staffDetail.noHours')}</p>}
      <ul className="space-y-3">
        {rows.map((row, index) => (
          <li key={row.key} className="grid items-end gap-2 rounded-lg border p-3 sm:grid-cols-[1fr_1fr_9rem_9rem_auto]">
            <Field id={`day-${row.key}`} label={t('staffDetail.day', { n: index + 1 })}>
              <Select id={`day-${row.key}`} value={row.dayOfWeek} onChange={(e) => update(row.key, { dayOfWeek: e.target.value as DayOfWeek })}>
                {weekdays.map((d) => (
                  <option key={d} value={d}>
                    {t(`settings.days.${d}`)}
                  </option>
                ))}
              </Select>
            </Field>
            <Field id={`loc-${row.key}`} label={t('spaces.location')}>
              <Select id={`loc-${row.key}`} value={row.locationId} onChange={(e) => update(row.key, { locationId: e.target.value })}>
                {locations.map((l) => (
                  <option key={l.id} value={l.id}>
                    {l.name}
                  </option>
                ))}
              </Select>
            </Field>
            <Field id={`from-${row.key}`} label={t('staffDetail.from')}>
              <Input id={`from-${row.key}`} type="time" value={row.startTimeLocal} onChange={(e) => update(row.key, { startTimeLocal: e.target.value })} />
            </Field>
            <Field id={`to-${row.key}`} label={t('staffDetail.to')}>
              <Input id={`to-${row.key}`} type="time" value={row.endTimeLocal} onChange={(e) => update(row.key, { endTimeLocal: e.target.value })} />
            </Field>
            <Button type="button" variant="ghost" size="sm" onClick={() => setRows(rows.filter((r) => r.key !== row.key))}>
              <Trash2 aria-hidden />
              <span className="sr-only">{t('staffDetail.removeHours', { n: index + 1 })}</span>
            </Button>
            {(row.validFrom || row.validUntil) && (
              <p className="text-xs text-muted-foreground sm:col-span-5">
                {t('staffDetail.dated', { from: row.validFrom ?? '…', until: row.validUntil ?? '…' })}
              </p>
            )}
          </li>
        ))}
      </ul>
      {save.isError && <ErrorMessage error={save.error} />}
      <div className="flex flex-wrap gap-2">
        <Button type="button" variant="outline" onClick={addRow}>
          <Plus aria-hidden />
          {t('staffDetail.addHours')}
        </Button>
        <Button type="submit" disabled={save.isPending}>
          {t('staffDetail.saveHours')}
        </Button>
      </div>
    </form>
  );
}
