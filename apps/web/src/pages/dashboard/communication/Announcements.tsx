import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Users } from 'lucide-react';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  cancelAnnouncement,
  createAnnouncement,
  deleteSavedAudience,
  previewAnnouncementAudience,
  saveAudience,
  useGetAnnouncements,
  useGetSavedAudiences,
  useGetLocations,
  useGetPlans,
  type Audience,
} from '@liftarena/shared/api';
import { formatDateTime, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Field } from '@/components/form';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Input } from '@/components/ui/input';

const roles = ['Member', 'Trainer', 'Specialist', 'FrontDesk', 'Manager'] as const;
const statuses = ['Active', 'Frozen', 'Overdue', 'Expired', 'Never'] as const;
const textarea =
  'min-h-20 w-full rounded-md border border-input bg-transparent px-3 py-2 text-base shadow-xs outline-none focus-visible:border-ring focus-visible:ring-[3px] focus-visible:ring-ring/50 md:text-sm dark:bg-input/30';

/** Waits until typing stops, so the recipient count isn't asked for on every click. */
function useSettled<T>(value: T, ms = 400): T {
  const [settled, setSettled] = useState(value);
  useEffect(() => {
    const timer = setTimeout(() => setSettled(value), ms);
    return () => clearTimeout(timer);
  }, [value, ms]);
  return settled;
}

const toggle = <T,>(list: readonly T[], item: T): T[] => (list.includes(item) ? list.filter((x) => x !== item) : [...list, item]);

/**
 * Communication → Announcements (#187): pick the audience (every chosen filter must match) with a live count of who it
 * reaches, write it in Macedonian and / or English, optionally also by email, send now or schedule; below, what was
 * scheduled and sent. An audience can be saved under a name and picked again later (#204).
 */
