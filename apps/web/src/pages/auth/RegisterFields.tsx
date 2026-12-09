import type { FieldErrors, UseFormRegister } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import type { z } from 'zod';
import { genders, type registerSchema } from '@liftarena/shared/validation';
import { describedBy, Field, PasswordInput, Select } from '@/components/form';
import { Input } from '@/components/ui/input';

export type RegisterForm = z.infer<ReturnType<typeof registerSchema>>;

export const registerFields = [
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
 * The account fields in the same three groups as the mobile app's steps (account · personal details · emergency
 * contact). Used by registration and by accepting a staff invitation, where the email is fixed to the invited one.
 */
export function RegisterFields({
  register,
  errors,
  emailReadOnly = false,
}: {
  register: UseFormRegister<RegisterForm>;
  errors: FieldErrors<RegisterForm>;
  emailReadOnly?: boolean;
}) {
  const { t } = useTranslation();
  const today = new Date().toISOString().slice(0, 10);

  const text = (id: (typeof registerFields)[number], label: string, props: Record<string, unknown> = {}, extra: { hint?: string; optional?: boolean } = {}) => (
    <Field id={id} label={label} error={errors[id]} hint={extra.hint} optional={extra.optional}>
      <Input id={id} {...props} {...describedBy(id, errors[id], Boolean(extra.hint))} {...register(id)} />
    </Field>
  );

  return (
    <>
      <fieldset className="space-y-4">
        <legend className="mb-2 font-heading text-lg font-semibold">{t('auth.steps.account')}</legend>
        {text('email', t('auth.email'), { type: 'email', autoComplete: 'email', readOnly: emailReadOnly })}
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
    </>
  );
}
