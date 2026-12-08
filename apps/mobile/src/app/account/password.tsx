import { zodResolver } from '@hookform/resolvers/zod';
import { useMutation } from '@tanstack/react-query';
import { CircleCheck } from 'lucide-react-native';
import { useForm, type Path } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import type { z } from 'zod';
import { ApiError, changePassword } from '@liftarena/shared/api';
import { changePasswordSchema, fieldErrorCodes } from '@liftarena/shared/validation';
import { Button } from '@/components/Button';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Notice, Screen } from '@/components/Screen';
import { TextField } from '@/components/TextField';
import { useTheme } from '@/theme/ThemeProvider';

type PasswordForm = z.infer<typeof changePasswordSchema>;

/** Change password; the API logs out every other device, this phone stays signed in. */
export default function Password() {
  const { t } = useTranslation();
  const { palette } = useTheme();
  const { control, handleSubmit, setError, reset } = useForm<PasswordForm>({
    resolver: zodResolver(changePasswordSchema),
    defaultValues: { currentPassword: '', newPassword: '' },
  });

  const save = useMutation({
    mutationFn: (values: PasswordForm) => changePassword(values),
    onSuccess: () => reset(),
    onError: (error) => {
      if (error instanceof ApiError && error.code === 'identity.wrong_password') {
        setError('currentPassword', { type: 'server', message: error.code });
      } else if (error instanceof ApiError) {
        for (const [field, code] of Object.entries(fieldErrorCodes(error.fieldErrors))) setError(field as Path<PasswordForm>, { type: 'server', message: code });
      }
    },
  });

  const showBanner =
    save.isError && !(save.error instanceof ApiError && (save.error.code === 'identity.wrong_password' || Object.keys(save.error.fieldErrors).length > 0));

  return (
    <Screen back title={t('account.changePassword')}>
      {save.isSuccess && <Notice icon={<CircleCheck size={20} color={palette['--color-status-success-text']} />} text={t('account.passwordChanged')} />}
      {showBanner && <ErrorMessage error={save.error} />}
      <TextField control={control} name="currentPassword" label={t('account.currentPassword')} password autoComplete="current-password" textContentType="password" />
      <TextField control={control} name="newPassword" label={t('auth.newPassword')} hint={t('auth.passwordHint')} password autoComplete="new-password" textContentType="newPassword" />
      <Button onPress={() => void handleSubmit((values) => save.mutate(values))()} loading={save.isPending}>
        {t('account.changePassword')}
      </Button>
    </Screen>
  );
}
