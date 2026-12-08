import { zodResolver } from '@hookform/resolvers/zod';
import { useMemo, useState } from 'react';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import type { z } from 'zod';
import { register as registerAccount } from '@liftarena/shared/api';
import type { Language } from '@liftarena/shared/i18n';
import { genders, registerSchema, toApiPersonalDetails } from '@liftarena/shared/validation';
import { ErrorMessage } from '@/components/ErrorMessage';
import { applyFieldErrors, describedBy, Field, PasswordInput, Select } from '@/components/form';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { AuthCard } from './AuthCard';

type RegisterForm = z.infer<ReturnType<typeof registerSchema>>;

const fields = [
  'email',
  'password',
  'firstName',
  'lastName',
  'phoneNumber',
  'dateOfBirth',
  'gender',
  'preferredLanguage',
  'emergencyContactName',
  'emergencyContactPhone',
] as const;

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
  const today = new Date().toISOString().slice(0, 10);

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

  const text = (id: (typeof fields)[number], label: string, props: Record<string, unknown> = {}, extra: { hint?: string; optional?: boolean } = {}) => (
    <Field id={id} label={label} error={errors[id]} hint={extra.hint} optional={extra.optional}>
      <Input id={id} {...props} {...describedBy(id, errors[id], Boolean(extra.hint))} {...register(id)} />
    </Field>
  );

  return (
    <AuthCard title={t('auth.registerTitle')} description={t('auth.registerSubtitle')} wide>
      <form onSubmit={onSubmit} noValidate className="space-y-8">
        {failure !== null && <ErrorMessage error={failure} />}

        <fieldset className="space-y-4">
          <legend className="mb-2 font-heading text-lg font-semibold">{t('auth.steps.account')}</legend>
          {text('email', t('auth.email'), { type: 'email', autoComplete: 'email' })}
          <Field id="password" label={t('auth.password')} error={errors.password} hint={t('auth.passwordHint')}>
            <PasswordInput id="password" autoComplete="new-password" {...describedBy('password', errors.password, true)} {...register('password')} />
          </Field>
        </fieldset>

        <fieldset className="space-y-4">
          <legend className="mb-2 font-heading text-lg font-semibold">{t('auth.steps.details')}</legend>
          <div className="grid gap-4 sm:grid-cols-2">
            {text('firstName', t('auth.firstName'), { autoComplete: 'given-name' })}
            {text('lastName', t('auth.lastName'), { autoComplete: 'family-name' })}
          </div>
          {text('phoneNumber', t('auth.phone'), { type: 'tel', autoComplete: 'tel', inputMode: 'tel' }, { hint: t('auth.phoneHint') })}
          <div className="grid gap-4 sm:grid-cols-2">
            {text('dateOfBirth', t('auth.dateOfBirth'), { type: 'date', autoComplete: 'bday', min: '1900-01-01', max: today })}
            <Field id="gender" label={t('auth.gender')} error={errors.gender}>
              <Select id="gender" {...describedBy('gender', errors.gender)} {...register('gender')}>
                <option value="" disabled>
                  —
                </option>
                {genders.map((gender) => (
                  <option key={gender} value={gender}>
                    {t(`auth.genders.${gender}`)}
                  </option>
                ))}
              </Select>
            </Field>
          </div>
          <Field id="preferredLanguage" label={t('auth.preferredLanguage')} error={errors.preferredLanguage}>
            <Select id="preferredLanguage" {...register('preferredLanguage')}>
              <option value="mk">{t('language.mk')}</option>
              <option value="en">{t('language.en')}</option>
            </Select>
          </Field>
        </fieldset>

        <fieldset className="space-y-4">
          <legend className="mb-1 font-heading text-lg font-semibold">{t('auth.emergencyContact')}</legend>
          <p className="text-sm text-muted-foreground">{t('auth.emergencyContactHint')}</p>
          <div className="grid gap-4 sm:grid-cols-2">
            {text('emergencyContactName', t('auth.emergencyName'), { autoComplete: 'off' }, { optional: true })}
            {text('emergencyContactPhone', t('auth.emergencyPhone'), { type: 'tel', inputMode: 'tel', autoComplete: 'off' }, { optional: true })}
          </div>
        </fieldset>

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
