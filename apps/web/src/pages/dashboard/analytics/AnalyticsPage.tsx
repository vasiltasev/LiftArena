import { Download, TrendingUp } from 'lucide-react';
import { useMutation } from '@tanstack/react-query';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Bar, BarChart, CartesianGrid, Line, LineChart, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts';
import {
  getAnalyticsOverview,
  useGetAnalyticsBreakdown,
  useGetAnalyticsHeatmap,
  useGetAnalyticsOverview,
  useGetLocations,
  type Money,
} from '@liftarena/shared/api';
import { formatDate, formatMoney, toMajorUnits, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Field, Select } from '@/components/form';
import { Skeleton } from '@/components/Skeleton';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { useGymAccess } from '@/gym/useGymAccess';

/** One fixed data colour for every chart (DESIGN.md, Phase 4): never the gym's brand, which may look like a warning. */
const DATA = 'var(--color-info)';
const MUTED = 'var(--color-text-secondary)';

const day = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
const daysAgo = (n: number) => {
  const d = new Date();
  d.setDate(d.getDate() - n);
  return day(d);
};

/**
 * Analytics (#190): KPI cards, MRR and revenue over time, the weekday × hour heatmap, revenue by training mode and
 * payment method, class fill per class type and trainer utilization; a period and a location. All from the read model
 * (#189). On the Starter plan: the KPI cards for the last 30 days and a note about the full analytics.
 */
