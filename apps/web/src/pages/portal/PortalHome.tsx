import { Users } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useGetMe, useGetMyAppointments, useGetMyBookings, useGetMyPlans, useGetMyWaiver, useGetMyWorkouts, useGetGymOccupancy } from '@liftarena/shared/api';
import { formatDate, type Language } from '@liftarena/shared/format';
import { Notice } from '@/components/form';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { usePortalGym } from '@/portal/usePortalGym';
import { Section, useGymZone, when } from './common';

/** Portal home (#208, mockup "Hi, Ana"): membership, people in the gym now, what's coming up, the last workout. */
export default function PortalHome() {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const { gym, gymId } = usePortalGym();
  const on = { query: { enabled: Boolean(gymId) } };
  const me = useGetMe();
  const zone = useGymZone();
  const plans = useGetMyPlans(gymId, on);
  const occupancy = useGetGymOccupancy(gymId, on);
  const waiver = useGetMyWaiver(gymId, on);
  const bookings = useGetMyBookings(gymId, on);
  const appointments = useGetMyAppointments(gymId, on);
  const workouts = useGetMyWorkouts({ limit: 1 });
  const [now] = useState(() => Date.now()); // read once on mount (render must stay pure)
  const upcoming = [
    ...(bookings.data ?? []).filter((b) => b.status === 'Booked' && Date.parse(b.startsAt) > now).map((b) => ({ id: b.id, at: b.startsAt, title: b.className })),
    ...(appointments.data ?? []).filter((a) => (a.status === 'Confirmed' || a.status === 'Requested') && Date.parse(a.startsAt) > now).map((a) => ({ id: a.id, at: a.startsAt, title: a.serviceName })),
  ].sort((a, b) => a.at.localeCompare(b.at)).slice(0, 4);
  const running = (plans.data ?? []).filter((p) => p.status !== 'Expired' && p.status !== 'Cancelled');
  const last = workouts.data?.items[0];

  return (
    <div className="space-y-4">
      <h1 className="font-heading text-2xl font-bold">{me.data ? t('portal.hi', { name: me.data.firstName }) : t('portal.nav.home')}</h1>
      {waiver.data?.needsSignature && gym && (
        <Notice icon={null}>
          {t('portal.waiverNeeded')}{' '}
          <Link className="font-medium underline" to={`/g/${gym.slug}/waiver`}>
            {t('portal.signWaiver')}
          </Link>
        </Notice>
      )}
      <div className="grid gap-4 md:grid-cols-2">
        <Section title={t('mobile.membership.title')} action={<Button size="sm" variant="secondary" asChild><Link to="/me/membership">{t('portal.manage')}</Link></Button>}>
          {plans.isSuccess && running.length === 0 && <p className="text-muted-foreground">{t('portal.noMembership')}</p>}
          {running.map((p) => (
            <div key={p.id} className="flex items-center justify-between gap-2">
              <div>
                <p className="font-semibold">{p.planName}</p>
                <p className="text-sm text-muted-foreground">{t('portal.until', { date: formatDate(p.currentPeriodEnd.slice(0, 10), language) })}</p>
              </div>
              {p.status !== 'Active' && <Badge variant={p.status === 'PastDue' ? 'danger' : 'info'}>{t(`portal.status.${p.status}`)}</Badge>}
            </div>
          ))}
        </Section>
        {occupancy.data?.shown !== false && occupancy.data && (
          <Section title={t('portal.liveNow')}>
            <p className="flex items-baseline gap-2">
              <Users aria-hidden className="size-5 text-muted-foreground" />
              <span className="text-3xl font-bold">~{occupancy.data.locations.reduce((sum, l) => sum + l.peopleIn, 0)}</span>
              <span className="text-muted-foreground">{t('portal.peopleIn')}</span>
            </p>
          </Section>
        )}
        <Section title={t('portal.comingUp')} action={<Button size="sm" variant="secondary" asChild><Link to="/me/schedule">{t('portal.nav.schedule')}</Link></Button>}>
          {upcoming.length === 0 && <p className="text-muted-foreground">{t('portal.nothingBooked')}</p>}
          {upcoming.map((u) => (
            <div key={u.id} className="flex justify-between gap-2 text-sm">
              <span className="font-medium">{u.title}</span>
              <span className="text-muted-foreground">{when(u.at, language, zone)}</span>
            </div>
          ))}
        </Section>
        <Section title={t('portal.lastWorkout')} action={<Button size="sm" variant="secondary" asChild><Link to="/me/workouts">{t('portal.nav.workouts')}</Link></Button>}>
          {last ? (
            <p className="text-sm">
              <span className="font-medium">{formatDate(last.date, language)}</span>{' '}
              <span className="text-muted-foreground">· {[last.exerciseNames.join(', '), t('mobile.workouts.sets', { count: last.setCount })].filter(Boolean).join(' · ')}</span>
            </p>
          ) : (
            <p className="text-muted-foreground">{t('portal.noWorkouts')}</p>
          )}
        </Section>
      </div>
    </div>
  );
}