export function Announcements({ gymId }: { gymId: string }) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const client = useQueryClient();
  const plans = useGetPlans(gymId);
  const locations = useGetLocations(gymId);
  const list = useGetAnnouncements(gymId);
  const [audience, setAudience] = useState<Audience>({ roles: ['Member'] });
  const [text, setText] = useState({ titleMk: '', bodyMk: '', titleEn: '', bodyEn: '' });
  const [sendEmail, setSendEmail] = useState(false);
  const [when, setWhen] = useState('');
  const saved = useGetSavedAudiences(gymId);
  const [audienceName, setAudienceName] = useState('');
  const refreshSaved = () => void client.invalidateQueries({ predicate: (q) => String(q.queryKey[0]).includes('/saved-audiences') });
  const keep = useMutation({ mutationFn: () => saveAudience(gymId, { name: audienceName.trim(), audience }), onSuccess: () => (setAudienceName(''), refreshSaved()) });
  const forget = useMutation({ mutationFn: (id: string) => deleteSavedAudience(gymId, id), onSuccess: refreshSaved });
  const settled = useSettled(audience);
  const count = useQuery({ queryKey: ['announcement-preview', gymId, settled], queryFn: () => previewAnnouncementAudience(gymId, settled) });
  const send = useMutation({
    mutationFn: () =>
      createAnnouncement(gymId, {
        titleMk: text.titleMk || null,
        bodyMk: text.bodyMk || null,
        titleEn: text.titleEn || null,
        bodyEn: text.bodyEn || null,
        audience,
        sendEmail,
        scheduledFor: when ? new Date(when).toISOString() : null,
      }),
    onSuccess: () => {
      setText({ titleMk: '', bodyMk: '', titleEn: '', bodyEn: '' });
      setWhen('');
      void client.invalidateQueries({ predicate: (q) => String(q.queryKey[0]).includes('/announcements') });
    },
  });
  const cancel = useMutation({
    mutationFn: (id: string) => cancelAnnouncement(gymId, id),
    onSuccess: () => void client.invalidateQueries({ predicate: (q) => String(q.queryKey[0]).includes('/announcements') }),
  });
  const set = (patch: Partial<Audience>) => setAudience((a) => ({ ...a, ...patch }));
  const days = (value: string) => (value === '' ? null : Math.max(1, Math.min(365, Number(value))));
  const written = (text.titleMk.trim() && text.bodyMk.trim()) || (text.titleEn.trim() && text.bodyEn.trim());
  const reach = count.data?.count;

  return (
    <div className="space-y-6">
      <Card>
        <CardHeader>
          <CardTitle>{t('announcements.new')}</CardTitle>
        </CardHeader>
        <CardContent className="space-y-4">
          {(saved.data?.length ?? 0) > 0 && (
            <div className="space-y-2">
              <p className="text-sm font-medium">{t('announcements.savedAudiences')}</p>
              <div className="flex flex-wrap gap-2">
                {saved.data!.map((a) => (
                  <span key={a.id} className="inline-flex items-center rounded-full border">
                    <button type="button" className="rounded-l-full px-3 py-1 text-sm hover:bg-muted" onClick={() => setAudience(a.audience)}>
                      {a.name}
                    </button>
                    <button type="button" aria-label={t('announcements.forgetAudience', { name: a.name })} className="rounded-r-full border-l px-2 py-1 text-sm text-muted-foreground hover:bg-muted" onClick={() => forget.mutate(a.id)}>
                      ×
                    </button>
                  </span>
                ))}
              </div>
            </div>
          )}
          <fieldset className="space-y-2">
            <legend className="text-sm font-medium">{t('announcements.who')}</legend>
            <div className="flex flex-wrap gap-3">
              {roles.map((role) => (
                <label key={role} className="flex items-center gap-2 text-sm">
                  <input type="checkbox" checked={audience.roles?.includes(role) ?? false} onChange={() => set({ roles: toggle(audience.roles ?? [], role) })} />
                  {t(`account.roles.${role}`)}
                </label>
              ))}
            </div>
          </fieldset>
          <fieldset className="space-y-2">
            <legend className="text-sm font-medium">{t('announcements.membership')}</legend>
            <div className="flex flex-wrap gap-3">
              {statuses.map((status) => (
                <label key={status} className="flex items-center gap-2 text-sm">
                  <input
                    type="checkbox"
                    checked={audience.statuses?.includes(status) ?? false}
                    onChange={() => set({ statuses: toggle(audience.statuses ?? [], status) })}
                  />
                  {t(`announcements.statuses.${status}`)}
                </label>
              ))}
            </div>
          </fieldset>
          {(plans.data ?? []).length > 0 && (
            <fieldset className="space-y-2">
              <legend className="text-sm font-medium">{t('announcements.offers')}</legend>
              <div className="flex flex-wrap gap-3">
                {(plans.data ?? []).map((p) => (
                  <label key={p.id} className="flex items-center gap-2 text-sm">
                    <input type="checkbox" checked={audience.offerIds?.includes(p.id) ?? false} onChange={() => set({ offerIds: toggle(audience.offerIds ?? [], p.id) })} />
                    {p.name}
                  </label>
                ))}
              </div>
            </fieldset>
          )}
          {(locations.data ?? []).length > 1 && (
            <fieldset className="space-y-2">
              <legend className="text-sm font-medium">{t('announcements.locations')}</legend>
              <div className="flex flex-wrap gap-3">
                {(locations.data ?? []).map((l) => (
                  <label key={l.id} className="flex items-center gap-2 text-sm">
                    <input type="checkbox" checked={audience.locationIds?.includes(l.id) ?? false} onChange={() => set({ locationIds: toggle(audience.locationIds ?? [], l.id) })} />
                    {l.name}
                  </label>
                ))}
              </div>
            </fieldset>
          )}
          <div className="grid gap-3 sm:grid-cols-2">
            <Field id="inactive" label={t('announcements.inactive')} optional>
              <Input id="inactive" type="number" min={1} max={365} value={audience.inactiveDays ?? ''} onChange={(e) => set({ inactiveDays: days(e.target.value) })} />
            </Field>
            <Field id="joined" label={t('announcements.joined')} optional>
              <Input id="joined" type="number" min={1} max={365} value={audience.joinedWithinDays ?? ''} onChange={(e) => set({ joinedWithinDays: days(e.target.value) })} />
            </Field>
          </div>
          <p className="flex items-center gap-2 text-sm font-medium" aria-live="polite">
            <Users aria-hidden className="size-4" />
            {reach === undefined ? t('announcements.counting') : t('announcements.reach', { count: reach })}
          </p>
          {count.isError && <ErrorMessage error={count.error} />}
          <div className="flex flex-wrap items-end gap-2">
            <Field id="audience-name" label={t('announcements.audienceName')} optional>
              <Input id="audience-name" maxLength={80} value={audienceName} onChange={(e) => setAudienceName(e.target.value)} />
            </Field>
            <Button variant="secondary" disabled={!audienceName.trim() || keep.isPending} onClick={() => keep.mutate()}>
              {t('announcements.saveAudience')}
            </Button>
          </div>
          {keep.isError && <ErrorMessage error={keep.error} />}

          <div className="grid gap-4 md:grid-cols-2">
            {(['Mk', 'En'] as const).map((lang) => (
              <div key={lang} className="space-y-2">
                <Field id={`title${lang}`} label={t(`announcements.title${lang}`)} optional>
                  <Input id={`title${lang}`} maxLength={120} value={text[`title${lang}`]} onChange={(e) => setText((x) => ({ ...x, [`title${lang}`]: e.target.value }))} />
                </Field>
                <label htmlFor={`body${lang}`} className="text-sm font-medium">
                  {t(`announcements.body${lang}`)}
                </label>
                <textarea id={`body${lang}`} className={textarea} maxLength={2000} value={text[`body${lang}`]} onChange={(e) => setText((x) => ({ ...x, [`body${lang}`]: e.target.value }))} />
              </div>
            ))}
          </div>
          <p className="text-sm text-muted-foreground">{t('announcements.languageHint')}</p>
          <label className="flex items-center gap-2 text-sm">
            <input type="checkbox" checked={sendEmail} onChange={(e) => setSendEmail(e.target.checked)} />
            {t('announcements.alsoEmail')}
          </label>
          <Field id="when" label={t('announcements.schedule')} optional hint={t('announcements.scheduleHint')}>
            <Input id="when" type="datetime-local" value={when} onChange={(e) => setWhen(e.target.value)} />
          </Field>
          {send.isError && <ErrorMessage error={send.error} />}
          {send.isSuccess && <p className="text-sm text-success-text">{when ? t('announcements.scheduled') : t('announcements.sent')}</p>}
          <Button disabled={!written || !reach || send.isPending} onClick={() => send.mutate()}>
            {when ? t('announcements.scheduleButton', { count: reach ?? 0 }) : t('announcements.sendButton', { count: reach ?? 0 })}
          </Button>
          {reach === 0 && <p className="text-sm text-muted-foreground">{t('announcements.nobody')}</p>}
        </CardContent>
      </Card>

      {list.isError && <ErrorMessage error={list.error} onRetry={() => void list.refetch()} />}
      {(list.data ?? []).length > 0 && (
        <Card className="overflow-hidden p-0">
          <ul className="divide-y">
            {(list.data ?? []).map((a) => (
              <li key={a.id} className="flex flex-wrap items-center gap-3 px-4 py-3">
                <span className="min-w-0 flex-1">
                  <span className="block font-medium">{a.titleMk ?? a.titleEn}</span>
                  <span className="block text-sm text-muted-foreground">
                    {a.sentAt
                      ? t('announcements.sentTo', { date: formatDateTime(a.sentAt, language, Intl.DateTimeFormat().resolvedOptions().timeZone), count: a.recipientCount ?? 0 })
                      : formatDateTime(a.scheduledFor, language, Intl.DateTimeFormat().resolvedOptions().timeZone)}
                  </span>
                </span>
                {a.cancelledAt ? (
                  <Badge>{t('announcements.cancelled')}</Badge>
                ) : a.sentAt ? (
                  <Badge variant="success">{t('announcements.sentBadge')}</Badge>
                ) : (
                  <>
                    <Badge variant="info">{t('announcements.scheduledBadge')}</Badge>
                    <Button variant="ghost" onClick={() => cancel.mutate(a.id)}>
                      {t('common.cancel')}
                    </Button>
                  </>
                )}
              </li>
            ))}
          </ul>
        </Card>
      )}
    </div>
  );
}
