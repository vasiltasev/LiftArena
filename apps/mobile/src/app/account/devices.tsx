import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Smartphone } from 'lucide-react-native';
import { useTranslation } from 'react-i18next';
import { Text, View } from 'react-native';
import { getGetMySessionsQueryKey, logoutAll, revokeMySession, useGetMySessions } from '@liftarena/shared/api';
import { formatDateTime, type Language } from '@liftarena/shared/format';
import { useSignOut } from '@/auth/useAuth';
import { Button } from '@/components/Button';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Screen } from '@/components/Screen';
import { useTheme } from '@/theme/ThemeProvider';

const timeZone = Intl.DateTimeFormat().resolvedOptions().timeZone;

/** Logged-in devices: log out one (its refresh token stops working at once), or every device including this one. */
export default function Devices() {
  const { t, i18n } = useTranslation();
  const { palette } = useTheme();
  const queryClient = useQueryClient();
  const signOut = useSignOut();
  const sessions = useGetMySessions();

  const revoke = useMutation({
    mutationFn: (id: string) => revokeMySession(id),
    onSuccess: () => void queryClient.invalidateQueries({ queryKey: getGetMySessionsQueryKey() }),
  });
  const everywhere = useMutation({ mutationFn: () => logoutAll(), onSuccess: () => signOut() });

  return (
    <Screen back title={t('account.devices')} subtitle={t('account.devicesHint')}>
      {sessions.isError && <ErrorMessage error={sessions.error} onRetry={() => void sessions.refetch()} />}
      {revoke.isError && <ErrorMessage error={revoke.error} />}
      {sessions.data?.map((session) => (
        <View key={session.id} className="gap-3 rounded-lg border border-border bg-surface p-4">
          <View className="flex-row items-start gap-3">
            <Smartphone size={22} color={palette['--color-text-secondary']} />
            <View className="flex-1 gap-1">
              <Text className="font-inter-semibold text-base text-foreground">{session.deviceName}</Text>
              {session.current && (
                <View className="self-start rounded-full bg-success-subtle px-2 py-0.5">
                  <Text className="font-inter-medium text-xs text-success-text">{t('account.thisDevice')}</Text>
                </View>
              )}
              <Text className="font-inter text-sm text-muted-foreground">
                {t('account.lastUsed', { time: formatDateTime(session.lastUsedAt, i18n.language as Language, timeZone) })}
              </Text>
            </View>
          </View>
          {!session.current && (
            <Button variant="outline" loading={revoke.isPending && revoke.variables === session.id} onPress={() => revoke.mutate(session.id)}>
              {t('account.logOutDevice')}
            </Button>
          )}
        </View>
      ))}
      {sessions.data && sessions.data.every((session) => session.current) && (
        <Text className="font-inter text-base text-muted-foreground">{t('account.noOtherDevices')}</Text>
      )}
      {sessions.data && (
        <Button variant="destructive" loading={everywhere.isPending} onPress={() => everywhere.mutate()}>
          {t('account.logOutEverywhere')}
        </Button>
      )}
    </Screen>
  );
}
