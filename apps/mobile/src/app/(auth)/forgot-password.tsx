import { zodResolver } from '@hookform/resolvers/zod';
import { router } from 'expo-router';
import { CircleCheck } from 'lucide-react-native';
import { useState } from 'react';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { z } from 'zod';
import { forgotPassword } from '@liftarena/shared/api';
import { emailSchema } from '@liftarena/shared/validation';
import { Button } from '@/components/Button';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Notice, Screen } from '@/components/Screen';
import { TextField } from '@/components/TextField';
import { useTheme } from '@/theme/ThemeProvider';

const schema = z.object({ email: emailSchema });

/**
 * Asks for a reset link (same answer for every address). The link opens the web app's reset page, where the new
 * password is chosen; every device is then logged out, this phone included.
 */
export default function ForgotPassword() {
  const { t } = useTranslation();
  const { palette } = useTheme();
  const [sentTo, setSentTo] = useState<string | null>(null);
  const [failure, setFailure] = useState<unknown>(null);
  const {
    control,
    handleSubmit,
    formState: { isSubmitting },
  } = useForm<z.infer<typeof schema>>({ resolver: zodResolver(schema), defaultValues: { email: '' } });

  const submit = handleSubmit(async ({ email }) => {
    setFailure(null);
    try {
      await forgotPassword({ email });
      setSentTo(email);
    } catch (error) {
      setFailure(error);
    }
  });

  if (sentTo) {
    return (
      <Screen back title={t('auth.linkSentTitle')}>
        <Notice icon={<CircleCheck size={20} color={palette['--color-status-success-text']} />} text={t('auth.linkSentBody', { email: sentTo })} />
        <Button onPress={() => router.replace({ pathname: '/sign-in', params: { email: sentTo } })}>{t('auth.backToSignIn')}</Button>
      </Screen>
    );
  }

  return (
    <Screen back title={t('auth.forgotTitle')} subtitle={t('auth.forgotBody')}>
      {failure !== null && <ErrorMessage error={failure} />}
      <TextField control={control} name="email" label={t('auth.email')} keyboardType="email-address" autoCapitalize="none" autoComplete="email" onSubmitEditing={() => void submit()} />
      <Button onPress={() => void submit()} loading={isSubmitting}>
        {t('auth.sendLink')}
      </Button>
    </Screen>
  );
}
