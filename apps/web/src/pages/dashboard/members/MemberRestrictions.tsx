import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Ban } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { toast } from 'sonner';
import { getGetMemberRestrictionsQueryKey, liftRestriction, useGetMemberRestrictions, type RestrictionResponse } from '@liftarena/shared/api';
import { formatDate, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Field } from '@/components/form';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';

/**
 * A member's booking blocks on the member detail (#125, design/mockups p2 "Member bookings"): an active block is shown as
 * a red banner with its end date; the desk or a manager can lift it with a reason (kept). Past blocks are listed below.
 */
export function MemberRestrictions({ gymId, gymUserId }: { gymId: string; gymUserId: string }) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const restrictions = useGetMemberRestrictions(gymId, gymUserId, { query: { enabled: Boolean(gymId) } });
  if (!restrictions.data?.length) {
    return restrictions.isError ? <ErrorMessage error={restrictions.error} /> : null;
  }

  const active = restrictions.data.find((r) => r.active);
  const past = restrictions.data.filter((r) => !r.active);
  return (
    <section aria-label={t('restrictions.title')} className="space-y-3">
      {active && <ActiveBlock gymId={gymId} gymUserId={gymUserId} restriction={active} />}
      {past.length > 0 && (
        <details className="text-sm">
          <summary className="cursor-pointer text-muted-foreground">{t('restrictions.past', { count: past.length })}</summary>
          <ul className="mt-2 space-y-1">
            {past.map((r) => (
              <li key={r.id}>
                {formatDate(r.startsAt.slice(0, 10), language)} – {formatDate(r.endsAt.slice(0, 10), language)}
                {r.liftReason ? ` · ${t('restrictions.liftedBecause', { reason: r.liftReason })}` : ''}
              </li>
            ))}
          </ul>
        </details>
      )}
    </section>
  );
}

function ActiveBlock({ gymId, gymUserId, restriction }: { gymId: string; gymUserId: string; restriction: RestrictionResponse }) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const queryClient = useQueryClient();
  const [lifting, setLifting] = useState(false);
  const [reason, setReason] = useState('');
  const lift = useMutation({
    mutationFn: () => liftRestriction(gymId, restriction.id, { reason }),
    meta: { handlesErrors: true },
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: getGetMemberRestrictionsQueryKey(gymId, gymUserId) });
      toast.success(t('restrictions.lifted'));
    },
  });

  return (
    <div role="alert" className="space-y-3 rounded-lg border border-danger-text/30 bg-danger-subtle p-4 text-danger-text">
      <div className="flex flex-wrap items-center gap-3">
        <Ban aria-hidden className="size-5 shrink-0" />
        <p className="flex-1 font-medium">
          {t(restriction.reason === 'NoShows' ? 'restrictions.blockedNoShows' : 'restrictions.blocked', { date: formatDate(restriction.endsAt.slice(0, 10), language) })}
        </p>
        {!lifting && (
          <Button variant="outline" size="sm" onClick={() => setLifting(true)}>
            {t('restrictions.lift')}
          </Button>
        )}
      </div>
      {lifting && (
        <form
          className="grid items-end gap-2 text-foreground sm:grid-cols-[1fr_auto_auto]"
          onSubmit={(e) => {
            e.preventDefault();
            if (reason.trim()) lift.mutate();
          }}
        >
          <Field id="lift-reason" label={t('restrictions.reason')}>
            <Input id="lift-reason" maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} />
          </Field>
          <Button type="submit" disabled={!reason.trim() || lift.isPending}>
            {t('restrictions.lift')}
          </Button>
          <Button type="button" variant="ghost" onClick={() => setLifting(false)}>
            {t('common.cancel')}
          </Button>
        </form>
      )}
      {lift.isError && <ErrorMessage error={lift.error} />}
    </div>
  );
}
