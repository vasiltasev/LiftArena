import { zodResolver } from '@hookform/resolvers/zod';
import { useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useSearchParams } from 'react-router';
import type { z } from 'zod';
import { ApiError, getGetMyGymsQueryOptions, login } from '@liftarena/shared/api';
import { signInSchema } from '@liftarena/shared/validation';
import { deviceName } from '@/auth/deviceName';
import { safeNext } from '@/auth/RequireAuth';
import { signIn } from '@/auth/useAuth';
import { ErrorMessage } from '@/components/ErrorMessage';
import { describedBy, Field, PasswordInput } from '@/components/form';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { worksAtDesk } from '@/gym/currentGym';
import { AuthCard } from './AuthCard';

type SignInForm = z.infer<typeof signInSchema>;

/**
 * Sign in. Wrong email and wrong password get the same message (the API never says which accounts exist). An
 * unconfirmed email gets a link to resend the confirmation. Afterwards: back to the page that asked for sign-in, or
 * the dashboard for owners, managers and front desk, or the account page for everyone else (members use the mobile
 * app; their web portal is Phase 5).
 */
export default function SignInPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [params] = useSearchParams();
  const [failure, setFailure] = useState<unknown>(null);
  const {
    register,
    handleSubmit,
    getValues,
    formState: { errors, isSubmitting },
  } = useForm<SignInForm>({ resolver: zodResolver(signInSchema), defaultValues: { email: params.get('email') ?? '', password: '' } });

  const onSubmit = handleSubmit(async (values) => {
    setFailure(null);
    try {
      signIn(await login({ ...values, deviceName: deviceName() }));
    } catch (error) {
      setFailure(error);
      return;
    }

    const next = params.get('next');
    if (next) {
      void navigate(safeNext(next, '/dashboard'), { replace: true });
      return;
    }
    const gyms = await queryClient.fetchQuery(getGetMyGymsQueryOptions()).catch(() => []);
    // Desk staff → dashboard; members → their portal (#208); nobody's gym yet → create one; others (trainers,
    // specialists, who work in the app) → account.
    const member = gyms.some((g) => g.roles.includes('Member'));
    void navigate(gyms.some(worksAtDesk) ? '/dashboard' : member ? '/me' : gyms.length === 0 ? '/setup/new' : '/dashboard/account', { replace: true });
  });

  const notConfirmed = failure instanceof ApiError && failure.code === 'identity.email_not_confirmed';

  return (
    <AuthCard title={t('auth.signInTitle')} description={t('auth.signInSubtitle')}>
      <form onSubmit={onSubmit} noValidate className="space-y-4">
        {failure !== null && <ErrorMessage error={failure} />}
        {notConfirmed && (
          <p className="text-sm">
            {t('auth.notConfirmedHint')}{' '}
            <Link className="font-medium underline underline-offset-4" to={`/check-inbox?email=${encodeURIComponent(getValues('email'))}`}>
              {t('auth.resend')}
            </Link>
          </p>
        )}
        <Field id="email" label={t('auth.email')} error={errors.email}>
          <Input id="email" type="email" autoComplete="email" {...describedBy('email', errors.email)} {...register('email')} />
        </Field>
        <Field id="password" label={t('auth.password')} error={errors.password}>
          <PasswordInput id="password" autoComplete="current-password" {...describedBy('password', errors.password)} {...register('password')} />
        </Field>
        <div className="flex justify-end">
          <Link to="/forgot-password" className="text-sm font-medium underline-offset-4 hover:underline">
            {t('auth.forgotPassword')}
          </Link>
        </div>
        <Button type="submit" className="w-full" disabled={isSubmitting}>
          {t('common.signIn')}
        </Button>
        <p className="text-center text-sm text-muted-foreground">
          {t('auth.noAccount')}{' '}
          <Link to="/register" className="font-medium text-foreground underline underline-offset-4">
            {t('auth.createAccount')}
          </Link>
        </p>
      </form>
    </AuthCard>
  );
}
