import { useMutation, useQueryClient } from '@tanstack/react-query';
import { router } from 'expo-router';
import { ArrowLeftRight, BadgeCheck, Bell, CalendarCheck, CalendarClock, Camera, KeyRound, LogOut, Receipt, Smartphone, Trash2, UserRound, UserRoundPen } from 'lucide-react-native';
import { useTranslation } from 'react-i18next';
import { Image, Pressable, Text, View } from 'react-native';
import { getGetMeQueryKey, useGetMe, useGetMyGymAccess } from '@liftarena/shared/api';
import { languages, type Language } from '@liftarena/shared/i18n';
import { pickAndUploadPhoto } from '@/account/photo';
import { useSignOut } from '@/auth/useAuth';
import { ErrorMessage } from '@/components/ErrorMessage';
import { ListRow, Screen } from '@/components/Screen';
import { Segmented } from '@/components/Segmented';
import { reachableStorageUrl } from '@/lib/env';
import { setLanguage } from '@/lib/i18n';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { useAppView, type AppView } from '@/staff/view';
import { useTheme, type ThemePreference } from '@/theme/ThemeProvider';

/**
 * Profile tab (design/screens.md → Settings): photo, name, language and theme, then the account screens: personal
 * details, logged-in devices, password, switch gym, sign out, delete account. Membership, waiver and receipts join
 * this screen with their features.
 */
export default function Profile() {
  const { t, i18n } = useTranslation();
  const { palette, preference, setPreference } = useTheme();
  const queryClient = useQueryClient();
  const signOut = useSignOut();
  const me = useGetMe();
  const { gym } = useSelectedGym();
  const access = useGetMyGymAccess(gym?.id ?? '', { query: { enabled: Boolean(gym) } });
  const isStaff = (access.data?.roles ?? []).some((role) => role !== 'Member');
  const isTrainer = (access.data?.roles ?? []).includes('Trainer');
  const isProvider = (access.data?.roles ?? []).some((role) => role === 'Trainer' || role === 'Specialist');
  const appView = useAppView();

  const photo = useMutation({
    mutationFn: pickAndUploadPhoto,
    onSuccess: (updated) => updated && queryClient.setQueryData(getGetMeQueryKey(), updated),
  });

  const themeOptions = (['light', 'dark', 'system'] as const).map((value) => ({ value, label: t(`theme.${value}`) }));
  const languageOptions = languages.map((value) => ({ value, label: t(`language.${value}`) }));
  const iconColor = palette['--color-text-secondary'];

  return (
    <Screen title={t('mobile.tabs.profile')}>
      {me.isError && <ErrorMessage error={me.error} onRetry={() => void me.refetch()} />}
      <View className="flex-row items-center gap-4">
        <Pressable
          accessibilityRole="button"
          accessibilityLabel={me.data?.photoUrl ? t('account.changePhoto') : t('account.addPhoto')}
          onPress={() => photo.mutate()}
          disabled={photo.isPending}
          className="h-20 w-20 items-center justify-center overflow-hidden rounded-full bg-muted"
        >
          {me.data?.photoUrl ? (
            <Image source={{ uri: reachableStorageUrl(me.data.photoUrl) }} className="h-20 w-20" accessibilityIgnoresInvertColors />
          ) : (
            <UserRound size={36} color={iconColor} />
          )}
          <View className="absolute bottom-0 right-0 h-7 w-7 items-center justify-center rounded-full bg-primary">
            <Camera size={14} color={palette['--brand-on-primary']} />
          </View>
        </Pressable>
        <View className="flex-1">
          <Text className="font-inter-semibold text-lg text-foreground">{me.data ? `${me.data.firstName} ${me.data.lastName}` : ' '}</Text>
          <Text className="font-inter text-sm text-muted-foreground" numberOfLines={1}>
            {photo.isPending ? t('account.uploading') : me.data?.email}
          </Text>
        </View>
      </View>
      {photo.isError && <ErrorMessage error={photo.error} />}

      {appView.canSwitch && (
        <Segmented<AppView>
          label={t('mobile.view.label')}
          options={[
            { value: 'staff', label: t('mobile.view.staff') },
            { value: 'member', label: t('mobile.view.member') },
          ]}
          value={appView.view}
          onChange={appView.setView}
        />
      )}
      <Segmented<Language>
        label={t('language.label')}
        options={languageOptions}
        value={i18n.language as Language}
        onChange={(language) => void setLanguage(language)}
      />
      <Segmented<ThemePreference> label={t('theme.label')} options={themeOptions} value={preference} onChange={setPreference} />

      <View className="overflow-hidden rounded-lg border border-border bg-surface">
        {isStaff && <ListRow icon={<BadgeCheck size={20} color={iconColor} />} label={t('mobile.staff.entry')} onPress={() => router.push('/staff/profile')} />}
        {isTrainer && <ListRow icon={<CalendarCheck size={20} color={iconColor} />} label={t('mobile.roster.myClasses')} onPress={() => router.push('/staff/classes')} />}
        {isProvider && <ListRow icon={<CalendarClock size={20} color={iconColor} />} label={t('mobile.appointments.providerTitle')} onPress={() => router.push('/staff/appointments')} />}
        <ListRow icon={<UserRoundPen size={20} color={iconColor} />} label={t('account.details')} onPress={() => router.push('/account/details')} />
        <ListRow icon={<Receipt size={20} color={iconColor} />} label={t('mobile.payments.title')} onPress={() => router.push('/account/payments')} />
        <ListRow icon={<Bell size={20} color={iconColor} />} label={t('notifications.settings')} onPress={() => router.push('/notifications/settings')} />
        <ListRow icon={<Smartphone size={20} color={iconColor} />} label={t('account.devices')} onPress={() => router.push('/account/devices')} />
        <ListRow icon={<KeyRound size={20} color={iconColor} />} label={t('account.changePassword')} onPress={() => router.push('/account/password')} />
        <ListRow icon={<ArrowLeftRight size={20} color={iconColor} />} label={t('account.switchGym')} onPress={() => router.push('/choose-gym')} />
      </View>

      <View className="overflow-hidden rounded-lg border border-border bg-surface">
        <ListRow icon={<LogOut size={20} color={iconColor} />} label={t('common.signOut')} onPress={() => void signOut()} />
        <ListRow
          icon={<Trash2 size={20} color={palette['--color-status-danger-text']} />}
          label={t('account.deleteAccount')}
          destructive
          onPress={() => router.push('/account/delete')}
        />
      </View>
    </Screen>
  );
}
