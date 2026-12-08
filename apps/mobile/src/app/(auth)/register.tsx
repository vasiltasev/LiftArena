import { zodResolver } from '@hookform/resolvers/zod';
import { router } from 'expo-router';
import { useMemo, useState } from 'react';
import { Controller, useForm, type Path } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Text, View } from 'react-native';
import type { z } from 'zod';
import { ApiError, register as registerAccount } from '@liftarena/shared/api';
import type { Language } from '@liftarena/shared/i18n';
import { fieldErrorCodes, genders, registerSchema, toApiPersonalDetails } from '@liftarena/shared/validation';
import { Button } from '@/components/Button';
import { DateField } from '@/components/DateField';
import { ErrorMessage } from '@/components/ErrorMessage';
import { OptionList } from '@/components/OptionList';
import { Screen } from '@/components/Screen';
import { Segmented } from '@/components/Segmented';
import { TextField } from '@/components/TextField';

type RegisterForm = z.infer<ReturnType<typeof registerSchema>>;

const steps = [
  { key: 'account', fields: ['email', 'password'] },
  { key: 'details', fields: ['firstName', 'lastName', 'phoneNumber', 'dateOfBirth', 'gender', 'preferredLanguage'] },
  { key: 'emergency', fields: ['emergencyContactName', 'emergencyContactPhone'] },
] as const satisfies readonly { key: string; fields: readonly Path<RegisterForm>[] }[];

/**
 * Registration in three steps (design/screens.md): account · personal details · emergency contact. One form and one
 * shared schema; "Next" validates only the current step's fields. Server errors (e.g. email taken) jump back to the
 * step that holds the field.
 */
export default function Register() {
  const { t, i18n } = useTranslation();
  const [step, setStep] = useState(0);
  const [failure, setFailure] = useState<unknown>(null);
  const schema = useMemo(() => registerSchema(), []);
  const {
    control,
    handleSubmit,
    trigger,
    setError,
    formState: { isSubmitting },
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

  const submit = handleSubmit(async (values) => {
    setFailure(null);
    try {
      await registerAccount({ email: values.email, password: values.password, ...toApiPersonalDetails(values) });
      router.replace({ pathname: '/check-inbox', params: { email: values.email } });
    } catch (error) {
      // A taken email isn't an error: the server answers the same either way and emails the address's owner.
      const fieldErrors = error instanceof ApiError ? fieldErrorCodes(error.fieldErrors) : {};
      const entries = Object.entries(fieldErrors);
      if (entries.length === 0) {
        setFailure(error);
        return;
      }
      for (const [field, code] of entries) setError(field as Path<RegisterForm>, { type: 'server', message: code });
      const first = steps.findIndex((s) => s.fields.some((f) => f in fieldErrors));
      if (first >= 0) setStep(first);
    }
  });

  const next = async () => {
    if (await trigger([...steps[step]!.fields])) setStep(step + 1);
  };
  const isLast = step === steps.length - 1;
  const current = steps[step]!;

  return (
    <Screen back title={t('auth.registerTitle')} subtitle={step === 0 ? t('auth.registerSubtitle') : undefined}>
      <View className="gap-1">
        <Text className="font-inter-medium text-sm text-muted-foreground">{t('auth.stepOf', { current: step + 1, total: steps.length })}</Text>
        <Text accessibilityRole="header" className="font-inter-semibold text-lg text-foreground">
          {t(`auth.steps.${current.key}`)}
        </Text>
        <View className="mt-1 flex-row gap-1" accessibilityElementsHidden importantForAccessibility="no-hide-descendants">
          {steps.map((s, index) => (
            <View key={s.key} className={`h-1 flex-1 rounded-full ${index <= step ? 'bg-primary' : 'bg-muted'}`} />
          ))}
        </View>
      </View>

      {failure !== null && <ErrorMessage error={failure} />}

      {current.key === 'account' && (
        <>
          <TextField control={control} name="email" label={t('auth.email')} keyboardType="email-address" autoCapitalize="none" autoComplete="email" textContentType="emailAddress" />
          <TextField control={control} name="password" label={t('auth.password')} hint={t('auth.passwordHint')} password autoComplete="new-password" textContentType="newPassword" />
        </>
      )}

      {current.key === 'details' && (
        <>
          <TextField control={control} name="firstName" label={t('auth.firstName')} autoComplete="given-name" textContentType="givenName" />
          <TextField control={control} name="lastName" label={t('auth.lastName')} autoComplete="family-name" textContentType="familyName" />
          <TextField control={control} name="phoneNumber" label={t('auth.phone')} hint={t('auth.phoneHint')} keyboardType="phone-pad" autoComplete="tel" textContentType="telephoneNumber" />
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
                label={t('auth.preferredLanguage')}
                options={(['mk', 'en'] as const).map((value) => ({ value, label: t(`language.${value}`) }))}
                value={field.value}
                onChange={field.onChange}
              />
            )}
          />
        </>
      )}

      {current.key === 'emergency' && (
        <>
          <Text className="font-inter text-base text-muted-foreground">{t('auth.emergencyContactHint')}</Text>
          <TextField control={control} name="emergencyContactName" label={t('auth.emergencyName')} optional />
          <TextField control={control} name="emergencyContactPhone" label={t('auth.emergencyPhone')} optional keyboardType="phone-pad" />
        </>
      )}

      {isLast ? (
        <Button onPress={() => void submit()} loading={isSubmitting}>
          {t('auth.register')}
        </Button>
      ) : (
        <Button onPress={() => void next()}>{t('auth.next')}</Button>
      )}
      {step > 0 && (
        <Button variant="outline" onPress={() => setStep(step - 1)}>
          {t('common.back')}
        </Button>
      )}
    </Screen>
  );
}
