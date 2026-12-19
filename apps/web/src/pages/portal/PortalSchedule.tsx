import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  bookAppointment,
  bookClass,
  bookFacility,
  cancelAppointment,
  cancelBooking,
  cancelFacilityBooking,
  joinWaitlist,
  leaveWaitlist,
  previewAppointmentSeries,
  requestAppointmentSeries,
  useGetAppointmentServices,
  useGetClassSessions,
  useGetClassTypes,
  useGetFacilities,
  useGetFacilitySlots,
  useGetMyAppointments,
  useGetMyBookings,
  useGetMyFacilityBookings,
  useGetMyWaitlist,
  useGetProviderSlots,
  useGetServiceProviders,
  type ClassSessionResponse,
} from '@liftarena/shared/api';
import { formatDate, formatTime, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Field, Select } from '@/components/form';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { addDays, todayIn } from '@/pages/dashboard/schedule/time';
import { usePortalGym } from '@/portal/usePortalGym';
import { dayOf, Section, useGymZone, when } from './common';

type Tab = 'classes' | 'appointments' | 'facilities';
const DAYS = 7;

/** Every schedule query of the member: refreshed together after anything is booked or cancelled. */
const refreshAll = (client: ReturnType<typeof useQueryClient>) =>
  void client.invalidateQueries({ predicate: (q) => /\/(class-sessions|me\/|bookings|waitlist|appointments|facilit|slots)/.test(String(q.queryKey[0])) });

/** One Idempotency-Key per open page: a double click books once (#123). */
const newKey = () => crypto.randomUUID();

/**
 * Schedule (#208): classes, appointments and facilities, like the app's Schedule tab, in the gym's time zone. Booking
 * runs through the same endpoints as the app, so every rule (window, allowance, waitlist, cancel cutoff) applies.
 */
export default function PortalSchedule() {
  const { t } = useTranslation();
  const [tab, setTab] = useState<Tab>('classes');
  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h1 className="font-heading text-2xl font-bold">{t('portal.nav.schedule')}</h1>
        <div role="tablist" className="flex rounded-lg bg-muted p-1">
          {(['classes', 'appointments', 'facilities'] as const).map((value) => (
            <button
              key={value}
              type="button"
              role="tab"
              aria-selected={tab === value}
              onClick={() => setTab(value)}
              className={`rounded-md px-3 py-1.5 text-sm ${tab === value ? 'bg-surface font-semibold' : 'text-muted-foreground'}`}
            >
              {t(`mobile.schedule.segments.${value}`)}
            </button>
          ))}
        </div>
      </div>
      {tab === 'classes' && <Classes />}
      {tab === 'appointments' && <Appointments />}
      {tab === 'facilities' && <Facilities />}
      <MyBookings />
    </div>
  );
}

