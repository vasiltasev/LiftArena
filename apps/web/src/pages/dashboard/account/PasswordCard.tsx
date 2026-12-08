import { zodResolver } from '@hookform/resolvers/zod';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { toast } from 'sonner';
import type { z } from 'zod';
import { ApiError, changePassword, getGetMySessionsQueryKey } from '@liftarena/shared/api';
import { changePasswordSchema } from '@liftarena/shared/validation';
import { ErrorMessage } from '@/components/ErrorMessage';
import { applyFieldErrors, describedBy, Field, PasswordInput } from '@/components/form';
import { Button } from '@/components/ui/button';
import { SectionCard } from './SectionCard';

type PasswordForm = z.infer<typeof changePasswordSchema>;

/** Change password. The API logs out every other device; this one stays signed in. */
export function PasswordCard() {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const {
    register,
    handleSubmit,
    setError,
    reset,
    formState: { errors },
  } = useForm<PasswordForm>({ resolver: zodResolver(changePasswordSchema), defaultValues: { currentPassword: '', newPassword: '' } });

  const save = useMutation({
    mutationFn: (values: PasswordForm) => changePassword(values),
    meta: { handlesErrors: true },
    onSuccess: () => {
      reset();
      toast.success(t('account.passwordChanged'));
      void queryClient.invalidateQueries({ queryKey: getGetMySessionsQueryKey() });
    },
    onError: (error) => {
      // A wrong current password is reported on that field, not as a banner.
      if (error instanceof ApiError && error.code === 'identity.wrong_password') {
        setError('currentPassword', { type: 'server', message: error.code });
      } else {
        applyFieldErrors(error, setError, ['currentPassword', 'newPassword']);
      }
    },
  });

  const showBanner =
    save.isError && !(save.error instanceof ApiError && (save.error.code === 'identity.wrong_password' || Object.keys(save.error.fieldErrors).length > 0));

  return (
    <SectionCard title={t('account.security')}>
      <form onSubmit={handleSubmit((values) => save.mutate(values))} noValidate className="max-w-md space-y-4">
        {showBanner && <ErrorMessage error={save.error} />}
        <Field id="currentPassword" label={t('account.currentPassword')} error={errors.currentPassword}>
          <PasswordInput id="currentPassword" autoComplete="current-password" {...describedBy('currentPassword', errors.currentPassword)} {...register('currentPassword')} />
        </Field>
        <Field id="newPassword" label={t('auth.newPassword')} error={errors.newPassword} hint={t('auth.passwordHint')}>
          <PasswordInput id="newPassword" autoComplete="new-password" {...describedBy('newPassword', errors.newPassword, true)} {...register('newPassword')} />
        </Field>
        <Button type="submit" disabled={save.isPending}>
          {t('account.changePassword')}
        </Button>
      </form>
    </SectionCard>
  );
}
