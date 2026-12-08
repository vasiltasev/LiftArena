import { zodResolver } from '@hookform/resolvers/zod';
import { useMutation } from '@tanstack/react-query';
import { CheckCircle2, Mail } from 'lucide-react';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useSearchParams } from 'react-router';
import { z } from 'zod';
import { resendConfirmation } from '@liftarena/shared/api';
import { emailSchema } from '@liftarena/shared/validation';
import { ErrorMessage } from '@/components/ErrorMessage';
import { describedBy, Field, Notice } from '@/components/form';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { AuthCard } from './AuthCard';

const schema = z.object({ email: emailSchema });

/**
 * After registration (or when sign-in says the email isn't confirmed, or a confirmation link has expired): "check
 * your inbox" with a resend button. Opened without an address (from an expired link), it asks for one. The API
 * answers resend the same way whether or not the address has an account, so the message is phrased "if".
 */
export default function CheckInboxPage() {
  const { t } = useTranslation();
  const [params] = useSearchParams();
  const knownEmail = params.get('email') ?? '';
  const resend = useMutation({ mutationFn: (email: string) => resendConfirmation({ email }), meta: { handlesErrors: true } });
  const {
    register,
    handleSubmit,
    getValues,
    formState: { errors },
  } = useForm<z.infer<typeof schema>>({ resolver: zodResolver(schema), defaultValues: { email: knownEmail } });

  const email = knownEmail || getValues('email');

  return (
    <AuthCard title={t('auth.checkInboxTitle')}>
      <form onSubmit={handleSubmit((values) => resend.mutate(values.email))} noValidate className="space-y-4">
        {knownEmail ? (
          <div className="flex items-start gap-3">
            <Mail aria-hidden className="mt-0.5 size-5 shrink-0 text-muted-foreground" />
            <p>{t('auth.checkInboxBody', { email: knownEmail })}</p>
          </div>
        ) : (
          <Field id="email" label={t('auth.email')} error={errors.email}>
            <Input id="email" type="email" autoComplete="email" {...describedBy('email', errors.email)} {...register('email')} />
          </Field>
        )}
        {knownEmail && <p className="text-sm text-muted-foreground">{t('auth.checkInboxSpam')}</p>}
        {resend.isSuccess && (
          <Notice tone="success" icon={<CheckCircle2 />}>
            <p>{t('auth.resent')}</p>
          </Notice>
        )}
        {resend.isError && <ErrorMessage error={resend.error} />}
        <div className="flex flex-col gap-2 sm:flex-row">
          <Button type="submit" variant="outline" disabled={resend.isPending}>
            {t('auth.resend')}
          </Button>
          <Button asChild>
            <Link to={`/sign-in${email ? `?email=${encodeURIComponent(email)}` : ''}`}>{t('auth.backToSignIn')}</Link>
          </Button>
        </div>
      </form>
    </AuthCard>
  );
}
