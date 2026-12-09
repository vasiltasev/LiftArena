import { Check, Plus } from 'lucide-react';
import { Link } from 'react-router';
import { useTranslation } from 'react-i18next';
import { useGetMyGyms } from '@liftarena/shared/api';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Skeleton } from '@/components/Skeleton';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { isUsable, setCurrentGym, useCurrentGym } from '@/gym/currentGym';
import { SectionCard } from './SectionCard';

/** The gyms this person belongs to, with their roles at each, and which one the dashboard shows. */
export function GymsCard() {
  const { t } = useTranslation();
  const gyms = useGetMyGyms();
  const current = useCurrentGym(gyms.data);

  return (
    <SectionCard title={t('account.gyms')} description={t('account.gymsHint')}>
      {gyms.isPending && <Skeleton className="h-16 w-full" />}
      {gyms.isError && <ErrorMessage error={gyms.error} onRetry={() => void gyms.refetch()} />}
      {gyms.data?.length === 0 && <p className="text-muted-foreground">{t('account.noGyms')}</p>}
      {gyms.data && gyms.data.length > 0 && (
        <ul className="divide-y">
          {gyms.data.map((gym) => {
            const isCurrent = gym.gymId === current?.gymId;
            return (
              <li key={gym.gymId} className="flex flex-wrap items-center justify-between gap-3 py-3 first:pt-0 last:pb-0">
                <div className="min-w-0 space-y-1">
                  <p className="font-medium">{gym.name}</p>
                  <div className="flex flex-wrap gap-1">
                    {gym.roles.map((role) => (
                      <Badge key={role} variant="neutral">
                        {t(`account.roles.${role}`)}
                      </Badge>
                    ))}
                    {gym.gymStatus !== 'Active' && <Badge variant={gym.gymStatus === 'Trial' ? 'info' : 'warning'}>{t(`account.gymStatus.${gym.gymStatus}`)}</Badge>}
                    {!isUsable(gym) && <Badge variant="danger">{t('account.membershipSuspended')}</Badge>}
                  </div>
                </div>
                {isCurrent ? (
                  <span className="flex items-center gap-1 text-sm font-medium text-success-text">
                    <Check aria-hidden className="size-4" />
                    {t('account.currentGym')}
                  </span>
                ) : isUsable(gym) ? (
                  <Button variant="outline" size="sm" onClick={() => setCurrentGym(gym.gymId)}>
                    {t('account.chooseGym')}
                    <span className="sr-only">: {gym.name}</span>
                  </Button>
                ) : null}
              </li>
            );
          })}
        </ul>
      )}
      <div className="mt-4 flex flex-wrap items-center justify-between gap-3 rounded-lg border border-dashed p-4">
        <p className="text-sm text-muted-foreground">{t('account.createGymHint')}</p>
        <Button asChild variant="outline" size="sm">
          <Link to="/setup/new">
            <Plus aria-hidden />
            {t('account.createGym')}
          </Link>
        </Button>
      </div>
    </SectionCard>
  );
}
