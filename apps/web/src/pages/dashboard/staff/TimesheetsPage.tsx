import { useMutation, useQueryClient } from '@tanstack/react-query';
import { ArrowLeft, Download, TriangleAlert } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import {
  correctTimeClockEntry,
  getGetTimeClockEntriesQueryKey,
  getGetTimesheetQueryKey,
  getTimesheet,
  useGetLocations,
  useGetTimeClockEntries,
  useGetTimesheet,
  type TimeClockEntryResponse,
} from '@liftarena/shared/api';
import { formatDateTime, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Field, Select } from '@/components/form';
import { Skeleton } from '@/components/Skeleton';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { useGymAccess } from '@/gym/useGymAccess';

/** yyyy-MM-dd of a Date in the browser's time zone (the desk computer stands in the gym). */
const day = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;

/** Local "yyyy-MM-ddTHH:mm" for a datetime-local input, and back to an instant. */
const toInput = (iso: string) => {
  const d = new Date(iso);
  return `${day(d)}T${String(d.getHours()).padStart(2, '0')}:${String(d.getMinutes()).padStart(2, '0')}`;
};

/**
 * Staff → Timesheets (#131): hours per staff member for a period with the classes and appointments they delivered, as
 * a table or a CSV file; below, every entry of the period, those left open past their day flagged, each correctable
 * with a reason (the scanned times are kept). Owners and Managers; Managers see their own locations.
 */
