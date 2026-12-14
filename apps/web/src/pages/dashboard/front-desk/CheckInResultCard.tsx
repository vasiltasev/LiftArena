import { CircleAlert, CircleCheck, CircleX, UserRound } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import type { CheckInResponse } from '@liftarena/shared/api';
import { cn } from 'cn';

/**
 * The scan's answer, big enough to read from a step away (#41): green or red, the member's photo (compare the face:
 * a borrowed phone doesn't help), name, and the reason in plain words. Icon and text, never colour alone.
 */
export function CheckInResultCard({ result }: { result: CheckInResponse }) {
  const { t } = useTranslation();
  const allowed = result.result === 'Allowed';
  const person = result.person;
  return (
    <div
      role="status"
      aria-live="assertive"
      className={cn(
        'flex items-center gap-5 rounded-xl border-2 p-5',
        allowed ? 'border-success bg-success-subtle text-success-text' : 'border-danger bg-danger-subtle text-danger-text',
      )}
    >
      {person?.photoUrl ? (
        <img src={person.photoUrl} alt="" className="size-24 shrink-0 rounded-lg object-cover" />
      ) : (
        <span className="flex size-24 shrink-0 items-center justify-center rounded-lg bg-surface">
          <UserRound aria-hidden className="size-10 text-muted-foreground" />
        </span>
      )}
      <div className="min-w-0 space-y-1">
        <p className="flex items-center gap-2 text-2xl font-bold">
          {allowed ? <CircleCheck aria-hidden className="size-7" /> : <CircleX aria-hidden className="size-7" />}
          {allowed ? (result.timeClock ? t(`checkin.timeClock.${result.timeClock}`) : t('checkin.allowed')) : t('checkin.denied')}
        </p>
        {person && <p className="truncate text-xl font-semibold text-foreground">{`${person.firstName} ${person.lastName}`}</p>}
        {result.denialReason && <p className="text-base">{t(`checkin.reasons.${result.denialReason}`)}</p>}
        {result.isReentry && <p className="text-sm">{t('checkin.reentry')}</p>}
        {result.remainingAfter != null && <p className="text-sm">{t('checkin.visitsLeft', { count: result.remainingAfter })}</p>}
        {result.inGracePeriod && (
          <p className="flex items-center gap-1 text-sm text-warning-text">
            <CircleAlert aria-hidden className="size-4" />
            {t('checkin.gracePeriod')}
          </p>
        )}
      </div>
    </div>
  );
}
