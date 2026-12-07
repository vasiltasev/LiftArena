import { zodResolver } from '@hookform/resolvers/zod';
import { useQueryClient } from '@tanstack/react-query';
import { router } from 'expo-router';
import { Controller, useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Text, TextInput, View } from 'react-native';
import { z } from 'zod';
import { getGetPublicGymQueryOptions } from '@liftarena/shared/api';
import { errorKey } from '@liftarena/shared/i18n';
import { slugSchema } from '@liftarena/shared/validation';
import { Button } from '@/components/Button';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Screen } from '@/components/Screen';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { useTheme } from '@/theme/ThemeProvider';
import { useState } from 'react';

/**
 * Temporary gym picker: type a gym's address (slug) or tap a demo gym. The app looks it up on the real API
 * (GetPublicGym), remembers it and re-themes. Real discovery (QR poster deep link, search by name / city) is #27.
 * Shown in LiftArena's neutral brand, because no gym is chosen yet (DESIGN.md).
 */
const formSchema = z.object({ slug: slugSchema });
const demoGyms = ['iron-peak', 'zen-flow'] as const;

export default function ChooseGym() {
  const { t } = useTranslation();
  const { palette } = useTheme();
  const { selectGym } = useSelectedGym();
  const queryClient = useQueryClient();
  const [lookupError, setLookupError] = useState<unknown>(null);

  const {
    control,
    handleSubmit,
    setValue,
    formState: { errors, isSubmitting },
  } = useForm<z.infer<typeof formSchema>>({ resolver: zodResolver(formSchema), defaultValues: { slug: '' } });

  const open = handleSubmit(async ({ slug }) => {
    setLookupError(null);
    try {
      const gym = await queryClient.fetchQuery(getGetPublicGymQueryOptions(slug));
      await selectGym({ id: gym.id, slug: gym.slug, name: gym.name });
      router.replace('/home');
    } catch (error) {
      setLookupError(error);
    }
  });

  return (
    <Screen title={t('mobile.chooseGym.title')}>
      <Text className="font-inter text-base text-muted-foreground">{t('mobile.chooseGym.hint')}</Text>

      <View className="gap-1.5">
        <Text nativeID="slug-label" className="font-inter-medium text-sm text-foreground">
          {t('mobile.chooseGym.slugLabel')}
        </Text>
        <Controller
          control={control}
          name="slug"
          render={({ field: { onChange, onBlur, value } }) => (
            <TextInput
              accessibilityLabelledBy="slug-label"
              value={value}
              onChangeText={onChange}
              onBlur={onBlur}
              onSubmitEditing={() => void open()}
              autoCapitalize="none"
              autoCorrect={false}
              placeholder="iron-peak"
              placeholderTextColor={palette['--color-text-muted']}
              className={`min-h-12 rounded-md border bg-surface px-3 font-inter text-base text-foreground ${errors.slug ? 'border-danger-text' : 'border-strong'}`}
            />
          )}
        />
        {errors.slug?.message && <Text className="font-inter text-sm text-danger-text">{t(errorKey(errors.slug.message))}</Text>}
      </View>

      {lookupError !== null && <ErrorMessage error={lookupError} />}

      <Button onPress={() => void open()} loading={isSubmitting}>
        {t('mobile.chooseGym.open')}
      </Button>

      <View className="gap-2">
        <Text className="font-inter-medium text-sm text-muted-foreground">{t('mobile.chooseGym.demo')}</Text>
        {demoGyms.map((slug) => (
          <Button
            key={slug}
            variant="outline"
            onPress={() => {
              setValue('slug', slug);
              void open();
            }}
          >
            {slug}
          </Button>
        ))}
      </View>
    </Screen>
  );
}
