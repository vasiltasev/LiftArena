import { zodResolver } from '@hookform/resolvers/zod';
import { useQueryClient } from '@tanstack/react-query';
import { router } from 'expo-router';
import { Building2, ChevronRight } from 'lucide-react-native';
import { useState } from 'react';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Pressable, Text, View } from 'react-native';
import { z } from 'zod';
import { getGetPublicGymQueryOptions, useGetMyGyms, type MyGymResponse } from '@liftarena/shared/api';
import { slugSchema } from '@liftarena/shared/validation';
import { Button } from '@/components/Button';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Screen } from '@/components/Screen';
import { TextField } from '@/components/TextField';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { useTheme } from '@/theme/ThemeProvider';

/**
 * Gym picker, also the gym switcher for people in several gyms (design/screens.md). Top: the gyms this person belongs
 * to, with their roles (GET /me/gyms). Below: open any gym by its address (slug) or a demo gym; real discovery (QR
 * poster deep link, search by name / city) and joining come in #27. Shown in LiftArena's neutral brand.
 */
const formSchema = z.object({ slug: slugSchema });
const demoGyms = ['iron-peak', 'zen-flow'] as const;

export default function ChooseGym() {
  const { t } = useTranslation();
  const { palette } = useTheme();
  const { gym: current, selectGym } = useSelectedGym();
  const queryClient = useQueryClient();
  const myGyms = useGetMyGyms();
  const [lookupError, setLookupError] = useState<unknown>(null);

  const {
    control,
    handleSubmit,
    setValue,
    formState: { isSubmitting },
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

  const choose = async (gym: MyGymResponse) => {
    await selectGym({ id: gym.gymId, slug: gym.slug, name: gym.name });
    router.replace('/home');
  };

  return (
    <Screen back={current !== null} title={current ? t('account.switchGym') : t('mobile.chooseGym.title')}>
      {myGyms.isError && <ErrorMessage error={myGyms.error} onRetry={() => void myGyms.refetch()} />}
      {myGyms.data && myGyms.data.length > 0 && (
        <View className="gap-2">
          <Text accessibilityRole="header" className="font-inter-semibold text-lg text-foreground">
            {t('account.gyms')}
          </Text>
          <View className="overflow-hidden rounded-lg border border-border bg-surface">
            {myGyms.data.map((gym, index) => {
              // A suspended membership is refused by the API (#77): shown, so the person knows why, but not choosable.
              const suspended = gym.myStatus !== 'Active';
              return (
              <Pressable
                key={gym.gymId}
                accessibilityRole="button"
                accessibilityState={{ selected: gym.gymId === current?.id, disabled: suspended }}
                disabled={suspended}
                onPress={() => void choose(gym)}
                className={`min-h-16 flex-row items-center gap-3 px-4 py-3 active:bg-muted ${index > 0 ? 'border-t border-border' : ''} ${suspended ? 'opacity-60' : ''}`}
              >
                <Building2 size={22} color={palette['--color-text-secondary']} />
                <View className="flex-1">
                  <Text className="font-inter-semibold text-base text-foreground">{gym.name}</Text>
                  <Text className="font-inter text-sm text-muted-foreground" numberOfLines={1}>
                    {suspended ? t('account.membershipSuspended') : gym.roles.map((role) => t(`account.roles.${role}`)).join(' · ')}
                    {gym.gymId === current?.id ? ` · ${t('account.currentGym')}` : ''}
                  </Text>
                </View>
                {!suspended && <ChevronRight size={20} color={palette['--color-text-secondary']} />}
              </Pressable>
              );
            })}
          </View>
        </View>
      )}

      <Text className="font-inter text-base text-muted-foreground">{t('mobile.chooseGym.hint')}</Text>
      <TextField
        control={control}
        name="slug"
        label={t('mobile.chooseGym.slugLabel')}
        placeholder="iron-peak"
        autoCapitalize="none"
        autoCorrect={false}
        onSubmitEditing={() => void open()}
      />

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
