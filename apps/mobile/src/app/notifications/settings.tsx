import { useQueryClient } from '@tanstack/react-query';
import { Moon } from 'lucide-react-native';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Switch, Text, View } from 'react-native';
import {
  getGetMyNotificationPreferencesQueryKey,
  useGetMyNotificationPreferences,
  useSetMyNotificationPreferences,
  type NotificationChannel,
} from '@liftarena/shared/api';
import { Button } from '@/components/Button';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Screen } from '@/components/Screen';
import { enablePush, pushSupported } from '@/notifications/push';
import { useTheme } from '@/theme/ThemeProvider';

/**
 * Notification settings (#165, #171): phone notifications are asked for here, never on first launch; then phone /
 * email per category (only those that can be turned off), and quiet hours explained.
 */
export default function NotificationSettings() {
  const { t } = useTranslation();
  const { palette } = useTheme();
  const queryClient = useQueryClient();
  const preferences = useGetMyNotificationPreferences();
  const save = useSetMyNotificationPreferences({
    mutation: { onSuccess: (data) => queryClient.setQueryData(getGetMyNotificationPreferencesQueryKey(), data) },
  });
  const [push, setPush] = useState<'idle' | 'enabled' | 'denied' | 'unsupported'>(pushSupported() ? 'idle' : 'unsupported');
  const [asking, setAsking] = useState(false);

  return (
    <Screen title={t('notifications.settings')} back>
      <Text className="font-inter text-base text-muted-foreground">{t('notifications.settingsIntro')}</Text>
      <View className="gap-2 rounded-xl border border-border bg-surface p-4">
        <Text className="font-inter text-base text-foreground">
          {push === 'enabled'
            ? t('notifications.pushEnabled')
            : push === 'denied'
              ? t('notifications.pushDenied')
              : push === 'unsupported'
                ? t('notifications.pushUnsupported')
                : t('notifications.pushOff')}
        </Text>
        {push === 'idle' && (
          <Button
            loading={asking}
            onPress={() => {
              setAsking(true);
              void enablePush()
                .then(setPush)
                .finally(() => setAsking(false));
            }}
          >
            {t('notifications.pushEnable')}
          </Button>
        )}
      </View>
      {preferences.isError && <ErrorMessage error={preferences.error} onRetry={() => void preferences.refetch()} />}
      {preferences.data?.map((p) => (
        <View key={p.category} className="gap-2 rounded-lg border border-border bg-surface p-3">
          <Text className="font-inter-semibold text-base text-foreground">{t(`notifications.categories.${p.category}`)}</Text>
          {(['Push', 'Email'] as NotificationChannel[]).map((channel) => {
            const c = p.channels.find((x) => x.channel === channel);
            if (!c) return null;
            const label = t(channel === 'Push' ? 'notifications.push' : 'notifications.email');
            return (
              <View key={channel} className="min-h-10 flex-row items-center justify-between">
                <Text className="font-inter text-base text-foreground">{label}</Text>
                <Switch
                  accessibilityLabel={`${t(`notifications.categories.${p.category}`)}: ${label}`}
                  value={c.enabled}
                  disabled={save.isPending}
                  onValueChange={(enabled) => save.mutate({ data: { changes: [{ category: p.category, channel, enabled }] } })}
                />
              </View>
            );
          })}
        </View>
      ))}
      <View className="flex-row gap-2">
        <Moon size={18} color={palette['--color-text-secondary']} />
        <Text className="flex-1 font-inter text-sm text-muted-foreground">{t('notifications.quietHours')}</Text>
      </View>
    </Screen>
  );
}