function Classes() {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const client = useQueryClient();
  const { gymId } = usePortalGym();
  const zone = useGymZone();
  const today = todayIn(zone);
  const [day, setDay] = useState(today);
  const [key, setKey] = useState(newKey);
  const on = { query: { enabled: Boolean(gymId) } };
  const sessions = useGetClassSessions(gymId, { from: `${addDays(today, -1)}T00:00:00Z`, to: `${addDays(today, DAYS + 1)}T00:00:00Z` }, on);
  const types = useGetClassTypes(gymId, undefined, on);
  const mine = useGetMyBookings(gymId, on);
  const waitlist = useGetMyWaitlist(gymId, on);
  const done = () => (setKey(newKey()), refreshAll(client));
  const book = useMutation({ mutationFn: (id: string) => bookClass(gymId, id, { headers: { 'Idempotency-Key': key } }), onSuccess: done });
  const cancel = useMutation({ mutationFn: (id: string) => cancelBooking(gymId, id), onSuccess: done });
  const join = useMutation({ mutationFn: (id: string) => joinWaitlist(gymId, id), onSuccess: done });
  const leave = useMutation({ mutationFn: (id: string) => leaveWaitlist(gymId, id), onSuccess: done });
  const bookingOf = (s: ClassSessionResponse) => mine.data?.find((b) => b.classSessionId === s.id && b.status === 'Booked');
  const placeOf = (s: ClassSessionResponse) => waitlist.data?.find((w) => w.classSessionId === s.id);
  const shown = (sessions.data ?? []).filter((s) => dayOf(s.startsAt, zone) === day).sort((a, b) => a.startsAt.localeCompare(b.startsAt));
  const typeName = (id: string) => types.data?.find((c) => c.id === id)?.name ?? '…';
  const weekday = (date: string) => new Intl.DateTimeFormat(language === 'mk' ? 'mk-MK' : 'en-GB', { weekday: 'short', day: 'numeric', timeZone: 'UTC' }).format(new Date(`${date}T00:00:00Z`));
  const error = book.error ?? cancel.error ?? join.error ?? leave.error;

  return (
    <div className="space-y-3">
      <div role="tablist" aria-label={t('portal.day')} className="flex flex-wrap gap-2">
        {Array.from({ length: DAYS }, (_, i) => addDays(today, i)).map((d) => (
          <Button key={d} role="tab" aria-selected={d === day} size="sm" variant={d === day ? 'default' : 'secondary'} onClick={() => setDay(d)}>
            {weekday(d)}
          </Button>
        ))}
      </div>
      {error && <ErrorMessage error={error} />}
      {sessions.isError && <ErrorMessage error={sessions.error} onRetry={() => void sessions.refetch()} />}
      {sessions.isSuccess && shown.length === 0 && <p className="text-muted-foreground">{t('mobile.schedule.noClasses')}</p>}
      <ul className="divide-y rounded-lg border bg-surface">
        {shown.map((s) => {
          const booking = bookingOf(s);
          const place = placeOf(s);
          const left = s.capacity - s.bookedCount;
          return (
            <li key={s.id} className="flex flex-wrap items-center gap-3 px-4 py-3">
              <span className="w-14 font-medium tabular-nums">{formatTime(s.startsAt, language, zone)}</span>
              <div className="min-w-0 flex-1">
                <p className={`font-semibold ${s.status === 'Cancelled' ? 'line-through' : ''}`}>{typeName(s.classTypeId)}</p>
                <p className="text-sm text-muted-foreground">
                  {s.status === 'Cancelled' ? t('mobile.schedule.cancelled') : left > 0 ? t('mobile.schedule.left', { count: left }) : t('mobile.schedule.full')}
                </p>
              </div>
              {s.status !== 'Cancelled' && booking && (
                <>
                  <Badge variant="success">{t('mobile.schedule.booked')}</Badge>
                  <Button size="sm" variant="ghost" disabled={cancel.isPending} onClick={() => cancel.mutate(booking.id)}>
                    {t('portal.cancel')}
                  </Button>
                </>
              )}
              {s.status !== 'Cancelled' && !booking && place && (
                <>
                  <Badge variant="info">{t('mobile.schedule.waitlistBadge', { position: place.position })}</Badge>
                  <Button size="sm" variant="ghost" disabled={leave.isPending} onClick={() => leave.mutate(place.id)}>
                    {t('portal.leaveWaitlist')}
                  </Button>
                </>
              )}
              {s.status === 'Scheduled' && !booking && !place && (left > 0 ? (
                <Button size="sm" disabled={book.isPending} onClick={() => book.mutate(s.id)}>
                  {t('portal.book')}
                </Button>
              ) : (
                <Button size="sm" variant="secondary" disabled={join.isPending} onClick={() => join.mutate(s.id)}>
                  {t('portal.joinWaitlist')}
                </Button>
              ))}
            </li>
          );
        })}
      </ul>
    </div>
  );
}

