import { zodResolver } from '@hookform/resolvers/zod';
import { router, useLocalSearchParams } from 'expo-router';
import { useState } from 'react';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Pressable, Text } from 'react-native';
import type { z } from 'zod';
import { ApiError, login } from '@liftarena/shared/api';
import { signInSchema } from '@liftarena/shared/validation';
import { deviceName, signIn } from '@/auth/useAuth';
import { Button } from '@/components/Button';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Screen } from '@/components/Screen';
import { TextField } from '@/components/TextField';

type SignInForm = z.infer<typeof signInSchema>;

/**
 * Sign in. Same message for a wrong email and a wrong password (the API never reveals which accounts exist); an
 * unconfirmed email gets a way to resend the link. Afterwards the start screen decides: gym picker or the tabs.
 */
export default function SignIn() {
  const { t } = useTranslation();
  const params = useLocalSearchParams<{ email?: string }>();
  const [failure, setFailure] = useState<unknown>(null);
  const {
    control,
    handleSubmit,
    getValues,
    formState: { isSubmitting },
  } = useForm<SignInForm>({ resolver: zodResolver(signInSchema), defaultValues: { email: params.email ?? '', password: '' } });

  const submit = handleSubmit(async (values) => {
    setFailure(null);
    try {
      await signIn(await login({ ...values, deviceName: deviceName() }));
      router.replace('/');
    } catch (error) {
      setFailure(error);
    }
  });

  const notConfirmed = failure instanceof ApiError && failure.code === 'identity.email_not_confirmed';

  return (
    <Screen back title={t('auth.signInTitle')} subtitle={t('auth.signInSubtitle')}>
      {failure !== null && <ErrorMessage error={failure} />}
      {notConfirmed && (
        <Button variant="outline" onPress={() => router.push({ pathname: '/check-inbox', params: { email: getValues('email') } })}>
          {t('auth.resend')}
        </Button>
      )}
      <TextField control={control} name="email" label={t('auth.email')} keyboardType="email-address" autoCapitalize="none" autoComplete="email" textContentType="emailAddress" />
      <TextField control={control} name="password" label={t('auth.password')} password autoComplete="current-password" textContentType="password" onSubmitEditing={() => void submit()} />
      <Pressable accessibilityRole="link" onPress={() => router.push('/forgot-password')} className="min-h-10 justify-center self-end">
        <Text className="font-inter-medium text-base text-foreground underline">{t('auth.forgotPassword')}</Text>
      </Pressable>
      <Button onPress={() => void submit()} loading={isSubmitting}>
        {t('common.signIn')}
      </Button>
    </Screen>
  );
}
