import { router } from 'expo-router';
import { MessageSquare } from 'lucide-react-native';
import { useTranslation } from 'react-i18next';
import { Pressable, Text, View } from 'react-native';
import { useGetMyConversations } from '@liftarena/shared/api';
import { useTheme } from '@/theme/ThemeProvider';

/** Messages in the top bar (#186, no tab), with unread messages counted across my conversations; live hints refetch it. */
export function MessagesButton({ gymId }: { gymId: string | undefined }) {
  const { t } = useTranslation();
  const { palette } = useTheme();
  const conversations = useGetMyConversations(gymId ?? '', { query: { enabled: Boolean(gymId) } });
  const unread = (conversations.data ?? []).reduce((sum, c) => sum + c.unread, 0);
  const label = unread > 0 ? `${t('mobile.messages.open')}, ${t('mobile.messages.unread', { count: unread })}` : t('mobile.messages.open');
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={label}
      onPress={() => router.push('/messages')}
      className="min-h-10 min-w-10 items-center justify-center rounded-full border border-strong"
    >
      <MessageSquare size={20} color={palette['--color-text-primary']} />
      {unread > 0 && (
        <View className="absolute -right-1 -top-1 min-w-5 items-center rounded-full bg-danger px-1">
          <Text className="font-inter-semibold text-xs text-on-danger">{unread > 99 ? '99+' : unread}</Text>
        </View>
      )}
    </Pressable>
  );
}
