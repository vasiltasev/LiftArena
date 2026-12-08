import { useMutation } from '@tanstack/react-query';
import { router, useLocalSearchParams } from 'expo-router';
import { CircleCheck, Mail } from 'lucide-react-native';
import { useTranslation } from 'react-i18next';
import { Text, View } from 'react-native';
import { resendConfirmation } from '@liftarena/shared/api';
import { Button } from '@/components/Button';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Notice, Screen } from '@/components/Screen';
import { useTheme } from '@/theme/ThemeProvider';

/**
 * "Check your inbox" after registering. The link in the email opens the web app's confirmation page (one link works on
 * any device); then the member signs in here.
 */
export default function CheckInbox() {
  const { t } = useTranslation();
  const { palette } = useTheme();
  const { email = '' } = useLocalSearchParams<{ email?: string }>();
  const resend = useMutation({ mutationFn: () => resendConfirmation({ email }) });

  return (
    <Screen title={t('auth.checkInboxTitle')}>
      <View className="flex-row items-start gap-3">
        <Mail size={22} color={palette['--color-text-secondary']} />
        <Text className="flex-1 font-inter text-base text-foreground">{t('auth.checkInboxBody', { email })}</Text>
      </View>
      <Text className="font-inter text-base text-muted-foreground">{t('auth.checkInboxSpam')}</Text>
      {resend.isSuccess && <Notice icon={<CircleCheck size={20} color={palette['--color-status-success-text']} />} text={t('auth.resent')} />}
      {resend.isError && <ErrorMessage error={resend.error} />}
      {email !== '' && (
        <Button variant="outline" loading={resend.isPending} onPress={() => resend.mutate()}>
          {t('auth.resend')}
        </Button>
      )}
      <Button onPress={() => router.replace({ pathname: '/sign-in', params: { email } })}>{t('auth.backToSignIn')}</Button>
    </Screen>
  );
}
