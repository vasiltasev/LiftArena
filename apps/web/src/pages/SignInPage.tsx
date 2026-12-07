import type { ReactElement } from 'react';
import { zodResolver } from '@hookform/resolvers/zod';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { toast } from 'sonner';
import { z } from 'zod';
import { errorKey } from '@liftarena/shared/i18n';
import { emailSchema, requiredText } from '@liftarena/shared/validation';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { Label } from '@/components/ui/label';

/**
 * The form pattern every form follows: React Hook Form keeps field state without re-rendering on each keystroke,
 * a Zod schema from packages/shared checks it (the same rules mobile uses), and messages are error codes translated
 * like the API's. Login itself is #19, so submitting only says it isn't available yet.
 */
const signInSchema = z.object({
  email: emailSchema,
  password: requiredText(200),
});

type SignInForm = z.infer<typeof signInSchema>;

export default function SignInPage() {
  const { t } = useTranslation();
  const {
    register,
    handleSubmit,
    formState: { errors, isSubmitting },
  } = useForm<SignInForm>({ resolver: zodResolver(signInSchema), defaultValues: { email: '', password: '' } });

  const onSubmit = handleSubmit(() => {
    toast.info(t('auth.notAvailable'));
  });

  return (
    <section className="mx-auto flex max-w-md px-4 py-12">
      <Card className="w-full">
        <CardHeader>
          <CardTitle>
            <h1 className="text-2xl font-bold">{t('auth.signInTitle')}</h1>
          </CardTitle>
        </CardHeader>
        <CardContent>
          <form onSubmit={onSubmit} noValidate className="space-y-4">
            <Field id="email" label={t('auth.email')} error={errors.email?.message}>
              <Input id="email" type="email" autoComplete="email" {...invalid('email', errors.email)} {...register('email')} />
            </Field>
            <Field id="password" label={t('auth.password')} error={errors.password?.message}>
              <Input id="password" type="password" autoComplete="current-password" {...invalid('password', errors.password)} {...register('password')} />
            </Field>
            <Button type="submit" className="w-full" disabled={isSubmitting}>
              {t('common.signIn')}
            </Button>
          </form>
        </CardContent>
      </Card>
    </section>
  );
}

function Field({ id, label, error, children }: { id: string; label: string; error: string | undefined; children: ReactElement }) {
  const { t } = useTranslation();
  return (
    <div className="space-y-1.5">
      <Label htmlFor={id}>{label}</Label>
      {children}
      {error && (
        <p id={`${id}-error`} className="text-sm text-danger-text">
          {t(errorKey(error))}
        </p>
      )}
    </div>
  );
}

/** Screen readers announce the field as invalid and read its error message. */
function invalid(id: string, error: unknown) {
  return error ? { 'aria-invalid': true, 'aria-describedby': `${id}-error` } : {};
}
