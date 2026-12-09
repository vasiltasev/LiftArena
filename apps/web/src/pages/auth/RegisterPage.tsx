import { zodResolver } from '@hookform/resolvers/zod';
import { useMemo, useState } from 'react';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import { register as registerAccount } from '@liftarena/shared/api';
import type { Language } from '@liftarena/shared/i18n';
import { registerSchema, toApiPersonalDetails } from '@liftarena/shared/validation';
import { ErrorMessage } from '@/components/ErrorMessage';
import { applyFieldErrors } from '@/components/form';
import { Button } from '@/components/ui/button';
import { AuthCard } from './AuthCard';
import { registerFields as fields, RegisterFields, type RegisterForm } from './RegisterFields';

/**
 * Registration on the web: the same three groups as the mobile app's three steps (account · personal details ·
 * emergency contact), on one page because there is room. Validated with the same shared schema the API mirrors. After
 * success the API emails a confirmation link; signing in only works once it's clicked.
 */
export default function RegisterPage() {
  const { t, i18n } = useTranslation();
  const navigate = useNavigate();
  const [failure, setFailure] = useState<unknown>(null);
  const schema = useMemo(() => registerSchema(), []);

  const {
    register,
    handleSubmit,
    setError,
    formState: { errors, isSubmitting },
  } = useForm<RegisterForm>({
    resolver: zodResolver(schema),
    defaultValues: {
      email: '',
      password: '',
      firstName: '',
      lastName: '',
      phoneNumber: '+389',
      dateOfBirth: '',
      gender: '' as RegisterForm['gender'],
      preferredLanguage: i18n.language as Language,
      emergencyContactName: '',
      emergencyContactPhone: '',
    },
  });

  const onSubmit = handleSubmit(async (values) => {
    setFailure(null);
    try {
      await registerAccount({ email: values.email, password: values.password, ...toApiPersonalDetails(values) });
      void navigate(`/check-inbox?email=${encodeURIComponent(values.email)}`);
    } catch (error) {
      // A taken email isn't an error here: the server answers the same either way (so nobody can find out who is
      // registered) and emails the address's owner instead.
      if (!applyFieldErrors(error, setError, fields)) {
        setFailure(error);
      }
    }
  });

  return (
    <AuthCard title={t('auth.registerTitle')} description={t('auth.registerSubtitle')} wide>
      <form onSubmit={onSubmit} noValidate className="space-y-8">
        {failure !== null && <ErrorMessage error={failure} />}
        <RegisterFields register={register} errors={errors} />

        <Button type="submit" className="w-full" disabled={isSubmitting}>
          {t('auth.register')}
        </Button>
        <p className="text-center text-sm text-muted-foreground">
          {t('auth.haveAccount')}{' '}
          <Link to="/sign-in" className="font-medium text-foreground underline underline-offset-4">
            {t('common.signIn')}
          </Link>
        </p>
      </form>
    </AuthCard>
  );
}
