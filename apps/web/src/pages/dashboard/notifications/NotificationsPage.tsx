import { useTranslation } from 'react-i18next';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Skeleton } from '@/components/Skeleton';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { useGymAccess } from '@/gym/useGymAccess';
import { NotificationList } from '@/notifications/NotificationList';
import { useInbox, useMarkRead, useUnreadCount } from '@/notifications/useInbox';

/** The full inbox for the current gym (#171), older ones by cursor. */
export default function NotificationsPage() {
  const { t } = useTranslation();
  const { gym } = useGymAccess();
  const gymId = gym?.gymId;
  const inbox = useInbox(gymId);
  const unread = useUnreadCount(gymId);
  const mark = useMarkRead(gymId);
  const items = inbox.data?.pages.flatMap((p) => p.items) ?? [];

  return (
    <div className="mx-auto max-w-3xl space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h1 className="font-heading text-2xl font-bold">{t('notifications.title')}</h1>
        {unread > 0 && (
          <Button variant="secondary" onClick={() => mark.all.mutate()}>
            {t('notifications.markAllRead')}
          </Button>
        )}
      </div>
      {inbox.isPending && (
        <div className="space-y-2" aria-busy>
          <Skeleton className="h-16 w-full" />
          <Skeleton className="h-16 w-full" />
        </div>
      )}
      {inbox.isError && <ErrorMessage error={inbox.error} onRetry={() => void inbox.refetch()} />}
      {inbox.isSuccess && items.length === 0 && <p className="text-muted-foreground">{t('notifications.empty')}</p>}
      {items.length > 0 && (
        <Card className="overflow-hidden p-0">
          <NotificationList items={items} onOpen={(n) => !n.read && mark.one.mutate(n.id)} />
        </Card>
      )}
      {inbox.hasNextPage && (
        <Button variant="secondary" disabled={inbox.isFetchingNextPage} onClick={() => void inbox.fetchNextPage()}>
          {t('notifications.loadMore')}
        </Button>
      )}
    </div>
  );
}
