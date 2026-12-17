import { CircleCheck, CircleX, Users } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { useGetOccupancy, useListCheckIns } from '@liftarena/shared/api';
import { formatTime, type Language } from '@liftarena/shared/format';
import { Skeleton } from '@/components/Skeleton';
import { useLiveState, useWatch } from '@/live/live';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';

/**
 * Who came in at this location, newest first, and how many are in now (#41). Live (#170): a check-in anywhere at this
 * location (another desk, a kiosk) refreshes it at once; a slow poll stays as a fallback while the hub reconnects.
 */
export function CheckInFeed({ gymId, locationId, timeZone }: { gymId: string; locationId: string; timeZone: string }) {
  const { t, i18n } = useTranslation();
  const live = useLiveState() === 'connected';
  useWatch('FrontDesk', gymId, locationId);
  const feed = useListCheckIns(gymId, { locationId, limit: 15 }, { query: { refetchInterval: live ? 120_000 : 15_000 } });
  const occupancy = useGetOccupancy(gymId, locationId, { query: { refetchInterval: live ? 120_000 : 30_000 } });
  return (
    <Card>
      <CardHeader className="flex flex-row items-center justify-between gap-3">
        <CardTitle>
          <h2 className="text-lg font-semibold">{t('checkin.feed')}</h2>
        </CardTitle>
        <span className={`flex items-center gap-1.5 text-xs font-semibold ${live ? 'text-success-text' : 'text-muted-foreground'}`}>
          <span aria-hidden className={`size-2 rounded-full ${live ? 'bg-success-text' : 'bg-muted-foreground'}`} />
          {live ? t('live.on') : t('live.reconnecting')}
        </span>
        {occupancy.data && (
          <p className="flex items-center gap-2 text-sm font-medium">
            <Users aria-hidden className="size-4" />
            {t('checkin.peopleIn', { count: occupancy.data.peopleIn })}
          </p>
        )}
      </CardHeader>
      <CardContent>
        {feed.isPending && <Skeleton className="h-40 w-full" />}
        {feed.data?.items.length === 0 && <p className="text-sm text-muted-foreground">{t('checkin.noneYet')}</p>}
        {feed.data && feed.data.items.length > 0 && (
          <ul className="divide-y">
            {feed.data.items.map((c) => (
              <li key={c.id} className="flex items-center justify-between gap-3 py-2 text-sm">
                <span className="flex min-w-0 items-center gap-2">
                  {c.result === 'Allowed' ? (
                    <CircleCheck aria-label={t('checkin.allowed')} className="size-4 shrink-0 text-success-text" />
                  ) : (
                    <CircleX aria-label={t('checkin.denied')} className="size-4 shrink-0 text-danger-text" />
                  )}
                  <span className="truncate font-medium">{c.person ? `${c.person.firstName} ${c.person.lastName}` : t('checkin.unknownCode')}</span>
                  {c.denialReason && <span className="truncate text-muted-foreground">· {t(`checkin.reasons.${c.denialReason}`)}</span>}
                  {c.method === 'Manual' && <span className="text-muted-foreground">· {t('checkin.manual')}</span>}
                </span>
                <time dateTime={c.checkedInAt} className="shrink-0 tabular-nums text-muted-foreground">
                  {formatTime(c.checkedInAt, i18n.language as Language, timeZone)}
                </time>
              </li>
            ))}
          </ul>
        )}
      </CardContent>
    </Card>
  );
}
