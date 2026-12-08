import { zodResolver } from '@hookform/resolvers/zod';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useMemo } from 'react';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { toast } from 'sonner';
import { ApiError, getGetMeQueryKey, updateMe, type MeResponse } from '@liftarena/shared/api';
import type { Language } from '@liftarena/shared/i18n';
import { genders, personalDetailsSchema, toApiProfileUpdate, type Gender, type PersonalDetails } from '@liftarena/shared/validation';
import { ErrorMessage } from '@/components/ErrorMessage';
import { applyFieldErrors, describedBy, Field, Select } from '@/components/form';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { SectionCard } from './SectionCard';

const fields = [
  'firstName',
  'lastName',
  'phoneNumber',
  'dateOfBirth',
  'gender',
  'preferredLanguage',
  'emergencyContactName',
  'emergencyContactPhone',
] as const;

function toForm(me: MeResponse): PersonalDetails {
  return {
    firstName: me.firstName,
    lastName: me.lastName,
    phoneNumber: me.phoneNumber,
    dateOfBirth: me.dateOfBirth,
    gender: me.gender as Gender,
    preferredLanguage: me.preferredLanguage as Language,
    emergencyContactName: me.emergencyContactName ?? '',
    emergencyContactPhone: me.emergencyContactPhone ?? '',
  };
}

/**
 * Personal details and language. The language chosen here is the one emails and notifications use; saving it also
 * switches the app, since someone who picks Macedonian for their account wants the screens in Macedonian too.
 */
export function DetailsCard({ me }: { me: MeResponse }) {
  const { t, i18n } = useTranslation();
  const queryClient = useQueryClient();
  const schema = useMemo(() => personalDetailsSchema(), []);
  const today = new Date().toISOString().slice(0, 10);
  const {
    register,
    handleSubmit,
    setError,
    reset,
    formState: { errors, isDirty },
  } = useForm<PersonalDetails>({
    resolver: zodResolver(schema),
    // Follows the profile when it changes (saved here, or edited on the phone and refetched), but never overwrites
    // what the person is typing: fields they've changed keep their value.
    values: toForm(me),
    resetOptions: { keepDirtyValues: true },
  });

  const save = useMutation({
    mutationFn: (values: PersonalDetails) => updateMe(toApiProfileUpdate(values)),
    meta: { handlesErrors: true },
    onSuccess: (updated) => {
      queryClient.setQueryData(getGetMeQueryKey(), updated);
      reset(toForm(updated));
      if (updated.preferredLanguage !== i18n.language) {
        void i18n.changeLanguage(updated.preferredLanguage);
      }
      toast.success(t('account.saved'));
    },
    onError: (error) => applyFieldErrors(error, setError, fields),
  });

  const text = (id: (typeof fields)[number], label: string, props: Record<string, unknown> = {}, extra: { hint?: string; optional?: boolean } = {}) => (
    <Field id={id} label={label} error={errors[id]} hint={extra.hint} optional={extra.optional}>
      <Input id={id} {...props} {...describedBy(id, errors[id], Boolean(extra.hint))} {...register(id)} />
    </Field>
  );

  const unmappedError = save.isError && !(save.error instanceof ApiError && Object.keys(save.error.fieldErrors).length > 0);

  return (
    <SectionCard title={t('account.details')}>
      <form onSubmit={handleSubmit((values) => save.mutate(values))} noValidate className="space-y-4">
        {unmappedError && <ErrorMessage error={save.error} />}
        <Field id="email" label={t('account.emailLabel')}>
          <Input id="email" value={me.email} readOnly disabled />
        </Field>
        <div className="grid gap-4 sm:grid-cols-2">
          {text('firstName', t('auth.firstName'), { autoComplete: 'given-name' })}
          {text('lastName', t('auth.lastName'), { autoComplete: 'family-name' })}
        </div>
        {text('phoneNumber', t('auth.phone'), { type: 'tel', autoComplete: 'tel', inputMode: 'tel' }, { hint: t('auth.phoneHint') })}
        <div className="grid gap-4 sm:grid-cols-2">
          {text('dateOfBirth', t('auth.dateOfBirth'), { type: 'date', autoComplete: 'bday', min: '1900-01-01', max: today })}
          <Field id="gender" label={t('auth.gender')} error={errors.gender}>
            <Select id="gender" {...describedBy('gender', errors.gender)} {...register('gender')}>
              {genders.map((gender) => (
                <option key={gender} value={gender}>
                  {t(`auth.genders.${gender}`)}
                </option>
              ))}
            </Select>
          </Field>
        </div>
        <Field id="preferredLanguage" label={t('account.language')} hint={t('account.languageHint')} error={errors.preferredLanguage}>
          <Select id="preferredLanguage" {...describedBy('preferredLanguage', errors.preferredLanguage, true)} {...register('preferredLanguage')}>
            <option value="mk">{t('language.mk')}</option>
            <option value="en">{t('language.en')}</option>
          </Select>
        </Field>
        <div className="space-y-2 pt-2">
          <h3 className="font-medium">{t('auth.emergencyContact')}</h3>
          <div className="grid gap-4 sm:grid-cols-2">
            {text('emergencyContactName', t('auth.emergencyName'), { autoComplete: 'off' }, { optional: true })}
            {text('emergencyContactPhone', t('auth.emergencyPhone'), { type: 'tel', inputMode: 'tel', autoComplete: 'off' }, { optional: true })}
          </div>
        </div>
        <div className="flex justify-end">
          <Button type="submit" disabled={!isDirty || save.isPending}>
            {t('common.save')}
          </Button>
        </div>
      </form>
    </SectionCard>
  );
}
