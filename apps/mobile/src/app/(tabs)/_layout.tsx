import { Redirect, Tabs, usePathname } from 'expo-router';
import { CalendarDays, Dumbbell, House, Inbox, QrCode, Sun, UserRound, Users } from 'lucide-react-native';
import { useTranslation } from 'react-i18next';
import { View } from 'react-native';
import { useGetAppointments } from '@liftarena/shared/api';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { useAppView, useRequestWindow } from '@/staff/view';
import { useTheme } from '@/theme/ThemeProvider';

const memberTabs = ['home', 'schedule', 'workouts'];
const staffTabs = ['today', 'members', 'requests'];

/**
 * Member tabs (design/screens.md): Home · Schedule · Check-in (large, centre) · Workouts · Profile.
 * Staff tabs (#128, trainers and specialists): Today · My members (trainers only) · Check-in · Requests · Profile.
 * One navigator with all the screens; the other view's tabs are hidden (`href: null`), and landing on one of them
 * (the app opens on Home) goes to the first tab of this view. The active tab always shows its label and a filled
 * colour, not colour alone.
 */
export default function TabsLayout() {
  const { t } = useTranslation();
  const { palette } = useTheme();
  const { gym } = useSelectedGym();
  const pathname = usePathname().replace(/^\//, '');
  const { view, isTrainer, gymUserId } = useAppView();
  const staff = view === 'staff';
  const window = useRequestWindow();
  const requests = useGetAppointments(gym?.id ?? '', { providerGymUserId: gymUserId, ...window }, { query: { enabled: staff && Boolean(gymUserId) } });
  const waiting = (requests.data ?? []).filter((a) => a.status === 'Requested').length;

  if (!gym) {
    return <Redirect href="/choose-gym" />;
  }

  if (staff && memberTabs.includes(pathname)) {
    return <Redirect href="/today" />;
  }

  if (!staff && staffTabs.includes(pathname)) {
    return <Redirect href="/home" />;
  }

  const hidden = (name: string) => (staff ? memberTabs.includes(name) || (name === 'members' && !isTrainer) : staffTabs.includes(name));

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
      <Tabs.Screen
        name="today"
        options={{ href: hidden('today') ? null : undefined, title: t('mobile.today.title'), tabBarIcon: ({ color, size }) => <Sun color={color} size={size} /> }}
      />
      <Tabs.Screen
        name="members"
        options={{ href: hidden('members') ? null : undefined, title: t('mobile.tabs.members'), tabBarIcon: ({ color, size }) => <Users color={color} size={size} /> }}
      />
      <Tabs.Screen
        name="home"
        options={{ href: hidden('home') ? null : undefined, title: t('mobile.tabs.home'), tabBarIcon: ({ color, size }) => <House color={color} size={size} /> }}
      />
      <Tabs.Screen
        name="schedule"
        options={{ href: hidden('schedule') ? null : undefined, title: t('mobile.tabs.schedule'), tabBarIcon: ({ color, size }) => <CalendarDays color={color} size={size} /> }}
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
        options={{ href: hidden('workouts') ? null : undefined, title: t('mobile.tabs.workouts'), tabBarIcon: ({ color, size }) => <Dumbbell color={color} size={size} /> }}
      />
      <Tabs.Screen
        name="requests"
        options={{
          href: hidden('requests') ? null : undefined,
          title: t('mobile.tabs.requests'),
          tabBarBadge: waiting > 0 ? waiting : undefined,
          tabBarIcon: ({ color, size }) => <Inbox color={color} size={size} />,
        }}
      />
      <Tabs.Screen
        name="profile"
        options={{ title: t('mobile.tabs.profile'), tabBarIcon: ({ color, size }) => <UserRound color={color} size={size} /> }}
      />
    </Tabs>
  );
}