export default function AnalyticsPage() {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const access = useGymAccess();
  const gymId = access.gym?.gymId ?? '';
  const allowed = access.can('Analytics.Read');
  const [days, setDays] = useState(30);
  const [locationId, setLocationId] = useState('');
  const params = { from: daysAgo(days - 1), to: daysAgo(0), ...(locationId ? { locationId } : {}) };
  const overview = useGetAnalyticsOverview(gymId, params, { query: { enabled: Boolean(gymId) && allowed } });
  const full = overview.data?.level === 'Full';
  const heatmap = useGetAnalyticsHeatmap(gymId, params, { query: { enabled: full } });
  const breakdown = (kind: string) => ({ kind, from: params.from, to: params.to });
  const modes = useGetAnalyticsBreakdown(gymId, breakdown('Mode'), { query: { enabled: full } });
  const methods = useGetAnalyticsBreakdown(gymId, breakdown('Method'), { query: { enabled: full } });
  const classTypes = useGetAnalyticsBreakdown(gymId, breakdown('ClassType'), { query: { enabled: full } });
  const trainers = useGetAnalyticsBreakdown(gymId, breakdown('Trainer'), { query: { enabled: full } });
  const locations = useGetLocations(gymId, { query: { enabled: Boolean(gymId) && allowed } });
  const csv = useMutation({
    mutationFn: async () => (await getAnalyticsOverview(gymId, { ...params, format: 'csv' })) as unknown as Blob,
    meta: { handlesErrors: true },
    onSuccess: (file) => {
      const link = document.createElement('a');
      link.href = URL.createObjectURL(file);
      link.download = `analytics-${params.from}-${params.to}.csv`;
      link.click();
      URL.revokeObjectURL(link.href);
    },
  });
  const money = (m: Money | null | undefined) => (m ? formatMoney(m, language) : '—');
  const percent = (p: number | null | undefined) => (p == null ? '—' : `${new Intl.NumberFormat(language === 'mk' ? 'mk-MK' : 'en-GB').format(p)} %`);

  if (!access.isPending && !allowed) {
    return <p className="text-muted-foreground">{t('analytics.notAllowed')}</p>;
  }

  const data = overview.data;
  const k = data?.kpis;
  const cards: [string, string][] = k
    ? [
        [t('analytics.kpis.activeMembers'), String(k.activeMembers)],
        [t('analytics.kpis.newMembers'), String(k.newMembers)],
        [t('analytics.kpis.churn'), percent(k.churnPercent)],
        [t('analytics.kpis.mrr'), money(k.mrr)],
        [t('analytics.kpis.revenue'), money(k.revenue)],
        [t('analytics.kpis.productRevenue'), money(k.productRevenue)],
        [t('analytics.kpis.checkIns'), String(k.checkIns)],
        [t('analytics.kpis.fillRate'), percent(k.fillRatePercent)],
        [t('analytics.kpis.noShowRate'), percent(k.noShowRatePercent)],
      ]
    : [];
  const series = (data?.days ?? []).map((d) => ({ date: d.date, mrr: toMajorUnits(d.mrr), revenue: toMajorUnits(d.revenue), checkIns: d.checkIns }));
  const shortDate = (date: string) => formatDate(date, language);
  // Axis numbers short ("66K" / "66 илј."), tooltips exact (denars, grouped).
  const locale = language === 'mk' ? 'mk-MK' : 'en-GB';
  const compact = (n: number) => new Intl.NumberFormat(locale, { notation: 'compact', maximumFractionDigits: 1 }).format(n);
  const whole = (n: number) => new Intl.NumberFormat(locale, { maximumFractionDigits: 0 }).format(n);

  return (
    <div className="mx-auto max-w-6xl space-y-4">
      <div className="flex flex-wrap items-end justify-between gap-3">
        <h1 className="font-heading text-2xl font-bold">{t('nav.analytics')}</h1>
        <div className="flex flex-wrap items-end gap-3">
          <Field id="analytics-period" label={t('analytics.period')}>
            <Select id="analytics-period" value={String(days)} onChange={(e) => setDays(Number(e.target.value))}>
              {[7, 30, 90, 365].map((n) => (
                <option key={n} value={n} disabled={!full && n > 30 && Boolean(data)}>
                  {t('analytics.lastDays', { count: n })}
                </option>
              ))}
            </Select>
          </Field>
          {(locations.data ?? []).filter((l) => l.isActive).length > 1 && (
            <Field id="analytics-location" label={t('analytics.location')}>
              <Select id="analytics-location" value={locationId} onChange={(e) => setLocationId(e.target.value)}>
                <option value="">{t('analytics.allLocations')}</option>
                {(locations.data ?? []).filter((l) => l.isActive).map((l) => (
                  <option key={l.id} value={l.id}>
                    {l.name}
                  </option>
                ))}
              </Select>
            </Field>
          )}
          {full && (
            <Button variant="secondary" disabled={csv.isPending} onClick={() => csv.mutate()}>
              <Download aria-hidden className="size-4" />
              {t('analytics.csv')}
            </Button>
          )}
        </div>
      </div>

      {overview.isPending && allowed && (
        <div className="grid gap-3 sm:grid-cols-3" aria-busy>
          {Array.from({ length: 6 }, (_, i) => (
            <Skeleton key={i} className="h-20 w-full" />
          ))}
        </div>
      )}
      {overview.isError && <ErrorMessage error={overview.error} onRetry={() => void overview.refetch()} />}
      {csv.isError && <ErrorMessage error={csv.error} />}

      {k && (
        <div className="grid gap-3 sm:grid-cols-3">
          {cards.map(([label, value]) => (
            <Card key={label}>
              <CardContent className="space-y-1 pt-4">
                <div className="text-sm text-muted-foreground">{label}</div>
                <div className="text-2xl font-semibold tabular-nums">{value}</div>
              </CardContent>
            </Card>
          ))}
        </div>
      )}

      {data && !full && (
        <Card>
          <CardContent className="flex flex-wrap items-center gap-3 pt-4">
            <TrendingUp aria-hidden className="size-5 text-info-text" />
            <span className="flex-1 text-sm">{t('analytics.basicNote')}</span>
            {access.can('Billing.Manage') && (
              <Button asChild variant="secondary">
                <Link to="/dashboard/settings/subscription">{t('analytics.seePlans')}</Link>
              </Button>
            )}
          </CardContent>
        </Card>
      )}

      {data && data.days.length === 0 && <p className="text-muted-foreground">{t('analytics.empty')}</p>}

      {full && series.length > 0 && (
        <Card>
          <CardHeader>
            <CardTitle>{t('analytics.mrrAndRevenue')}</CardTitle>
          </CardHeader>
          <CardContent className="h-64" aria-label={t('analytics.mrrAndRevenue')}>
            <ResponsiveContainer width="100%" height="100%">
              {/* MRR (a month) and revenue (a day) differ ~30×: each gets its own axis, or the daily line would lie flat. */}
              <LineChart data={series} margin={{ top: 8, right: 16, bottom: 0, left: 0 }}>
                <CartesianGrid stroke={MUTED} strokeOpacity={0.2} />
                <XAxis dataKey="date" tickFormatter={shortDate} stroke={MUTED} fontSize={12} minTickGap={24} />
                <YAxis yAxisId="mrr" stroke={MUTED} fontSize={12} tickFormatter={compact} width={56} />
                <YAxis yAxisId="revenue" orientation="right" stroke={MUTED} fontSize={12} tickFormatter={compact} width={56} />
                <Tooltip labelFormatter={(d) => shortDate(String(d))} formatter={(v) => whole(Number(v))} />
                <Line yAxisId="mrr" type="monotone" dataKey="mrr" name={t('analytics.kpis.mrr')} stroke={DATA} strokeWidth={2} dot={false} />
                <Line yAxisId="revenue" type="monotone" dataKey="revenue" name={t('analytics.kpis.revenue')} stroke={DATA} strokeDasharray="4 4" strokeWidth={2} dot={false} />
              </LineChart>
            </ResponsiveContainer>
            <p className="text-xs text-muted-foreground">{t('analytics.lineLegend')}</p>
          </CardContent>
        </Card>
      )}

      {full && (
        <div className="grid gap-4 lg:grid-cols-2">
          <Card>
            <CardHeader>
              <CardTitle>{t('analytics.heatmap')}</CardTitle>
            </CardHeader>
            <CardContent>
              <Heatmap cells={heatmap.data ?? []} />
            </CardContent>
          </Card>
          <Card>
            <CardHeader>
              <CardTitle>{t('analytics.byMode')}</CardTitle>
            </CardHeader>
            <CardContent className="h-56">
              <ResponsiveContainer width="100%" height="100%">
                <BarChart data={(modes.data ?? []).map((m) => ({ label: t(`analytics.modes.${m.label}`, { defaultValue: m.label }), value: m.value / 100 }))} layout="vertical">
                  <XAxis type="number" stroke={MUTED} fontSize={12} tickFormatter={compact} />
                  <YAxis type="category" dataKey="label" width={120} stroke={MUTED} fontSize={12} />
                  <Tooltip />
                  <Bar dataKey="value" fill={DATA} />
                </BarChart>
              </ResponsiveContainer>
            </CardContent>
          </Card>
          <Breakdown title={t('analytics.byMethod')} rows={(methods.data ?? []).map((m) => [t(`analytics.methods.${m.label}`, { defaultValue: m.label }), money({ amount: m.value, currency: 'MKD' })])} />
          <Breakdown
            title={t('analytics.classFill')}
            rows={(classTypes.data ?? []).map((c) => [c.label, `${c.value} / ${c.extra} · ${percent(c.extra ? Math.round((1000 * c.value) / c.extra) / 10 : null)}`])}
          />
          <Breakdown
            title={t('analytics.trainers')}
            rows={(trainers.data ?? []).map((tr) => [tr.label, t('analytics.trainerLine', { classes: tr.value, hours: Math.round(tr.extra / 6) / 10 })])}
          />
        </div>
      )}
    </div>
  );
}

