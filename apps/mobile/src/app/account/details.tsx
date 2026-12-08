import { zodResolver } from '@hookform/resolvers/zod';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { CircleCheck } from 'lucide-react-native';
import { useMemo } from 'react';
import { Controller, useForm, type Path } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Text } from 'react-native';
import { ApiError, getGetMeQueryKey, updateMe, useGetMe, type MeResponse } from '@liftarena/shared/api';
import type { Language } from '@liftarena/shared/i18n';
import { fieldErrorCodes, genders, personalDetailsSchema, toApiProfileUpdate, type Gender, type PersonalDetails } from '@liftarena/shared/validation';
import { Button } from '@/components/Button';
import { DateField } from '@/components/DateField';
import { ErrorMessage } from '@/components/ErrorMessage';
import { OptionList } from '@/components/OptionList';
import { Notice, Screen } from '@/components/Screen';
import { Segmented } from '@/components/Segmented';
import { TextField } from '@/components/TextField';
import { setLanguage } from '@/lib/i18n';
import { useTheme } from '@/theme/ThemeProvider';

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

/** Personal details and language (the language of emails and notifications; saving it also switches the app). */
export default function Details() {
  const { t } = useTranslation();
  const me = useGetMe();
  return (
    <Screen back title={t('account.details')}>
      {me.isError && <ErrorMessage error={me.error} onRetry={() => void me.refetch()} />}
      {me.data && <DetailsForm me={me.data} />}
    </Screen>
  );
}

function DetailsForm({ me }: { me: MeResponse }) {
  const { t } = useTranslation();
  const { palette } = useTheme();
  const queryClient = useQueryClient();
  const schema = useMemo(() => personalDetailsSchema(), []);
  const {
    control,
    handleSubmit,
    setError,
    reset,
    formState: { isDirty },
  } = useForm<PersonalDetails>({ resolver: zodResolver(schema), defaultValues: toForm(me) });

  const save = useMutation({
    mutationFn: (values: PersonalDetails) => updateMe(toApiProfileUpdate(values)),
    onSuccess: async (updated) => {
      queryClient.setQueryData(getGetMeQueryKey(), updated);
      reset(toForm(updated));
      await setLanguage(updated.preferredLanguage as Language);
    },
    onError: (error) => {
      if (error instanceof ApiError) {
        for (const [field, code] of Object.entries(fieldErrorCodes(error.fieldErrors))) {
          setError(field as Path<PersonalDetails>, { type: 'server', message: code });
        }
      }
    },
  });

  const showBanner = save.isError && !(save.error instanceof ApiError && Object.keys(save.error.fieldErrors).length > 0);

  return (
    <>
      {save.isSuccess && !isDirty && <Notice icon={<CircleCheck size={20} color={palette['--color-status-success-text']} />} text={t('account.saved')} />}
      {showBanner && <ErrorMessage error={save.error} />}
      <Text className="font-inter text-sm text-muted-foreground">
        {t('account.emailLabel')}: {me.email}
      </Text>
      <TextField control={control} name="firstName" label={t('auth.firstName')} autoComplete="given-name" />
      <TextField control={control} name="lastName" label={t('auth.lastName')} autoComplete="family-name" />
      <TextField control={control} name="phoneNumber" label={t('auth.phone')} hint={t('auth.phoneHint')} keyboardType="phone-pad" autoComplete="tel" />
      <DateField control={control} name="dateOfBirth" label={t('auth.dateOfBirth')} />
      <Controller
        control={control}
        name="gender"
        render={({ field, fieldState }) => (
          <OptionList
            label={t('auth.gender')}
            options={genders.map((value) => ({ value, label: t(`auth.genders.${value}`) }))}
            value={field.value}
            onChange={field.onChange}
            error={fieldState.error?.message}
          />
        )}
      />
      <Controller
        control={control}
        name="preferredLanguage"
        render={({ field }) => (
          <Segmented<Language>
            label={t('account.language')}
            options={(['mk', 'en'] as const).map((value) => ({ value, label: t(`language.${value}`) }))}
            value={field.value}
            onChange={field.onChange}
          />
        )}
      />
      <Text accessibilityRole="header" className="pt-2 font-inter-semibold text-lg text-foreground">
        {t('auth.emergencyContact')}
      </Text>
      <TextField control={control} name="emergencyContactName" label={t('auth.emergencyName')} optional />
      <TextField control={control} name="emergencyContactPhone" label={t('auth.emergencyPhone')} optional keyboardType="phone-pad" />
      <Button onPress={() => void handleSubmit((values) => save.mutate(values))()} loading={save.isPending} disabled={!isDirty}>
        {t('common.save')}
      </Button>
    </>
  );
}
