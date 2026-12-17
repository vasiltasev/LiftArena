import { router } from 'expo-router';
import { Bell } from 'lucide-react-native';
import { useTranslation } from 'react-i18next';
import { Pressable, Text, View } from 'react-native';
import { useUnreadCount } from '@/notifications/inbox';
import { useTheme } from '@/theme/ThemeProvider';

/** 🔔 with a live unread badge (#171): `NotificationCreated` hints refetch the count. */
export function NotificationBell({ gymId }: { gymId: string | undefined }) {
  const { t } = useTranslation();
  const { palette } = useTheme();
  const unread = useUnreadCount(gymId);
  const label = unread > 0 ? `${t('notifications.open')}, ${t('notifications.unread', { count: unread })}` : t('notifications.open');
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={label}
      onPress={() => router.push('/notifications')}
      className="min-h-10 min-w-10 items-center justify-center self-end rounded-full border border-strong"
    >
      <Bell size={20} color={palette['--color-text-primary']} />
      {unread > 0 && (
        <View className="absolute -right-1 -top-1 min-w-5 items-center rounded-full bg-danger px-1">
          <Text className="font-inter-semibold text-xs text-on-danger">{unread > 99 ? '99+' : unread}</Text>
        </View>
      )}
    </Pressable>
  );
}