export default function TimesheetsPage() {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const access = useGymAccess();
  const gymId = access.gym?.gymId ?? '';
  const canManage = access.can('TimeClock.Manage');
  const [range, setRange] = useState(() => {
    const today = new Date();
    const monday = new Date(today);
    monday.setDate(today.getDate() - ((today.getDay() + 6) % 7));
    const sunday = new Date(monday);
    sunday.setDate(monday.getDate() + 6);
    return { from: day(monday), to: day(sunday) };
  });
  const [locationId, setLocationId] = useState('');
  const params = { ...range, ...(locationId ? { locationId } : {}) };
  const locations = useGetLocations(gymId, { query: { enabled: Boolean(gymId) && canManage } });
  const sheet = useGetTimesheet(gymId, params, { query: { enabled: Boolean(gymId) && canManage } });
  const entries = useGetTimeClockEntries(gymId, range, { query: { enabled: Boolean(gymId) && canManage } });
  const shown = (entries.data ?? []).filter((e) => !locationId || e.locationId === locationId);
  const review = shown.filter((e) => e.needsReview);
  const download = useMutation({
    mutationFn: async () => (await getTimesheet(gymId, { ...params, format: 'csv' })) as unknown as Blob,
    meta: { handlesErrors: true },
    onSuccess: (file) => {
      const link = document.createElement('a');
      link.href = URL.createObjectURL(file);
      link.download = `timesheet-${range.from}-${range.to}.csv`;
      link.click();
      URL.revokeObjectURL(link.href);
    },
  });
  const locationName = (id: string) => locations.data?.find((l) => l.id === id)?.name ?? '';

  return (
    <div className="mx-auto max-w-5xl space-y-6">
      <Link to="/dashboard/staff" className="inline-flex items-center gap-1 text-sm text-muted-foreground hover:text-foreground">
        <ArrowLeft aria-hidden className="size-4" />
        {t('staff.title')}
      </Link>
      <div className="space-y-1">
        <h1 className="font-heading text-2xl font-bold">{t('timesheets.title')}</h1>
        <p className="text-muted-foreground">{t('timesheets.hint')}</p>
      </div>
      {access.gym && !access.isPending && !canManage && <p className="text-muted-foreground">{t('settings.notAllowed')}</p>}
      {canManage && (
        <>
          <div className="flex flex-wrap items-end gap-4">
            <Field id="ts-from" label={t('timesheets.from')}>
              <Input id="ts-from" type="date" value={range.from} onChange={(e) => e.target.value && setRange({ ...range, from: e.target.value })} className="w-44" />
            </Field>
            <Field id="ts-to" label={t('timesheets.to')}>
              <Input id="ts-to" type="date" value={range.to} onChange={(e) => e.target.value && setRange({ ...range, to: e.target.value })} className="w-44" />
            </Field>
            {(locations.data?.length ?? 0) > 1 && (
              <Field id="ts-location" label={t('spaces.location')}>
                <Select id="ts-location" value={locationId} onChange={(e) => setLocationId(e.target.value)}>
                  <option value="">{t('timesheets.allLocations')}</option>
                  {locations.data!.map((l) => (
                    <option key={l.id} value={l.id}>
                      {l.name}
                    </option>
                  ))}
                </Select>
              </Field>
            )}
            <Button variant="outline" disabled={download.isPending} onClick={() => download.mutate()}>
              <Download aria-hidden />
              {t('timesheets.csv')}
            </Button>
          </div>
          {download.isError && <ErrorMessage error={download.error} />}

          <Card>
            <CardContent className="pt-6">
              {sheet.isPending && <Skeleton className="h-24 w-full" />}
              {sheet.isError && <ErrorMessage error={sheet.error} onRetry={() => void sheet.refetch()} />}
              {sheet.isSuccess && sheet.data.length === 0 && <p className="text-sm text-muted-foreground">{t('timesheets.empty')}</p>}
              {sheet.isSuccess && sheet.data.length > 0 && (
                <table className="w-full text-sm">
                  <thead className="text-left text-muted-foreground">
                    <tr>
                      <th className="py-2 font-medium">{t('timesheets.staff')}</th>
                      <th className="py-2 text-right font-medium">{t('timesheets.hours')}</th>
                      <th className="py-2 text-right font-medium">{t('timesheets.classes')}</th>
                      <th className="py-2 text-right font-medium">{t('timesheets.appointments')}</th>
                    </tr>
                  </thead>
                  <tbody className="divide-y">
                    {sheet.data.map((r) => (
                      <tr key={r.gymUserId}>
                        <td className="py-2">
                          {`${r.firstName} ${r.lastName}`.trim()}
                          {r.openEntries > 0 && (
                            <Badge variant="warning" className="ml-2">
                              {t('timesheets.open', { count: r.openEntries })}
                            </Badge>
                          )}
                        </td>
                        <td className="py-2 text-right tabular-nums">{new Intl.NumberFormat(language === 'mk' ? 'mk-MK' : 'en-GB', { maximumFractionDigits: 2 }).format(r.hours)}</td>
                        <td className="py-2 text-right tabular-nums">{r.classes}</td>
                        <td className="py-2 text-right tabular-nums">{r.appointments}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              )}
            </CardContent>
          </Card>

          <Card>
            <CardHeader className="space-y-1">
              <CardTitle>
                <h2 className="text-lg font-semibold">{t('timesheets.entries')}</h2>
              </CardTitle>
              {review.length > 0 && (
                <p role="alert" className="flex items-center gap-2 text-sm text-warning-text">
                  <TriangleAlert aria-hidden className="size-4" />
                  {t('timesheets.reviewCount', { count: review.length })}
                </p>
              )}
            </CardHeader>
            <CardContent>
              {entries.isError && <ErrorMessage error={entries.error} onRetry={() => void entries.refetch()} />}
              <ul className="divide-y">
                {shown.map((e) => (
                  <EntryRow key={e.id} gymId={gymId} entry={e} location={locationName(e.locationId)} invalidate={[getGetTimeClockEntriesQueryKey(gymId, range), getGetTimesheetQueryKey(gymId, params)]} />
                ))}
              </ul>
            </CardContent>
          </Card>
        </>
      )}
    </div>
  );
}

/** One entry with its correction form (a reason is required; the API keeps the scanned times). */
function EntryRow({ gymId, entry: e, location, invalidate }: { gymId: string; entry: TimeClockEntryResponse; location: string; invalidate: readonly (readonly unknown[])[] }) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const queryClient = useQueryClient();
  const [editing, setEditing] = useState(false);
  const [clockIn, setClockIn] = useState(toInput(e.clockInAt));
  const [clockOut, setClockOut] = useState(e.clockOutAt ? toInput(e.clockOutAt) : '');
  const [reason, setReason] = useState('');
  const save = useMutation({
    mutationFn: () =>
      correctTimeClockEntry(gymId, e.id, {
        clockInAt: new Date(clockIn).toISOString(),
        clockOutAt: clockOut ? new Date(clockOut).toISOString() : null,
        reason: reason.trim(),
      }),
    meta: { handlesErrors: true },
    onSuccess: () => {
      invalidate.forEach((queryKey) => void queryClient.invalidateQueries({ queryKey }));
      setEditing(false);
    },
  });
  const name = `${e.firstName} ${e.lastName}`.trim();
  const zone = Intl.DateTimeFormat().resolvedOptions().timeZone;

  return (
    <li className="space-y-2 py-3">
      <div className="flex flex-wrap items-center gap-3 text-sm">
        <span className="min-w-40 font-medium">{name}</span>
        <span className="flex-1">
          {formatDateTime(e.clockInAt, language, zone)} – {e.clockOutAt ? formatDateTime(e.clockOutAt, language, zone) : t('timesheets.stillOpen')}
          {location ? ` · ${location}` : ''}
        </span>
        {e.needsReview && <Badge variant="warning">{t('timesheets.needsReview')}</Badge>}
        {e.editReason && <span className="text-muted-foreground">{t('timesheets.edited', { reason: e.editReason })}</span>}
        {!editing && (
          <Button size="sm" variant="outline" onClick={() => setEditing(true)}>
            {t('timesheets.correct')}
            <span className="sr-only">: {name}</span>
          </Button>
        )}
      </div>
      {editing && (
        <form
          className="grid items-end gap-3 sm:grid-cols-[12rem_12rem_1fr_auto_auto]"
          onSubmit={(ev) => {
            ev.preventDefault();
            if (reason.trim()) save.mutate();
          }}
        >
          <Field id={`in-${e.id}`} label={t('timesheets.clockIn')}>
            <Input id={`in-${e.id}`} type="datetime-local" value={clockIn} onChange={(ev) => setClockIn(ev.target.value)} />
          </Field>
          <Field id={`out-${e.id}`} label={t('timesheets.clockOut')}>
            <Input id={`out-${e.id}`} type="datetime-local" value={clockOut} onChange={(ev) => setClockOut(ev.target.value)} />
          </Field>
          <Field id={`reason-${e.id}`} label={t('desk.lifecycle.reason')}>
            <Input id={`reason-${e.id}`} value={reason} maxLength={500} onChange={(ev) => setReason(ev.target.value)} />
          </Field>
          <Button size="sm" type="submit" disabled={!reason.trim() || !clockIn || save.isPending}>
            {t('common.save')}
          </Button>
          <Button size="sm" type="button" variant="ghost" onClick={() => setEditing(false)}>
            {t('common.cancel')}
          </Button>
          {save.isError && <ErrorMessage error={save.error} className="sm:col-span-5" />}
        </form>
      )}
    </li>
  );
}
