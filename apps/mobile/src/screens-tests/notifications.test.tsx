import { fireEvent, screen, waitFor } from '@testing-library/react-native';
import AsyncStorage from '@react-native-async-storage/async-storage';
import { router } from 'expo-router';
import { setupApi } from '@/lib/api';
import { i18n } from '@/lib/i18n';
import { fakeApi, on, renderScreen } from '@/test/render';
import { NotificationBell } from '@/components/NotificationBell';
import NotificationsScreen from '@/app/notifications';
import NotificationSettings from '@/app/notifications/settings';

const note = (over: Record<string, unknown> = {}) => ({
  id: 'n-1', gymId: 'g-1', type: 'class_booked', category: 'Bookings', title: 'Booked: Spin', body: 'Mon 18:00 at Centar',
  link: 'class/cs-1', createdAt: '2026-12-17T10:00:00Z', read: false, ...over,
});

beforeAll(setupApi);
beforeEach(async () => {
  await i18n.changeLanguage('en');
  await AsyncStorage.setItem('liftarena.selectedGym', JSON.stringify({ id: 'g-1', slug: 'iron-peak', name: 'Iron Peak' }));
});
afterEach(() => jest.clearAllMocks());

describe('notifications', () => {
  it('shows the unread count on the bell and opens the inbox', async () => {
    fakeApi(on('GET', '/api/v1/me/notifications/unread-count', { status: 200, body: { count: 3 } }));
    await renderScreen(<NotificationBell gymId="g-1" />);
    await fireEvent.press(await screen.findByRole('button', { name: 'Notifications, 3 unread' }));
    expect(router.push).toHaveBeenCalledWith('/notifications');
  });

  it('marks a notification read when tapped and opens what it is about; pages older ones', async () => {
    const requests = fakeApi(
      on('GET', '/api/v1/me/notifications/unread-count', { status: 200, body: { count: 1 } }),
      on('GET', '/api/v1/me/notifications', (r) =>
        r.url.includes('cursor=c-2')
          ? { status: 200, body: { items: [note({ id: 'n-old', title: 'Older one', read: true, link: null })], nextCursor: null } }
          : { status: 200, body: { items: [note()], nextCursor: 'c-2' } },
      ),
      on('POST', '/api/v1/me/notifications/n-1/read', { status: 204 }),
      on('POST', '/api/v1/me/notifications/read-all', { status: 204 }),
    );
    await renderScreen(<NotificationsScreen />);

    await fireEvent.press(await screen.findByRole('button', { name: /^New: Booked: Spin/ }));
    expect(router.push).toHaveBeenCalledWith({ pathname: '/class/[id]', params: { id: 'cs-1' } });
    await waitFor(() => expect(requests.some((r) => r.url.endsWith('/n-1/read'))).toBe(true));

    await fireEvent.press(screen.getByRole('button', { name: 'Mark all as read' }));
    await waitFor(() => expect(requests.some((r) => r.url.includes('read-all?gymId=g-1'))).toBe(true));

    await fireEvent.press(screen.getByRole('button', { name: 'Show older' }));
    expect(await screen.findByText('Older one')).toBeOnTheScreen();
  });

  it('shows the empty state', async () => {
    fakeApi(
      on('GET', '/api/v1/me/notifications/unread-count', { status: 200, body: { count: 0 } }),
      on('GET', '/api/v1/me/notifications', { status: 200, body: { items: [], nextCursor: null } }),
    );
    await renderScreen(<NotificationsScreen />);
    expect(await screen.findByText(/No notifications yet/)).toBeOnTheScreen();
  });

  it('turns a channel off and explains quiet hours; phone notifications need the installed app', async () => {
    const prefs = (email: boolean) => [{ category: 'Reminders', channels: [{ channel: 'Push', enabled: true }, { channel: 'Email', enabled: email }] }];
    const requests = fakeApi(
      on('GET', '/api/v1/me/notification-preferences', { status: 200, body: prefs(true) }),
      on('PUT', '/api/v1/me/notification-preferences', { status: 200, body: prefs(false) }),
    );
    await renderScreen(<NotificationSettings />);
    const email = await screen.findByLabelText('Reminders before classes and appointments: Email');
    await fireEvent(email, 'valueChange', false);
    await waitFor(() => expect(requests.find((r) => r.method === 'PUT')?.body).toEqual({ changes: [{ category: 'Reminders', channel: 'Email', enabled: false }] }));
    expect(screen.getByText(/Quiet hours: between 22:00 and 08:00/)).toBeOnTheScreen();
    expect(screen.getByText(/work in the installed app, not in Expo Go/)).toBeOnTheScreen(); // tests run like Expo Go
  });
});
