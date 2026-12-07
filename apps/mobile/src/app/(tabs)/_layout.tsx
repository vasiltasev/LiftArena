import { Redirect, Tabs } from 'expo-router';
import { CalendarDays, Dumbbell, House, QrCode, UserRound } from 'lucide-react-native';
import { useTranslation } from 'react-i18next';
import { View } from 'react-native';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { useTheme } from '@/theme/ThemeProvider';

/**
 * Member tabs (design/screens.md): Home · Schedule · Check-in (large, centre) · Workouts · Profile.
 * The active tab always shows its label and a filled colour, not colour alone. Trainer / specialist tabs and the
 * Staff / Member switch come with roles.
 */
export default function TabsLayout() {
  const { t } = useTranslation();
  const { palette } = useTheme();
  const { gym } = useSelectedGym();

  if (!gym) {
    return <Redirect href="/choose-gym" />;
  }

  return (
    <Tabs
      screenOptions={{
        headerShown: false,
        tabBarActiveTintColor: palette['--brand-primary'],
        tabBarInactiveTintColor: palette['--color-text-secondary'],
        tabBarStyle: { backgroundColor: palette['--color-bg-surface'], borderTopColor: palette['--color-border-default'] },
        tabBarLabelStyle: { fontFamily: 'Inter_500Medium' },
      }}
    >
      <Tabs.Screen name="home" options={{ title: t('mobile.tabs.home'), tabBarIcon: ({ color, size }) => <House color={color} size={size} /> }} />
      <Tabs.Screen
        name="schedule"
        options={{ title: t('mobile.tabs.schedule'), tabBarIcon: ({ color, size }) => <CalendarDays color={color} size={size} /> }}
      />
      <Tabs.Screen
        name="check-in"
        options={{
          title: t('mobile.tabs.checkIn'),
          // The big centre button: the action members use most, reachable with a thumb.
          tabBarIcon: () => (
            <View
              className="-mt-5 h-14 w-14 items-center justify-center rounded-full bg-primary"
              style={{ elevation: 4, shadowColor: '#000', shadowOpacity: 0.2, shadowRadius: 6, shadowOffset: { width: 0, height: 2 } }}
            >
              <QrCode color={palette['--brand-on-primary']} size={28} />
            </View>
          ),
        }}
      />
      <Tabs.Screen
        name="workouts"
        options={{ title: t('mobile.tabs.workouts'), tabBarIcon: ({ color, size }) => <Dumbbell color={color} size={size} /> }}
      />
      <Tabs.Screen
        name="profile"
        options={{ title: t('mobile.tabs.profile'), tabBarIcon: ({ color, size }) => <UserRound color={color} size={size} /> }}
      />
    </Tabs>
  );
}