function Appointments() {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const client = useQueryClient();
  const { gymId } = usePortalGym();
  const zone = useGymZone();
  const today = todayIn(zone);
  const services = useGetAppointmentServices(gymId, { query: { enabled: Boolean(gymId) } });
  const [serviceId, setServiceId] = useState('');
  const [providerId, setProviderId] = useState('');
  const [day, setDay] = useState(addDays(today, 1));
  const [key, setKey] = useState(newKey);
  const service = serviceId || services.data?.[0]?.serviceId || '';
  const providers = useGetServiceProviders(gymId, service, { query: { enabled: Boolean(gymId && service) } });
  const provider = providerId || providers.data?.[0]?.gymUserId || '';
  const slots = useGetProviderSlots(gymId, provider, { serviceId: service, from: day, to: day }, { query: { enabled: Boolean(provider) } });
  const approval = services.data?.find((s) => s.serviceId === service)?.requiresApproval ?? false;
  const [picked, setPicked] = useState<string | null>(null);
  const book = useMutation({
    mutationFn: (startsAt: string) => bookAppointment(gymId, { serviceId: service, providerGymUserId: provider, startsAt, notes: null }, { headers: { 'Idempotency-Key': key } }),
    onSuccess: () => (setKey(newKey()), setPicked(null), refreshAll(client)),
  });

  if (services.isSuccess && services.data.length === 0) {
    return <p className="text-muted-foreground">{t('portal.noAppointmentServices')}</p>;
  }

  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-end gap-3">
        <Field id="portal-service" label={t('portal.service')}>
          <Select id="portal-service" value={service} onChange={(e) => (setServiceId(e.target.value), setProviderId(''))}>
            {(services.data ?? []).map((s) => (
              <option key={s.serviceId} value={s.serviceId}>
                {s.name}
              </option>
            ))}
          </Select>
        </Field>
        <Field id="portal-provider" label={t('portal.provider')}>
          <Select id="portal-provider" value={provider} onChange={(e) => setProviderId(e.target.value)}>
            {(providers.data ?? []).map((p) => (
              <option key={p.gymUserId} value={p.gymUserId}>
                {p.firstName} {p.lastName}
              </option>
            ))}
          </Select>
        </Field>
        <Field id="portal-day" label={t('portal.day')}>
          <input id="portal-day" type="date" min={today} value={day} onChange={(e) => e.target.value && setDay(e.target.value)} className="h-9 rounded-md border border-input bg-transparent px-3 text-sm" />
        </Field>
      </div>
      {approval && <p className="text-sm text-muted-foreground">{t('portal.needsApproval')}</p>}
      {book.isError && <ErrorMessage error={book.error} />}
      {book.isSuccess && <p className="text-sm font-medium text-success-text">{t(approval ? 'portal.requested' : 'portal.bookedAppointment')}</p>}
      {slots.isSuccess && slots.data.length === 0 && <p className="text-muted-foreground">{t('portal.noSlots')}</p>}
      <div className="flex flex-wrap gap-2">
        {(slots.data ?? []).map((slot) => (
          <Button key={slot.startsAt} aria-pressed={picked === slot.startsAt} variant={picked === slot.startsAt ? 'default' : 'secondary'} size="sm" onClick={() => setPicked(slot.startsAt)}>
            {formatTime(slot.startsAt, language, zone)}
          </Button>
        ))}
      </div>
      {picked && (
        <div className="space-y-3 rounded-lg border p-4">
          <p className="font-medium">{when(picked, language, zone)}</p>
          <Button disabled={book.isPending} onClick={() => book.mutate(picked)}>
            {t(approval ? 'portal.requestOnce' : 'portal.bookOnce')}
          </Button>
          <WeeklySeries key={picked} serviceId={service} providerId={provider} startsAt={picked} approval={approval} onDone={() => (setPicked(null), refreshAll(client))} />
        </div>
      )}
    </div>
  );
}

/**
 * "Repeat every week" (#188) on the web: the API previews the dates at the same local time (taken weeks are skipped)
 * and how many uses the plan has left; one request books them all, and the provider approves the series once.
 */
