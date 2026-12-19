import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { readConversation, sendMessage, startConversation, useGetConversationMessages, useGetMyConversations } from '@liftarena/shared/api';
import { formatTime, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Button } from '@/components/ui/button';
import { Card, CardContent } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { usePortalGym } from '@/portal/usePortalGym';
import { useGymZone } from './common';

const refresh = (client: ReturnType<typeof useQueryClient>) => void client.invalidateQueries({ predicate: (q) => String(q.queryKey[0]).includes('/conversations') });

/**
 * Messages (#208): the member's conversations with the gym's reception and their trainers, like the app's. New
 * messages arrive live (SignalR hints refetch /conversations, #186). Starting one is to the reception; trainers are
 * reached from the app's list of staff.
 */
export default function PortalMessages() {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const client = useQueryClient();
  const { gymId } = usePortalGym();
  const zone = useGymZone();
  const conversations = useGetMyConversations(gymId, { query: { enabled: Boolean(gymId) } });
  const [openId, setOpenId] = useState('');
  const open = openId || conversations.data?.[0]?.id || '';
  const messages = useGetConversationMessages(gymId, open, undefined, { query: { enabled: Boolean(open) } });
  const [text, setText] = useState('');
  const send = useMutation({ mutationFn: () => sendMessage(gymId, open, { body: text.trim() }), onSuccess: () => (setText(''), refresh(client)) });
  const start = useMutation({
    mutationFn: () => startConversation(gymId, { staffGymUserId: null, memberGymUserId: null }),
    onSuccess: (conversation) => (setOpenId(conversation.id), refresh(client)),
  });
  const unread = conversations.data?.find((c) => c.id === open)?.unread ?? 0;

  useEffect(() => {
    if (open && unread > 0) {
      void readConversation(gymId, open).then(() => refresh(client));
    }
  }, [client, gymId, open, unread]);

  const title = (c: { staff: { name: string } | null }) => c.staff?.name ?? t('portal.reception');
  const hasReception = (conversations.data ?? []).some((c) => !c.staff);

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h1 className="font-heading text-2xl font-bold">{t('portal.nav.messages')}</h1>
        {!hasReception && conversations.isSuccess && (
          <Button size="sm" disabled={start.isPending} onClick={() => start.mutate()}>
            {t('portal.writeReception')}
          </Button>
        )}
      </div>
      {(conversations.error ?? start.error) && <ErrorMessage error={conversations.error ?? start.error} />}
      {conversations.isSuccess && conversations.data.length === 0 && <p className="text-muted-foreground">{t('portal.noMessages')}</p>}
      {(conversations.data?.length ?? 0) > 0 && (
        <div className="grid gap-4 md:grid-cols-[18rem_1fr]">
          <Card className="p-0">
            <ul aria-label={t('portal.conversations')}>
              {conversations.data!.map((c) => (
                <li key={c.id}>
                  <button type="button" onClick={() => setOpenId(c.id)} className={`flex w-full items-center justify-between gap-2 border-b px-4 py-3 text-left ${c.id === open ? 'bg-muted' : ''}`}>
                    <span className="min-w-0">
                      <span className={`block ${c.unread ? 'font-semibold' : ''}`}>{title(c)}</span>
                      <span className="block truncate text-sm text-muted-foreground">{c.lastMessagePreview}</span>
                    </span>
                    {c.unread > 0 && <span className="rounded-full bg-primary px-2 text-xs font-bold text-primary-foreground">{c.unread}</span>}
                  </button>
                </li>
              ))}
            </ul>
          </Card>
          <Card>
            <CardContent className="flex flex-col gap-2 pt-6">
              {[...(messages.data?.items ?? [])].reverse().map((m) => (
                <div key={m.id} className={`max-w-[80%] rounded-xl px-3 py-2 text-sm ${m.mine ? 'self-end bg-primary text-primary-foreground' : 'self-start bg-muted'}`}>
                  {!m.mine && <p className="text-xs font-semibold">{m.senderName}</p>}
                  <p>{m.deleted ? t('portal.deleted') : m.body}</p>
                  <p className="text-right text-[10px] opacity-70">{formatTime(m.sentAt, language, zone)}</p>
                </div>
              ))}
              {send.isError && <ErrorMessage error={send.error} />}
              <form
                className="mt-2 flex gap-2"
                onSubmit={(e) => {
                  e.preventDefault();
                  if (text.trim()) send.mutate();
                }}
              >
                <Input aria-label={t('portal.writeMessage')} placeholder={t('portal.writeMessage')} value={text} onChange={(e) => setText(e.target.value)} maxLength={2000} />
                <Button type="submit" disabled={!text.trim() || send.isPending}>
                  {t('portal.send')}
                </Button>
              </form>
            </CardContent>
          </Card>
        </div>
      )}
    </div>
  );
}
