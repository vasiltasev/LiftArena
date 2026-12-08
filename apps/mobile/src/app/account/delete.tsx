import { zodResolver } from '@hookform/resolvers/zod';
import { useMutation } from '@tanstack/react-query';
import { TriangleAlert } from 'lucide-react-native';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Text, View } from 'react-native';
import { z } from 'zod';
import { ApiError, deleteMe } from '@liftarena/shared/api';
import { requiredText } from '@liftarena/shared/validation';
import { useSignOut } from '@/auth/useAuth';
import { Button } from '@/components/Button';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Screen } from '@/components/Screen';
import { TextField } from '@/components/TextField';
import { useTheme } from '@/theme/ThemeProvider';

const schema = z.object({ password: requiredText(128) });

/**
 * Delete account: explains what happens, asks for the password (checked by the API), and the button names the action
 * (DESIGN.md). A gym's only owner gets the API's explanation instead.
 */
export default function DeleteAccount() {
  const { t } = useTranslation();
  const { palette } = useTheme();
  const signOut = useSignOut();
  const { control, handleSubmit, setError } = useForm<z.infer<typeof schema>>({ resolver: zodResolver(schema), defaultValues: { password: '' } });

  const remove = useMutation({
    mutationFn: (password: string) => deleteMe({ password }),
    onSuccess: () => signOut(),
    onError: (error) => {
      if (error instanceof ApiError && error.code === 'identity.wrong_password') setError('password', { type: 'server', message: error.code });
    },
  });
  const showBanner = remove.isError && !(remove.error instanceof ApiError && remove.error.code === 'identity.wrong_password');

  return (
    <Screen back title={t('account.deleteAccount')}>
      <View className="flex-row items-start gap-3 rounded-lg bg-danger-subtle p-4">
        <TriangleAlert size={20} color={palette['--color-status-danger-text']} />
        <Text className="flex-1 font-inter text-base text-danger-text">{t('account.deleteWarning')}</Text>
      </View>
      {showBanner && <ErrorMessage error={remove.error} />}
      <TextField control={control} name="password" label={t('account.deleteConfirmLabel')} password autoComplete="current-password" />
      <Button variant="destructive" loading={remove.isPending} onPress={() => void handleSubmit(({ password }) => remove.mutate(password))()}>
        {t('account.deleteAccount')}
      </Button>
    </Screen>
  );
}