function WeeklySeries({ serviceId, providerId, startsAt, approval, onDone }: { serviceId: string; providerId: string; startsAt: string; approval: boolean; onDone: () => void }) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const { gymId } = usePortalGym();
  const zone = useGymZone();
  const [weeks, setWeeks] = useState(4);
  const [open, setOpen] = useState(false);
  const [key] = useState(newKey);
  const preview = useQuery({
    queryKey: ['portal-series-preview', gymId, serviceId, providerId, startsAt, weeks],
    queryFn: () => previewAppointmentSeries(gymId, { serviceId, providerGymUserId: providerId, startsAt, weeks }),
    enabled: open,
  });
  const free = (preview.data?.dates ?? []).filter((d) => d.free).map((d) => d.startsAt);
  const request = useMutation({
    mutationFn: () => requestAppointmentSeries(gymId, { serviceId, providerGymUserId: providerId, dates: free, notes: null }, { headers: { 'Idempotency-Key': `${key}-${weeks}` } }),
    onSuccess: onDone,
  });

  if (!open) {
    return (
      <Button variant="secondary" onClick={() => setOpen(true)}>
        {t('mobile.series.title')}
      </Button>
    );
  }

  const remaining = preview.data?.remaining;
  return (
    <div className="space-y-2 border-t pt-3">
      <Field id="portal-weeks" label={t('portal.weeks')}>
        <Input id="portal-weeks" type="number" min={2} max={12} value={weeks} onChange={(e) => setWeeks(Math.max(2, Math.min(12, Number(e.target.value) || 2)))} className="w-24" />
      </Field>
      {preview.isError && <ErrorMessage error={preview.error} />}
      <ul className="text-sm">
        {(preview.data?.dates ?? []).map((d) => (
          <li key={d.startsAt} className={d.free ? '' : 'text-muted-foreground line-through'}>
            {when(d.startsAt, language, zone)}
            {d.free ? '' : ` · ${t('mobile.series.taken')}`}
          </li>
        ))}
      </ul>
      {remaining != null && remaining < free.length && <p className="text-sm text-warning-text">{t('mobile.series.notCovered', { left: remaining, count: free.length })}</p>}
      {request.isError && <ErrorMessage error={request.error} />}
      <Button disabled={free.length === 0 || request.isPending} onClick={() => request.mutate()}>
        {t(approval ? 'mobile.series.request' : 'mobile.series.book', { count: free.length })}
      </Button>
    </div>
  );
}

function Facilities() {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const client = useQueryClient();
  const { gymId } = usePortalGym();
  const zone = useGymZone();
  const today = todayIn(zone);
  const facilities = useGetFacilities(gymId, { query: { enabled: Boolean(gymId) } });
  const bookable = (facilities.data ?? []).filter((f) => f.requiresBooking);
  const [spaceId, setSpaceId] = useState('');
  const [day, setDay] = useState(today);
  const space = spaceId || bookable[0]?.spaceId || '';
  const slots = useGetFacilitySlots(gymId, space, { date: day }, { query: { enabled: Boolean(space) } });
  const book = useMutation({ mutationFn: (startsAt: string) => bookFacility(gymId, space, { startsAt }), onSuccess: () => refreshAll(client) });
  const [now] = useState(() => Date.now());

  if (facilities.isSuccess && bookable.length === 0) {
    return <p className="text-muted-foreground">{t('portal.noFacilities')}</p>;
  }

  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-end gap-3">
        <Field id="portal-facility" label={t('portal.facility')}>
          <Select id="portal-facility" value={space} onChange={(e) => setSpaceId(e.target.value)}>
            {bookable.map((f) => (
              <option key={f.spaceId} value={f.spaceId}>
                {f.name}
              </option>
            ))}
          </Select>
        </Field>
        <Field id="portal-facility-day" label={t('portal.day')}>
          <input id="portal-facility-day" type="date" min={today} value={day} onChange={(e) => e.target.value && setDay(e.target.value)} className="h-9 rounded-md border border-input bg-transparent px-3 text-sm" />
        </Field>
      </div>
      {book.isError && <ErrorMessage error={book.error} />}
      <div className="flex flex-wrap gap-2">
        {(slots.data ?? []).map((slot) => (
          <Button
            key={slot.startsAt}
            size="sm"
            variant={slot.bookedByMe ? 'default' : 'secondary'}
            disabled={book.isPending || slot.bookedByMe || slot.booked >= slot.capacity || Date.parse(slot.startsAt) < now}
            onClick={() => book.mutate(slot.startsAt)}
          >
            {formatTime(slot.startsAt, language, zone)} · {slot.bookedByMe ? t('mobile.schedule.booked') : t('portal.placesLeft', { count: slot.capacity - slot.booked })}
          </Button>
        ))}
      </div>
    </div>
  );
}

