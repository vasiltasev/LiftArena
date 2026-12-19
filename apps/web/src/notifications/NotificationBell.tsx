import { Bell } from 'lucide-react';
import { useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Button } from '@/components/ui/button';
import { NotificationList } from './NotificationList';
import { useInbox, useMarkRead, useUnreadCount } from './useInbox';

/** 🔔 in the top bar (#171): live unread badge, the latest five in a dropdown, a link to the inbox page. */
export function NotificationBell({ gymId, allHref = '/dashboard/notifications' }: { gymId: string | undefined; allHref?: string }) {
  const { t } = useTranslation();
  const [open, setOpen] = useState(false);
  const unread = useUnreadCount(gymId);
  const inbox = useInbox(open ? gymId : undefined, 5);
  const mark = useMarkRead(gymId);
  const box = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (!open) return;
    const close = (e: MouseEvent | KeyboardEvent) => {
      if (e instanceof KeyboardEvent ? e.key === 'Escape' : !box.current?.contains(e.target as Node)) setOpen(false);
    };
    document.addEventListener('mousedown', close);
    document.addEventListener('keydown', close);
    return () => {
      document.removeEventListener('mousedown', close);
      document.removeEventListener('keydown', close);
    };
  }, [open]);

  const items = inbox.data?.pages[0]?.items ?? [];
  return (
    <div ref={box} className="relative">
      <Button variant="ghost" size="sm" aria-expanded={open} aria-haspopup="dialog" onClick={() => setOpen(!open)}>
        <Bell aria-hidden />
        <span className="sr-only">{t('notifications.open')}</span>
        {unread > 0 && (
          <span className="absolute -right-0.5 -top-0.5 min-w-5 rounded-full bg-danger px-1 text-center text-xs font-bold text-on-danger">
            {unread > 99 ? '99+' : unread}
            <span className="sr-only"> {t('notifications.unread', { count: unread })}</span>
          </span>
        )}
      </Button>
      {open && (
        <div role="dialog" aria-label={t('notifications.title')} className="absolute right-0 z-50 mt-2 w-80 max-w-[90vw] rounded-lg border bg-surface shadow-lg">
          <div className="flex items-center justify-between border-b px-3 py-2">
            <span className="font-semibold">{t('notifications.title')}</span>
            {unread > 0 && (
              <Button variant="ghost" size="sm" onClick={() => mark.all.mutate()}>
                {t('notifications.markAllRead')}
              </Button>
            )}
          </div>
          {inbox.isPending && <p className="p-3 text-sm text-muted-foreground">{t('common.loading')}</p>}
          {inbox.isSuccess && items.length === 0 && <p className="p-3 text-sm text-muted-foreground">{t('notifications.empty')}</p>}
          <NotificationList
            items={items}
            onOpen={(n) => {
              if (!n.read) mark.one.mutate(n.id);
              setOpen(false);
            }}
          />
          <Link to={allHref} className="block border-t px-3 py-2 text-sm font-medium underline" onClick={() => setOpen(false)}>
            {t('notifications.seeAll')}
          </Link>
        </div>
      )}
    </div>
  );
}
