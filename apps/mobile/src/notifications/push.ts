import Constants, { ExecutionEnvironment } from 'expo-constants';
import * as Notifications from 'expo-notifications';
import { router, type Href } from 'expo-router';
import * as SecureStore from 'expo-secure-store';
import { useEffect } from 'react';
import { Platform } from 'react-native';
import { registerPushDevice, removePushDevice } from '@liftarena/shared/api';

const deviceKey = 'liftarena.pushDevice';

/**
 * Push needs a real build: Expo Go has no push since SDK 53 (Expo's FAQ), and the token needs the EAS project id
 * (set when the first build is made, Phase 5). Until then the app simply doesn't register: nothing breaks.
 */
export function pushSupported(): boolean {
  return Constants.executionEnvironment !== ExecutionEnvironment.StoreClient && Boolean(projectId());
}

function projectId(): string | undefined {
  const extra = Constants.expoConfig?.extra as { eas?: { projectId?: string } } | undefined;
  return extra?.eas?.projectId ?? Constants.easConfig?.projectId;
}

async function register(): Promise<void> {
  const token = (await Notifications.getExpoPushTokenAsync({ projectId: projectId() })).data;
  const device = await registerPushDevice({ token, platform: Platform.OS === 'ios' ? 'ios' : 'android' });
  await SecureStore.setItemAsync(deviceKey, device.id);
}

/** Asks for permission (from the settings screen or the explained prompt, never on first launch) and registers. */
export async function enablePush(): Promise<'enabled' | 'denied' | 'unsupported'> {
  if (!pushSupported()) return 'unsupported';
  const { granted } = await Notifications.requestPermissionsAsync();
  if (!granted) return 'denied';
  await register();
  return 'enabled';
}

/** Signed in and already allowed: (re)register quietly, so a new token or a new account on this phone is known. */
export async function registerIfAllowed(): Promise<void> {
  if (!pushSupported()) return;
  if ((await Notifications.getPermissionsAsync()).granted) await register();
}

/** Signing out: this phone stops receiving the person's pushes (called while still signed in). */
export async function forgetPush(): Promise<void> {
  const id = await SecureStore.getItemAsync(deviceKey);
  if (!id) return;
  await removePushDevice(id).catch(() => undefined); // offline: the server disables it when Expo reports it dead
  await SecureStore.deleteItemAsync(deviceKey);
}

/** Where a notification's link leads in the app (the same links as the in-app inbox, #164). */
export function routeFor(link: string | undefined): Href | null {
  if (!link) return null;
  const [kind, id] = link.split('/');
  switch (kind) {
    case 'class':
      return id ? { pathname: '/class/[id]', params: { id } } : null;
    case 'membership':
      return id ? { pathname: '/membership/[id]', params: { id } } : null;
    case 'staff':
      return link.startsWith('staff/roster/') && link.split('/')[2] ? { pathname: '/staff/roster/[id]', params: { id: link.split('/')[2]! } } : null;
    case 'appointments':
      return '/appointments';
    case 'bookings':
      return '/bookings';
    case 'requests':
      return '/requests';
    case 'members':
      return '/members';
    case 'messages':
      return id ? { pathname: '/messages/[id]', params: { id } } : '/messages';
    default:
      return null; // e.g. web-only pages (subscription settings)
  }
}

/** Tapping a push opens what it's about. */
export function usePushTaps(signedIn: boolean): void {
  useEffect(() => {
    if (!signedIn || !pushSupported()) return;
    void registerIfAllowed().catch(() => undefined);
    const subscription = Notifications.addNotificationResponseReceivedListener((response) => {
      const target = routeFor(response.notification.request.content.data?.link as string | undefined);
      if (target) router.push(target);
    });
    return () => subscription.remove();
  }, [signedIn]);
}
