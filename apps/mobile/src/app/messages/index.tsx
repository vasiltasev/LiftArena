import { router } from 'expo-router';
import { ChevronRight } from 'lucide-react-native';
import { useTranslation } from 'react-i18next';
import { ActivityIndicator, Pressable, Text, View } from 'react-native';
import { useGetMyConversations } from '@liftarena/shared/api';
import { Button } from '@/components/Button';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Screen } from '@/components/Screen';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { otherSide } from '@/messages/otherSide';
import { useAppView } from '@/staff/view';
import { useTheme } from '@/theme/ThemeProvider';

/** My conversations at this gym (#186): with the gym, with trainers / specialists, or (staff) with members. */
export default function Messages() {
  const { t } = useTranslation();
  const { gym } = useSelectedGym();
  const { palette } = useTheme();
  const list = useGetMyConversations(gym?.id ?? '', { query: { enabled: Boolean(gym) } });
  const { gymUserId } = useAppView();

  return (
    <Screen back title={t('mobile.messages.title')} subtitle={gym?.name}>
      <Button onPress={() => router.push('/messages/new')}>{`+ ${t('mobile.messages.new')}`}</Button>
      {list.isPending && <ActivityIndicator color={palette['--brand-primary']} />}
      {list.isError && <ErrorMessage error={list.error} onRetry={() => void list.refetch()} />}
      {list.isSuccess && list.data.length === 0 && <Text className="font-inter text-base text-muted-foreground">{t('mobile.messages.none')}</Text>}
      {(list.data ?? []).length > 0 && (
        <View className="overflow-hidden rounded-lg border border-border bg-surface">
          {list.data!.map((c) => (
            <Pressable
              key={c.id}
              accessibilityRole="button"
              onPress={() => router.push({ pathname: '/messages/[id]', params: { id: c.id } })}
              className="flex-row items-center gap-3 border-b border-border px-4 py-3"
            >
              <View className="flex-1">
                <Text className={`text-base text-foreground ${c.unread > 0 ? 'font-inter-semibold' : 'font-inter'}`}>{otherSide(c, gym?.name ?? '', t, gymUserId)}</Text>
                <Text className="font-inter text-sm text-muted-foreground" numberOfLines={1}>
                  {c.lastMessagePreview ?? ''}
                </Text>
              </View>
              {c.unread > 0 && (
                <View className="min-w-6 items-center rounded-full bg-info px-2">
                  <Text className="font-inter-semibold text-xs text-on-info">{c.unread}</Text>
                </View>
              )}
              <ChevronRight size={20} color={palette['--color-text-secondary']} />
            </Pressable>
          ))}
        </View>
      )}
    </Screen>
  );
}
