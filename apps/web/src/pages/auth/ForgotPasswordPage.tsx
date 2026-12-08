import { zodResolver } from '@hookform/resolvers/zod';
import { CheckCircle2 } from 'lucide-react';
import { useState } from 'react';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { z } from 'zod';
import { forgotPassword } from '@liftarena/shared/api';
import { emailSchema } from '@liftarena/shared/validation';
import { ErrorMessage } from '@/components/ErrorMessage';
import { describedBy, Field, Notice } from '@/components/form';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { AuthCard } from './AuthCard';

const schema = z.object({ email: emailSchema });

/** Asks for a reset link. Same answer for every address, so the page can't be used to find out who has an account. */
export default function ForgotPasswordPage() {
  const { t } = useTranslation();
  const [sentTo, setSentTo] = useState<string | null>(null);
  const [failure, setFailure] = useState<unknown>(null);
  const {
    register,
    handleSubmit,
    formState: { errors, isSubmitting },
  } = useForm<z.infer<typeof schema>>({ resolver: zodResolver(schema), defaultValues: { email: '' } });

  const onSubmit = handleSubmit(async ({ email }) => {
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
      <AuthCard title={t('auth.linkSentTitle')}>
        <div className="space-y-4">
          <Notice tone="success" icon={<CheckCircle2 />}>
            <p>{t('auth.linkSentBody', { email: sentTo })}</p>
          </Notice>
          <Button asChild variant="outline" className="w-full">
            <Link to="/sign-in">{t('auth.backToSignIn')}</Link>
          </Button>
        </div>
      </AuthCard>
    );
  }

  return (
    <AuthCard title={t('auth.forgotTitle')} description={t('auth.forgotBody')}>
      <form onSubmit={onSubmit} noValidate className="space-y-4">
        {failure !== null && <ErrorMessage error={failure} />}
        <Field id="email" label={t('auth.email')} error={errors.email}>
          <Input id="email" type="email" autoComplete="email" {...describedBy('email', errors.email)} {...register('email')} />
        </Field>
        <Button type="submit" className="w-full" disabled={isSubmitting}>
          {t('auth.sendLink')}
        </Button>
        <p className="text-center text-sm">
          <Link to="/sign-in" className="font-medium underline-offset-4 hover:underline">
            {t('auth.backToSignIn')}
          </Link>
        </p>
      </form>
    </AuthCard>
  );
}
