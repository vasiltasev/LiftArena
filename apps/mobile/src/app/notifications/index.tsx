import { router } from 'expo-router';
import { Settings } from 'lucide-react-native';
import { useTranslation } from 'react-i18next';
import { Pressable, Text, View } from 'react-native';
import { formatDateTime, type Language } from '@liftarena/shared/format';
import { Button } from '@/components/Button';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Screen } from '@/components/Screen';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { useInbox, useMarkRead, useUnreadCount } from '@/notifications/inbox';
import { routeFor } from '@/notifications/push';
import { useTheme } from '@/theme/ThemeProvider';

const timeZone = Intl.DateTimeFormat().resolvedOptions().timeZone;

/** The inbox (#171): unread bold with a dot and a tint; a tap marks it read and opens what it's about. */
export default function NotificationsScreen() {
  const { t, i18n } = useTranslation();
  const { palette } = useTheme();
  const { gym } = useSelectedGym();
  const inbox = useInbox(gym?.id);
  const unread = useUnreadCount(gym?.id);
  const mark = useMarkRead(gym?.id);
  const items = inbox.data?.pages.flatMap((p) => p.items) ?? [];

  return (
    <Screen title={t('notifications.title')} back>
      <View className="flex-row flex-wrap items-center justify-between gap-2">
        <Pressable accessibilityRole="button" onPress={() => router.push('/notifications/settings')} className="min-h-10 flex-row items-center gap-2">
          <Settings size={18} color={palette['--color-text-secondary']} />
          <Text className="font-inter-medium text-sm text-foreground">{t('notifications.settings')}</Text>
        </Pressable>
        {unread > 0 && (
          <Pressable accessibilityRole="button" onPress={() => mark.all.mutate()} className="min-h-10 justify-center">
            <Text className="font-inter-medium text-sm text-foreground underline">{t('notifications.markAllRead')}</Text>
          </Pressable>
        )}
      </View>
      {inbox.isPending && <Text className="font-inter text-base text-muted-foreground">{t('common.loading')}</Text>}
      {inbox.isError && <ErrorMessage error={inbox.error} onRetry={() => void inbox.refetch()} />}
      {inbox.isSuccess && items.length === 0 && <Text className="font-inter text-base text-muted-foreground">{t('notifications.empty')}</Text>}
      {items.map((n) => (
        <Pressable
          key={n.id}
          accessibilityRole="button"
          accessibilityLabel={`${n.read ? '' : `${t('notifications.newBadge')}: `}${n.title}. ${n.body}`}
          onPress={() => {
            if (!n.read) mark.one.mutate(n.id);
            const to = routeFor(n.link ?? undefined);
            if (to) router.push(to);
          }}
          className={`flex-row gap-3 rounded-lg border border-border p-3 ${n.read ? 'bg-surface' : 'bg-muted'}`}
        >
          <View className={`mt-1.5 size-2 rounded-full ${n.read ? 'bg-transparent' : 'bg-primary'}`} />
          <View className="flex-1">
            <Text className={`text-base text-foreground ${n.read ? 'font-inter-medium' : 'font-inter-bold'}`}>{n.title}</Text>
            <Text className="font-inter text-sm text-muted-foreground">{n.body}</Text>
            <Text className="font-inter text-xs text-muted-foreground">{formatDateTime(n.createdAt, i18n.language as Language, timeZone)}</Text>
          </View>
        </Pressable>
      ))}
      {inbox.hasNextPage && (
        <Button variant="outline" loading={inbox.isFetchingNextPage} onPress={() => void inbox.fetchNextPage()}>
          {t('notifications.loadMore')}
        </Button>
      )}
    </Screen>
  );
}
