import { zodResolver } from '@hookform/resolvers/zod';
import { useState } from 'react';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useSearchParams } from 'react-router';
import { toast } from 'sonner';
import type { z } from 'zod';
import { resetPassword } from '@liftarena/shared/api';
import { resetPasswordSchema } from '@liftarena/shared/validation';
import { endSession } from '@/auth/session';
import { ErrorMessage } from '@/components/ErrorMessage';
import { applyFieldErrors, describedBy, Field, PasswordInput } from '@/components/form';
import { Button } from '@/components/ui/button';
import { AuthCard } from './AuthCard';

/**
 * Opened from the reset email: /reset-password?userId=...&token=... The API logs out every device after a reset, so
 * this browser forgets its tokens too and the person signs in with the new password.
 */
export default function ResetPasswordPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const [params] = useSearchParams();
  const userId = params.get('userId');
  const token = params.get('token');
  const [failure, setFailure] = useState<unknown>(null);
  const {
    register,
    handleSubmit,
    setError,
    formState: { errors, isSubmitting },
  } = useForm<z.infer<typeof resetPasswordSchema>>({ resolver: zodResolver(resetPasswordSchema), defaultValues: { newPassword: '' } });

  if (!userId || !token) {
    return (
      <AuthCard title={t('auth.resetTitle')}>
        <div className="space-y-4">
          <p>{t('auth.linkMissing')}</p>
          <Button asChild variant="outline">
            <Link to="/forgot-password">{t('auth.sendLink')}</Link>
          </Button>
        </div>
      </AuthCard>
    );
  }

  const onSubmit = handleSubmit(async ({ newPassword }) => {
    setFailure(null);
    try {
      await resetPassword({ userId, token, newPassword });
    } catch (error) {
      if (!applyFieldErrors(error, setError, ['newPassword'])) {
        setFailure(error);
      }
      return;
    }
    endSession();
    toast.success(t('auth.passwordReset'));
    void navigate('/sign-in', { replace: true });
  });

  return (
    <AuthCard title={t('auth.resetTitle')} description={t('auth.resetBody')}>
      <form onSubmit={onSubmit} noValidate className="space-y-4">
        {failure !== null && (
          <div className="space-y-2">
            <ErrorMessage error={failure} />
            <Link to="/forgot-password" className="text-sm font-medium underline underline-offset-4">
              {t('auth.sendLink')}
            </Link>
          </div>
        )}
        <Field id="newPassword" label={t('auth.newPassword')} error={errors.newPassword} hint={t('auth.passwordHint')}>
          <PasswordInput id="newPassword" autoComplete="new-password" {...describedBy('newPassword', errors.newPassword, true)} {...register('newPassword')} />
        </Field>
        <Button type="submit" className="w-full" disabled={isSubmitting}>
          {t('auth.setPassword')}
        </Button>
      </form>
    </AuthCard>
  );
}
