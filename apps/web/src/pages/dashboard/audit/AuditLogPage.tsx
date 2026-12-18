import { useInfiniteQuery } from '@tanstack/react-query';
import { Lock } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { getAuditLog, getGetAuditLogQueryKey, useGetStaff, type AuditEntryResponse, type GetAuditLogParams } from '@liftarena/shared/api';
import { formatDateTime, formatMoney, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Field, Select } from '@/components/form';
import { Skeleton } from '@/components/Skeleton';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { useGymAccess } from '@/gym/useGymAccess';

/** Every audited action (API: SharedKernel/Auditing/AuditActions.cs). */
export const auditActions = [
  'Payment.Recorded',
  'Payment.Refunded',
  'MemberPlan.CommitmentOverridden',
  'MemberPlan.TrainerReassigned',
  'Offer.Created',
  'Offer.Changed',
  'Product.Changed',
  'Sale.Refunded',
  'CheckIn.Manual',
  'TimeEntry.Corrected',
  'BookingBlock.Lifted',
  'Staff.RolesChanged',
  'Staff.LocationsChanged',
  'Gym.SettingsChanged',
  'Gym.DetailsChanged',
  'Member.Suspended',
  'Member.Reinstated',
] as const;

/** Money given back or taken by hand: worth a second look, so a warning badge; everything else neutral. */
const warningActions = new Set(['Payment.Refunded', 'Sale.Refunded', 'MemberPlan.CommitmentOverridden', 'Member.Suspended', 'TimeEntry.Corrected']);

const periods = { '7': 7, '30': 30, '90': 90, all: null } as const;
type Period = keyof typeof periods;

type Json = Record<string, unknown>;

/** Fields whose values are API enum names (translated); other strings (names, time zones) are shown as typed. */
const enumFields = new Set(['status', 'method', 'kind', 'result', 'billingType', 'interval', 'language']);

const isMoney = (v: unknown): v is { amount: number; currency: string } =>
  typeof v === 'object' && v !== null && 'amount' in v && 'currency' in v;
const isInstant = (v: unknown): v is string => typeof v === 'string' && /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}/.test(v);

/**
 * Audit log (#182): important actions at the gym, newest first, filtered by action, person and period. Each entry shows
 * who did it, to whom, what changed (only the fields that changed, old → new) and why. Entries can't be changed or
 * deleted by anyone. Owners see everything; Managers their locations' entries (the API decides).
 */
