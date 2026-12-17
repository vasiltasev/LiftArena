import type { NotificationResponse } from '@liftarena/shared/api';
import { formatDateTime, type Language } from '@liftarena/shared/format';
import { useTranslation } from 'react-i18next';
import { useNavigate } from 'react-router';
import { cn } from 'cn';
import { webLinkFor } from './useInbox';

const timeZone = Intl.DateTimeFormat().resolvedOptions().timeZone;

/** Rows of the inbox: unread ones bold with a dot and a tint (never colour alone, DESIGN.md). */
export function NotificationList({ items, onOpen }: { items: NotificationResponse[]; onOpen: (n: NotificationResponse) => void }) {
  const { t, i18n } = useTranslation();
  const navigate = useNavigate();
  return (
    <ul className="divide-y">
      {items.map((n) => (
        <li key={n.id}>
          <button
            type="button"
            className={cn('flex w-full gap-3 px-3 py-3 text-left hover:bg-muted', !n.read && 'bg-primary/5')}
            onClick={() => {
              onOpen(n);
              const to = webLinkFor(n.link);
              if (to) void navigate(to);
            }}
          >
            <span aria-hidden className={cn('mt-1.5 size-2 shrink-0 rounded-full', n.read ? 'bg-transparent' : 'bg-primary')} />
            <span className="min-w-0 flex-1">
              <span className={cn('block', n.read ? 'font-medium' : 'font-bold')}>
                {n.title}
                {!n.read && <span className="sr-only"> ({t('notifications.newBadge')})</span>}
              </span>
              <span className="block text-sm text-muted-foreground">{n.body}</span>
              <span className="block text-xs text-muted-foreground">{formatDateTime(n.createdAt, i18n.language as Language, timeZone)}</span>
            </span>
          </button>
        </li>
      ))}
    </ul>
  );
}
