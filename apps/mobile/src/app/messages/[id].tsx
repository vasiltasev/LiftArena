import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useLocalSearchParams } from 'expo-router';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ActivityIndicator, Pressable, Text, TextInput, View } from 'react-native';
import {
  blockConversation,
  readConversation,
  reportConversation,
  sendMessage,
  unblockConversation,
  useGetConversationMessages,
  useGetMyConversations,
} from '@liftarena/shared/api';
import { formatTime, type Language } from '@liftarena/shared/format';
import { Button } from '@/components/Button';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Screen } from '@/components/Screen';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { useAppView } from '@/staff/view';
import { useTheme } from '@/theme/ThemeProvider';
import { otherSide } from '@/messages/otherSide';

/**
 * One conversation (#186): messages oldest to newest, "Seen" under my last message once the other side read it, writing
 * (one Idempotency-Key per message), and live updates (MessageReceived / MessageRead hints refetch). A trainer can close a
 * conversation for abuse (block); either side can report it to the managers.
 */
export default function Conversation() {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const { id } = useLocalSearchParams<{ id: string }>();
  const { gym } = useSelectedGym();
  const { palette } = useTheme();
  const { gymUserId } = useAppView();
  const gymId = gym?.id ?? '';
  const client = useQueryClient();
  const conversation = useGetMyConversations(gymId, { query: { enabled: Boolean(gym) } }).data?.find((c) => c.id === id);
  const messages = useGetConversationMessages(gymId, id, { limit: 50 }, { query: { enabled: Boolean(gym) } });
  const [text, setText] = useState('');
  const [reporting, setReporting] = useState<string | null>(null);
  const refresh = () => void client.invalidateQueries({ predicate: (q) => /\/(conversations|inbox)/.test(String(q.queryKey[0])) });
  const send = useMutation({
    mutationFn: (body: string) => sendMessage(gymId, id, { body }, { headers: { 'Idempotency-Key': `${Date.now()}-${Math.random().toString(36).slice(2)}` } }),
    onSuccess: () => (setText(''), refresh()),
  });
  const block = useMutation({ mutationFn: () => (conversation?.blocked ? unblockConversation(gymId, id) : blockConversation(gymId, id)), onSuccess: refresh });
  const report = useMutation({ mutationFn: (reason: string) => reportConversation(gymId, id, { reason }), onSuccess: () => (setReporting(null), refresh()) });
  const unread = conversation?.unread ?? 0;
  useEffect(() => {
    if (gymId && unread > 0) void readConversation(gymId, id).then(refresh);
    // eslint-disable-next-line react-hooks/exhaustive-deps -- once per new unread count
  }, [gymId, id, unread]);
  const zone = Intl.DateTimeFormat().resolvedOptions().timeZone;
  const items = [...(messages.data?.items ?? [])].reverse();
  const lastMine = [...items].reverse().find((m) => m.mine);
  const seen = lastMine && messages.data?.otherSideReadAt && messages.data.otherSideReadAt >= lastMine.sentAt;
  const iAmStaff = conversation?.staff?.gymUserId === gymUserId;
  const blockedForMe = conversation?.blocked && !iAmStaff;

  return (
    <Screen back title={conversation ? otherSide(conversation, gym?.name ?? '', t, gymUserId) : ' '}>
      {messages.isPending && <ActivityIndicator color={palette['--brand-primary']} />}
      {messages.isError && <ErrorMessage error={messages.error} onRetry={() => void messages.refetch()} />}
      {messages.isSuccess && items.length === 0 && <Text className="font-inter text-base text-muted-foreground">{t('mobile.messages.empty')}</Text>}
      <View className="gap-2">
        {items.map((m) => (
          <View key={m.id} className={`max-w-[85%] rounded-lg px-3 py-2 ${m.mine ? 'self-end bg-info-subtle' : 'self-start bg-muted'}`}>
            {!m.mine && <Text className="font-inter-medium text-xs text-muted-foreground">{m.senderName}</Text>}
            <Text className="font-inter text-base text-foreground">{m.deleted ? t('mobile.messages.deleted') : m.body}</Text>
            <Text className="font-inter text-xs text-muted-foreground">
              {formatTime(m.sentAt, language, zone)}
              {m.editedAt ? ` · ${t('mobile.messages.edited')}` : ''}
              {m.id === lastMine?.id && seen ? ` · ${t('mobile.messages.seen')}` : ''}
            </Text>
          </View>
        ))}
      </View>
      {send.isError && <ErrorMessage error={send.error} />}
      {blockedForMe ? (
        <Text className="rounded-md bg-muted p-3 font-inter text-sm text-muted-foreground">{t('mobile.messages.blocked')}</Text>
      ) : (
        <View className="flex-row items-end gap-2">
          <TextInput
            accessibilityLabel={t('mobile.messages.write')}
            placeholder={t('mobile.messages.write')}
            placeholderTextColor={palette['--color-text-secondary']}
            value={text}
            onChangeText={setText}
            multiline
            className="min-h-12 flex-1 rounded-md border border-strong bg-surface px-3 py-2 font-inter text-base text-foreground"
          />
          <Pressable
            accessibilityRole="button"
            disabled={!text.trim() || send.isPending}
            onPress={() => send.mutate(text)}
            className="h-12 items-center justify-center rounded-md bg-primary px-4"
          >
            <Text className="font-inter-semibold text-base text-primary-foreground">{t('mobile.messages.send')}</Text>
          </Pressable>
        </View>
      )}
      {iAmStaff && (
        <Button variant="outline" loading={block.isPending} onPress={() => block.mutate()}>
          {conversation?.blocked ? t('mobile.messages.unblock') : t('mobile.messages.block')}
        </Button>
      )}
      {reporting === null ? (
        <Button variant="destructive" onPress={() => setReporting('')}>
          {t('mobile.messages.report')}
        </Button>
      ) : (
        <View className="gap-2">
          <TextInput
            accessibilityLabel={t('mobile.messages.reportReason')}
            placeholder={t('mobile.messages.reportReason')}
            placeholderTextColor={palette['--color-text-secondary']}
            value={reporting}
            onChangeText={setReporting}
            className="min-h-12 rounded-md border border-strong bg-surface px-3 font-inter text-base text-foreground"
          />
          {report.isError && <ErrorMessage error={report.error} />}
          <Button variant="destructive" loading={report.isPending} disabled={!reporting.trim()} onPress={() => report.mutate(reporting)}>
            {t('mobile.messages.sendReport')}
          </Button>
        </View>
      )}
      {report.isSuccess && <Text className="font-inter text-sm text-muted-foreground">{t('mobile.messages.reported')}</Text>}
    </Screen>
  );
}
