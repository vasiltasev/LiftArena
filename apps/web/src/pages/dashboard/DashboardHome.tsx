import { ArrowRight } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Link, Navigate } from 'react-router';
import { useGetAnalyticsOverview, useGetMe } from '@liftarena/shared/api';
import { formatMoney, type Language } from '@liftarena/shared/format';
import { useGymAccess } from '@/gym/useGymAccess';
import { Card, CardContent } from '@/components/ui/card';
import { Skeleton } from '@/components/Skeleton';
import { SetupChecklist } from './SetupChecklist';

const daysAgo = (n: number) => {
  const d = new Date();
  d.setDate(d.getDate() - n);
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
};

/**
 * Dashboard home (design/mockups: "Good morning, Ana"): a greeting, the setup checklist while the gym is new, and for
 * people who may see analytics the key numbers of the last 30 days from the analytics read model (#189), never live
 * tables. Replaces the early placeholder with its colour badges (code review item 17).
 */
export default function DashboardHome() {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const access = useGymAccess();
  const me = useGetMe();
  const gymId = access.gym?.gymId ?? '';
  const canSeeNumbers = access.can('Analytics.Read');
  const overview = useGetAnalyticsOverview(gymId, { from: daysAgo(29), to: daysAgo(0) }, { query: { enabled: Boolean(gymId) && canSeeNumbers } });

  // Front desk staff land on the Front desk page (design/screens.md); people who also manage keep the home page.
  if (!access.isPending && access.can('CheckIns.Scan') && !access.can('Settings.Manage')) {
    return <Navigate to="/dashboard/front-desk" replace />;
  }

  const hour = new Date().getHours();
  const greeting = t(hour < 12 ? 'dashboard.morning' : hour < 18 ? 'dashboard.afternoon' : 'dashboard.evening', { name: me.data?.firstName ?? '' });
  const k = overview.data?.kpis;
  const cards: [string, string][] = k
    ? [
        [t('analytics.kpis.activeMembers'), String(k.activeMembers)],
        [t('analytics.kpis.checkIns'), String(k.checkIns)],
        [t('analytics.kpis.revenue'), formatMoney(k.revenue, language)],
        [t('analytics.kpis.mrr'), formatMoney(k.mrr, language)],
      ]
    : [];

  return (
    <div className="space-y-6">
      <h1 className="font-heading text-2xl font-bold">{me.data ? greeting.trim() : t('dashboard.title')}</h1>
      <SetupChecklist />
      {canSeeNumbers && (
        <section aria-labelledby="home-numbers" className="space-y-3">
          <div className="flex items-baseline justify-between gap-3">
            <h2 id="home-numbers" className="text-lg font-semibold">
              {t('dashboard.last30Days')}
            </h2>
            <Link to="/dashboard/analytics" className="inline-flex items-center gap-1 text-sm font-medium text-primary hover:underline">
              {t('dashboard.seeAnalytics')}
              <ArrowRight aria-hidden className="size-4" />
            </Link>
          </div>
          <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
            {overview.isPending &&
              [0, 1, 2, 3].map((i) => (
                <Card key={i}>
                  <CardContent className="space-y-2 pt-6">
                    <Skeleton className="h-4 w-24" />
                    <Skeleton className="h-8 w-20" />
                  </CardContent>
                </Card>
              ))}
            {cards.map(([label, value]) => (
              <Card key={label}>
                <CardContent className="pt-6">
                  <p className="text-sm text-muted-foreground">{label}</p>
                  <p className="text-3xl font-bold tabular-nums">{value}</p>
                </CardContent>
              </Card>
            ))}
          </div>
          <p className="text-xs text-muted-foreground">{t('dashboard.numbersHourly')}</p>
        </section>
      )}
    </div>
  );
}
