import { useMutation, useQueryClient } from '@tanstack/react-query';
import { router } from 'expo-router';
import { Play } from 'lucide-react-native';
import { useTranslation } from 'react-i18next';
import { Text, View } from 'react-native';
import { demoLogin, getMyGyms, useGetDemoInfo, useGetMe, useGetMyGyms } from '@liftarena/shared/api';
import { deviceName, signIn } from '@/auth/useAuth';
import { Button } from '@/components/Button';
import { ErrorMessage } from '@/components/ErrorMessage';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { useTheme } from '@/theme/ThemeProvider';

/** The app's two demo roles: owners and the front desk work on the web dashboard. */
const appRoles = ['Member', 'Trainer'] as const;

/**
 * "Try the demo" (#207): signs in as the demo person of that role, forgets the last role's cached data, opens their
 * demo gym and lands on the tabs (the trainer gets the staff tabs from their role).
 */
export function useDemoLogin() {
  const client = useQueryClient();
  const { selectGym } = useSelectedGym();
  return useMutation({
    mutationFn: async (role: string) => {
      const tokens = await demoLogin({ role, deviceName: deviceName() });
      client.clear();
      await signIn(tokens);
      const gyms = await getMyGyms();
      const gym = gyms.find((g) => g.roles.includes(role as (typeof g.roles)[number])) ?? gyms[0];
      if (gym) {
        await selectGym({ id: gym.gymId, slug: gym.slug, name: gym.name });
      }
    },
    meta: { handlesErrors: true },
    onSuccess: () => router.replace('/'),
  });
}

/** On the welcome screen, only when the demo is on. */
export function DemoButtons() {
  const { t } = useTranslation();
  const { palette } = useTheme();
  const info = useGetDemoInfo();
  const login = useDemoLogin();
  const roles = appRoles.filter((r) => info.data?.roles.includes(r));
  if (!info.data?.enabled || roles.length === 0) {
    return null;
  }

  return (
    <View className="gap-3 rounded-lg border border-border bg-surface p-4">
      <View className="flex-row items-center gap-2">
        <Play size={18} color={palette['--brand-primary']} />
        <Text className="font-inter-semibold text-base text-foreground">{t('demo.tryTitle')}</Text>
      </View>
      <Text className="font-inter text-sm text-muted-foreground">{t('demo.tryBody')}</Text>
      <View className="flex-row gap-3">
        {roles.map((role) => (
          <View key={role} className="flex-1">
            <Button variant="outline" loading={login.isPending && login.variables === role} disabled={login.isPending} onPress={() => login.mutate(role)}>
              {t(`demo.roles.${role}`)}
            </Button>
          </View>
        ))}
      </View>
      {login.isError && <ErrorMessage error={login.error} />}
    </View>
  );
}

/** At the top of Home and Today for demo people: sample data, and the other role one tap away. */
export function DemoBanner() {
  const { t } = useTranslation();
  const me = useGetMe();
  const { gym } = useSelectedGym();
  const gyms = useGetMyGyms({ query: { enabled: Boolean(me.data?.isDemo) } });
  const login = useDemoLogin();
  if (!me.data?.isDemo) {
    return null;
  }

  const trainer = gyms.data?.find((g) => g.gymId === gym?.id)?.roles.includes('Trainer') ?? false;
  const other = trainer ? 'Member' : 'Trainer';
  return (
    <View accessibilityRole="summary" className="flex-row items-center gap-3 rounded-lg bg-info-subtle px-3 py-2">
      <Text className="rounded bg-info px-2 py-0.5 font-inter-semibold text-xs text-on-info">{t('demo.badge')}</Text>
      <Text className="flex-1 font-inter text-sm text-info-text">{t('demo.bannerShort')}</Text>
      <Text accessibilityRole="button" onPress={() => login.mutate(other)} className="font-inter-semibold text-sm text-info-text underline">
        {t('demo.switchTo', { role: t(`demo.roles.${other}`).toLowerCase() })}
      </Text>
    </View>
  );
}
