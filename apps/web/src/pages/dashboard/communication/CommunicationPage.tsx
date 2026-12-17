import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Ban, Flag, MessageSquare } from 'lucide-react';
import type { TFunction } from 'i18next';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import {
  blockConversation,
  readConversation,
  sendMessage,
  unblockConversation,
  useGetConversationMessages,
  useGetGymInbox,
  useGetReportedConversations,
  type ConversationResponse,
} from '@liftarena/shared/api';
import { formatDateTime, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Skeleton } from '@/components/Skeleton';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { useGymAccess } from '@/gym/useGymAccess';
import { useWatchInbox } from '@/live/live';
import { Announcements } from './Announcements';
import { cn } from 'cn';

type Tab = 'inbox' | 'reported' | 'announcements';

/**
 * Communication → Inbox (#186): conversations members started with the gym, answered by the desk as the gym, live; a
 * conversation can be closed for abuse (block). Managers also see conversations someone reported, read-only.
 */
export default function CommunicationPage() {
  const { t } = useTranslation();
  const access = useGymAccess();
  const gymId = access.gym?.gymId ?? '';
  const canAnswer = access.can('Inbox.Answer');
  const canModerate = access.can('Messages.Moderate');
  const canAnnounce = access.can('Announcements.Send');
  const [tab, setTab] = useState<Tab>('inbox');
  const [openId, setOpenId] = useState<string | null>(null);
  const inbox = useGetGymInbox(gymId, { query: { enabled: Boolean(gymId) && canAnswer } });
  const reported = useGetReportedConversations(gymId, { query: { enabled: Boolean(gymId) && canModerate } });
  useWatchInbox(canAnswer ? gymId : undefined);
  const list = (tab === 'inbox' ? inbox.data : reported.data) ?? [];
  const query = tab === 'inbox' ? inbox : reported;
  const open = list.find((c) => c.id === openId) ?? null;
  const unreadTotal = (inbox.data ?? []).reduce((sum, c) => sum + c.unread, 0);

  if (!access.isPending && !canAnswer && !canModerate && !canAnnounce) {
    return <p className="text-muted-foreground">{t('messages.notAllowed')}</p>;
  }

  return (
    <div className="mx-auto max-w-6xl space-y-4">
      <h1 className="font-heading text-2xl font-bold">{t('nav.communication')}</h1>
      <div className="flex gap-2" role="tablist">
        {canAnswer && (
          <Button role="tab" aria-selected={tab === 'inbox'} variant={tab === 'inbox' ? 'default' : 'secondary'} onClick={() => (setTab('inbox'), setOpenId(null))}>
            {unreadTotal > 0 ? t('messages.inboxCount', { count: unreadTotal }) : t('messages.inbox')}
          </Button>
        )}
        {canAnnounce && (
          <Button role="tab" aria-selected={tab === 'announcements'} variant={tab === 'announcements' ? 'default' : 'secondary'} onClick={() => setTab('announcements')}>
            {t('announcements.tab')}
          </Button>
        )}
        {canModerate && (
          <Button role="tab" aria-selected={tab === 'reported'} variant={tab === 'reported' ? 'default' : 'secondary'} onClick={() => (setTab('reported'), setOpenId(null))}>
            {t('messages.reported')}
          </Button>
        )}
      </div>
      {tab === 'announcements' && <Announcements gymId={gymId} />}
      {tab !== 'announcements' && (
        <>
      {query.isPending && (
        <div className="space-y-2" aria-busy>
          <Skeleton className="h-14 w-full" />
          <Skeleton className="h-14 w-full" />
        </div>
      )}
      {query.isError && <ErrorMessage error={query.error} onRetry={() => void query.refetch()} />}
      {query.isSuccess && list.length === 0 && (
        <p className="text-muted-foreground">{tab === 'inbox' ? t('messages.emptyInbox') : t('messages.noneReported')}</p>
      )}
      {list.length > 0 && (
        <div className="grid gap-4 md:grid-cols-[18rem_1fr]">
          <Card className="overflow-hidden p-0">
            <ul className="divide-y">
              {list.map((c) => (
                <li key={c.id}>
                  <button
                    type="button"
                    onClick={() => setOpenId(c.id)}
                    className={cn('flex w-full items-start gap-3 px-4 py-3 text-left hover:bg-muted', c.id === openId && 'bg-muted')}
                  >
                    <span className="min-w-0 flex-1">
                      <span className={cn('block truncate', c.unread > 0 && 'font-semibold')}>{title(c, t)}</span>
                      <span className="block truncate text-sm text-muted-foreground">{c.lastMessagePreview ?? ''}</span>
                    </span>
                    {c.unread > 0 && <Badge variant="info">{c.unread}</Badge>}
                  </button>
                </li>
              ))}
            </ul>
          </Card>
          {open ? (
            <ConversationView key={open.id} gymId={gymId} conversation={open} readOnly={tab === 'reported'} />
          ) : (
            <Card className="flex items-center justify-center gap-2 p-8 text-muted-foreground">
              <MessageSquare aria-hidden className="size-5" />
              {t('messages.pick')}
            </Card>
          )}
        </div>
      )}
        </>
      )}
    </div>
  );
}