/** What's booked from now on: classes, appointments and facility slots, each cancellable. */
function MyBookings() {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const client = useQueryClient();
  const { gymId } = usePortalGym();
  const zone = useGymZone();
  const on = { query: { enabled: Boolean(gymId) } };
  const classes = useGetMyBookings(gymId, on);
  const appointments = useGetMyAppointments(gymId, on);
  const facilities = useGetMyFacilityBookings(gymId, on);
  const done = () => refreshAll(client);
  const cancelClass = useMutation({ mutationFn: (id: string) => cancelBooking(gymId, id), onSuccess: done });
  const cancelVisit = useMutation({ mutationFn: (id: string) => cancelAppointment(gymId, id, { reason: null }), onSuccess: done });
  const cancelSlot = useMutation({ mutationFn: (id: string) => cancelFacilityBooking(gymId, id), onSuccess: done });
  const [now] = useState(() => Date.now());
  const rows = [
    ...(classes.data ?? []).filter((b) => b.status === 'Booked' && Date.parse(b.startsAt) > now).map((b) => ({ id: b.id, at: b.startsAt, title: b.className, free: b.cancelsFreeUntil, cancel: () => cancelClass.mutate(b.id), state: null as string | null })),
    ...(appointments.data ?? []).filter((a) => (a.status === 'Confirmed' || a.status === 'Requested') && Date.parse(a.startsAt) > now).map((a) => ({
      id: a.id, at: a.startsAt, title: `${a.serviceName} · ${a.otherFirstName} ${a.otherLastName}`, free: a.cancelsFreeUntil, cancel: () => cancelVisit.mutate(a.id), state: a.status === 'Requested' ? t('portal.waitingApproval') : null,
    })),
    ...(facilities.data ?? []).filter((f) => f.status === 'Booked' && Date.parse(f.startsAt) > now).map((f) => ({ id: f.id, at: f.startsAt, title: f.spaceName, free: f.cancelsFreeUntil, cancel: () => cancelSlot.mutate(f.id), state: null })),
  ].sort((a, b) => a.at.localeCompare(b.at));
  const error = cancelClass.error ?? cancelVisit.error ?? cancelSlot.error;

  return (
    <Section title={t('mobile.schedule.myBookings')}>
      {error && <ErrorMessage error={error} />}
      {rows.length === 0 && <p className="text-muted-foreground">{t('portal.nothingBooked')}</p>}
      {rows.map((r) => (
        <div key={r.id} className="flex flex-wrap items-center justify-between gap-2 border-t pt-2 text-sm first:border-t-0 first:pt-0">
          <div>
            <p className="font-medium">{r.title}</p>
            <p className="text-muted-foreground">
              {when(r.at, language, zone)}
              {r.state ? ` · ${r.state}` : ''}
            </p>
          </div>
          <div className="flex items-center gap-2">
            <span className="text-xs text-muted-foreground">
              {Date.parse(r.free) > now ? t('portal.freeUntil', { date: formatDate(dayOf(r.free, zone), language), time: formatTime(r.free, language, zone) }) : t('portal.lateCancel')}
            </span>
            <Button size="sm" variant="ghost" onClick={r.cancel}>
              {t('portal.cancel')}
            </Button>
          </div>
        </div>
      ))}
    </Section>
  );
}