/** Weekday × hour: darker = more check-ins, and every cell says its number on hover and to screen readers (not colour alone). */
function Heatmap({ cells }: { cells: { weekday: number; hour: number; checkIns: number }[] }) {
  const { t } = useTranslation();
  const max = Math.max(1, ...cells.map((c) => c.checkIns));
  const value = (weekday: number, hour: number) => cells.find((c) => c.weekday === weekday && c.hour === hour)?.checkIns ?? 0;
  const hours = Array.from({ length: 18 }, (_, i) => i + 6); // 06–23
  if (cells.length === 0) {
    return <p className="text-sm text-muted-foreground">{t('analytics.noCheckIns')}</p>;
  }

  return (
    <div className="space-y-1" role="table" aria-label={t('analytics.heatmap')}>
      {Array.from({ length: 7 }, (_, weekday) => (
        <div key={weekday} role="row" className="flex items-center gap-1">
          <span role="rowheader" className="w-8 text-xs text-muted-foreground">
            {t(`analytics.weekdays.${weekday}`)}
          </span>
          {hours.map((hour) => {
            const n = value(weekday, hour);
            return (
              <span
                key={hour}
                role="cell"
                title={t('analytics.cell', { hour, count: n })}
                aria-label={t('analytics.cell', { hour, count: n })}
                className="h-5 flex-1 rounded-sm bg-info"
                style={{ opacity: n === 0 ? 0.06 : 0.2 + (0.8 * n) / max }}
              />
            );
          })}
        </div>
      ))}
      <div className="flex gap-1 pl-9 text-[10px] text-muted-foreground">
        {hours.map((h) => (
          <span key={h} className="flex-1 text-center">
            {h % 3 === 0 ? h : ''}
          </span>
        ))}
      </div>
    </div>
  );
}

function Breakdown({ title, rows }: { title: string; rows: [string, string][] }) {
  const { t } = useTranslation();
  return (
    <Card>
      <CardHeader>
        <CardTitle>{title}</CardTitle>
      </CardHeader>
      <CardContent>
        {rows.length === 0 ? (
          <p className="text-sm text-muted-foreground">{t('analytics.nothingYet')}</p>
        ) : (
          <ul className="divide-y text-sm">
            {rows.map(([label, value]) => (
              <li key={label} className="flex justify-between gap-3 py-2">
                <span>{label}</span>
                <span className="tabular-nums">{value}</span>
              </li>
            ))}
          </ul>
        )}
      </CardContent>
    </Card>
  );
}