const title = (c: ConversationResponse, t: TFunction) =>
  c.staff ? t('messages.between', { member: c.member.name, staff: c.staff.name }) : c.member.name;

function ConversationView({ gymId, conversation, readOnly }: { gymId: string; conversation: ConversationResponse; readOnly: boolean }) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const client = useQueryClient();
  const messages = useGetConversationMessages(gymId, conversation.id, { limit: 50 });
  const [text, setText] = useState('');
  const refresh = () => void client.invalidateQueries({ predicate: (q) => /\/(conversations|inbox)/.test(String(q.queryKey[0])) });
  const send = useMutation({
    mutationFn: () => sendMessage(gymId, conversation.id, { body: text }, { headers: { 'Idempotency-Key': crypto.randomUUID() } }),
    onSuccess: () => (setText(''), refresh()),
  });
  const block = useMutation({
    mutationFn: () => (conversation.blocked ? unblockConversation(gymId, conversation.id) : blockConversation(gymId, conversation.id)),
    onSuccess: refresh,
  });
  const unread = conversation.unread;
  useEffect(() => {
    if (!readOnly && unread > 0) void readConversation(gymId, conversation.id).then(refresh);
    // eslint-disable-next-line react-hooks/exhaustive-deps -- read once per new unread count
  }, [gymId, conversation.id, unread, readOnly]);
  const items = [...(messages.data?.items ?? [])].reverse();
  const zone = Intl.DateTimeFormat().resolvedOptions().timeZone;

  return (
    <Card className="flex flex-col gap-3 p-4">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div>
          <div className="font-semibold">{title(conversation, t)}</div>
          {conversation.reported && conversation.reportReason && (
            <div className="flex items-center gap-1 text-sm text-warning-text">
              <Flag aria-hidden className="size-4" />
              {t('messages.reportedBecause', { reason: conversation.reportReason })}
            </div>
          )}
        </div>
        <div className="flex gap-2">
          <Button variant="ghost" asChild>
            <Link to={`/dashboard/members/${conversation.member.gymUserId}`}>{t('messages.openMember')}</Link>
          </Button>
          {!readOnly && !conversation.staff && (
            <Button variant="ghost" disabled={block.isPending} onClick={() => block.mutate()}>
              <Ban aria-hidden className="size-4" />
              {conversation.blocked ? t('messages.unblock') : t('messages.block')}
            </Button>
          )}
        </div>
      </div>
      {messages.isError && <ErrorMessage error={messages.error} onRetry={() => void messages.refetch()} />}
      <ol className="flex max-h-[28rem] flex-col gap-2 overflow-y-auto" aria-label={t('messages.conversation')}>
        {items.map((m) => (
          <li key={m.id} className={cn('max-w-[80%] rounded-lg px-3 py-2', m.fromMember ? 'self-start bg-muted' : 'self-end bg-info-subtle')}>
            <div className="text-xs text-muted-foreground">
              {m.senderName} · {formatDateTime(m.sentAt, language, zone)}
              {m.editedAt ? ` · ${t('messages.edited')}` : ''}
            </div>
            <div className="whitespace-pre-wrap">{m.deleted ? <em className="text-muted-foreground">{t('messages.deleted')}</em> : m.body}</div>
          </li>
        ))}
      </ol>
      {conversation.blocked && <p className="text-sm text-muted-foreground">{t('messages.blockedNote')}</p>}
      {!readOnly && (
        <form
          className="flex gap-2"
          onSubmit={(e) => {
            e.preventDefault();
            if (text.trim()) send.mutate();
          }}
        >
          <textarea
            aria-label={t('messages.reply')}
            placeholder={t('messages.replyAsGym')}
            value={text}
            onChange={(e) => setText(e.target.value)}
            rows={2}
            className="min-h-16 flex-1 rounded-md border border-input bg-transparent px-3 py-2 text-base shadow-xs outline-none focus-visible:border-ring focus-visible:ring-[3px] focus-visible:ring-ring/50 md:text-sm dark:bg-input/30"
          />
          <Button type="submit" disabled={!text.trim() || send.isPending}>
            {t('messages.send')}
          </Button>
        </form>
      )}
    </Card>
  );
}