export default function AuditLogPage() {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const access = useGymAccess();
  const gymId = access.gym?.gymId ?? '';
  const allowed = access.can('Audit.Read');
  const [action, setAction] = useState('');
  const [actorId, setActorId] = useState('');
  const [period, setPeriod] = useState<Period>('30');
  // The period starts at midnight a few days ago, fixed when chosen, so the query key doesn't change on every render.
  const [from, setFrom] = useState<string | null>(() => startOfDaysAgo(30));
  const params: GetAuditLogParams = {
    ...(action ? { action } : {}),
    ...(actorId ? { actorId } : {}),
    ...(from ? { from } : {}),
  };
  const staff = useGetStaff(gymId, { query: { enabled: Boolean(gymId) && access.can('Staff.Read') } });
  const log = useInfiniteQuery({
    queryKey: [...getGetAuditLogQueryKey(gymId, params), 'pages'],
    queryFn: ({ pageParam }) => getAuditLog(gymId, { ...params, limit: 50, ...(pageParam ? { cursor: pageParam } : {}) }),
    initialPageParam: undefined as string | undefined,
    getNextPageParam: (page) => page.nextCursor ?? undefined,
    enabled: Boolean(gymId) && allowed,
  });
  const items = log.data?.pages.flatMap((p) => p.items) ?? [];
  const zone = Intl.DateTimeFormat().resolvedOptions().timeZone;

  const choosePeriod = (value: Period) => {
    setPeriod(value);
    const days = periods[value];
    setFrom(days === null ? null : startOfDaysAgo(days));
  };

  if (!access.isPending && !allowed) {
    return <p className="text-muted-foreground">{t('audit.notAllowed')}</p>;
  }

  return (
    <div className="mx-auto max-w-6xl space-y-4">
      <h1 className="font-heading text-2xl font-bold">{t('nav.auditLog')}</h1>
      <div className="grid gap-3 sm:grid-cols-3">
        <Field id="audit-action" label={t('audit.action')}>
          <Select id="audit-action" value={action} onChange={(e) => setAction(e.target.value)}>
            <option value="">{t('audit.allActions')}</option>
            {auditActions.map((a) => (
              <option key={a} value={a}>
                {t(actionKey(a))}
              </option>
            ))}
          </Select>
        </Field>
        <Field id="audit-actor" label={t('audit.who')}>
          <Select id="audit-actor" value={actorId} onChange={(e) => setActorId(e.target.value)}>
            <option value="">{t('audit.anyone')}</option>
            {(staff.data ?? []).map((s) => (
              <option key={s.gymUserId} value={s.gymUserId}>
                {`${s.firstName} ${s.lastName}`.trim() || s.email}
              </option>
            ))}
          </Select>
        </Field>
        <Field id="audit-period" label={t('audit.period')}>
          <Select id="audit-period" value={period} onChange={(e) => choosePeriod(e.target.value as Period)}>
            <option value="7">{t('audit.lastDays', { count: 7 })}</option>
            <option value="30">{t('audit.lastDays', { count: 30 })}</option>
            <option value="90">{t('audit.lastDays', { count: 90 })}</option>
            <option value="all">{t('audit.allTime')}</option>
          </Select>
        </Field>
      </div>

      {log.isPending && allowed && (
        <div className="space-y-2" aria-busy>
          <Skeleton className="h-14 w-full" />
          <Skeleton className="h-14 w-full" />
          <Skeleton className="h-14 w-full" />
        </div>
      )}
      {log.isError && <ErrorMessage error={log.error} onRetry={() => void log.refetch()} />}
      {log.isSuccess && items.length === 0 && <p className="text-muted-foreground">{t('audit.empty')}</p>}
      {items.length > 0 && (
        <Card className="overflow-x-auto p-0">
          <table className="w-full text-sm">
            <thead className="text-left text-muted-foreground">
              <tr>
                <th className="px-4 py-2 font-medium">{t('audit.when')}</th>
                <th className="px-4 py-2 font-medium">{t('audit.who')}</th>
                <th className="px-4 py-2 font-medium">{t('audit.what')}</th>
                <th className="px-4 py-2 font-medium">{t('audit.details')}</th>
              </tr>
            </thead>
            <tbody className="divide-y">
              {items.map((entry) => (
                <tr key={entry.id} className="align-top">
                  <td className="whitespace-nowrap px-4 py-3">{formatDateTime(entry.occurredAt, language, zone)}</td>
                  <td className="px-4 py-3">{entry.actor?.name || t('audit.system')}</td>
                  <td className="px-4 py-3">
                    <Badge variant={warningActions.has(entry.action) ? 'warning' : 'neutral'}>
                      {t(actionKey(entry.action), { defaultValue: entry.action })}
                    </Badge>
                  </td>
                  <td className="px-4 py-3">
                    <EntryDetails entry={entry} language={language} zone={zone} />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </Card>
      )}
      {log.hasNextPage && (
        <Button variant="secondary" disabled={log.isFetchingNextPage} onClick={() => void log.fetchNextPage()}>
          {t('audit.loadMore')}
        </Button>
      )}
      <p className="flex items-center gap-2 text-sm text-muted-foreground">
        <Lock aria-hidden className="size-4 shrink-0" />
        {t('audit.locked')}
      </p>
    </div>
  );
}

/** The person it concerns, the changed fields (old → new) and the reason. */
function EntryDetails({ entry, language, zone }: { entry: AuditEntryResponse; language: Language; zone: string }) {
  const { t } = useTranslation();
  const lines = changes(entry.before as Json | null, entry.after as Json | null);
  const show = (key: string, value: unknown): string => {
    if (value === null || value === undefined || value === '') return '—';
    if (isMoney(value)) return formatMoney(value, language);
    if (isInstant(value)) return formatDateTime(value, language, zone);
    if (typeof value === 'boolean') return t(value ? 'audit.yes' : 'audit.no');
    if (Array.isArray(value)) return value.length === 0 ? '—' : value.map((v) => show(key, v)).join(', ');
    if (typeof value === 'string' && key === 'roles') return t(`account.roles.${value}`, { defaultValue: value });
    if (typeof value === 'string' && key === 'denialReason') return t(`checkin.reasons.${value}`, { defaultValue: value });
    if (typeof value === 'string' && enumFields.has(key)) return t(`audit.values.${value}`, { defaultValue: value });
    return String(value);
  };

  return (
    <div className="space-y-1">
      {entry.subject?.name && <div className="font-medium">{entry.subject.name}</div>}
      {lines.length > 0 && (
        <ul className="space-y-0.5">
          {lines.map(({ key, before, after, changed }) => (
            <li key={key}>
              <span className="text-muted-foreground">{t(`audit.fields.${key}`, { defaultValue: key })}: </span>
              {changed ? (
                <>
                  {show(key, before)} → {show(key, after)}
                </>
              ) : (
                show(key, after)
              )}
            </li>
          ))}
        </ul>
      )}
      {entry.reason && <div className="text-muted-foreground">{t('audit.reason', { reason: entry.reason })}</div>}
    </div>
  );
}

/**
 * What to show of an entry's before / after: a change lists only the fields that differ (old → new); something new
 * lists what it was created with. Fields only in "after" (e.g. the amount of a refund) are shown as plain values.
 */
export interface FieldChange {
  key: string;
  before: unknown;
  after: unknown;
  changed: boolean;
}

export function changes(before: Json | null, after: Json | null): FieldChange[] {
  const keys = [...new Set([...Object.keys(before ?? {}), ...Object.keys(after ?? {})])];
  return keys.flatMap((key): FieldChange[] => {
    const inBefore = before !== null && key in before;
    const inAfter = after !== null && key in after;
    const old = before?.[key];
    const now = after?.[key];
    if (inBefore && inAfter) {
      return JSON.stringify(old) === JSON.stringify(now) ? [] : [{ key, before: old, after: now, changed: true }];
    }
    return inAfter ? [{ key, before: undefined, after: now, changed: false }] : [{ key, before: old, after: null, changed: true }];
  });
}

/** Action names have a dot ("Payment.Refunded"), which i18next reads as nesting: the text keys use "_" instead. */
const actionKey = (action: string) => `audit.actions.${action.replace('.', '_')}`;

/** Local midnight `days` ago, as an instant. */
function startOfDaysAgo(days: number): string {
  const d = new Date();
  d.setHours(0, 0, 0, 0);
  d.setDate(d.getDate() - days);
  return d.toISOString();
}
