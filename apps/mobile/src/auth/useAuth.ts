import { useQueryClient } from '@tanstack/react-query';
import Constants from 'expo-constants';
import { router } from 'expo-router';
import { useCallback } from 'react';
import { Platform } from 'react-native';
import { logout, type TokenResponse } from '@liftarena/shared/api';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { forgetPush } from '@/notifications/push';
import { endSession, getRefreshToken, startSession } from './session';

/** "Logged-in devices" shows this name, e.g. "Ana's iPhone" (the phone's own name), or the platform. */
export function deviceName(): string {
  const name = Constants.deviceName?.trim();
  return (name || (Platform.OS === 'ios' ? 'iPhone' : 'Android')).slice(0, 100);
}

export function signIn(tokens: TokenResponse): Promise<void> {
  return startSession({ accessToken: tokens.accessToken, refreshToken: tokens.refreshToken });
}

/**
 * Signs out: the server ends this device's session (the refresh token is dead even if it was copied), then the app
 * forgets the tokens, the chosen gym and every cached response, so the next person on this phone sees nothing.
 */
export function useSignOut(): () => Promise<void> {
  const queryClient = useQueryClient();
  const { clearGym } = useSelectedGym();
  return useCallback(async () => {
    await forgetPush(); // while still signed in: this phone stops getting the person's pushes (#168)
    const refreshToken = await getRefreshToken();
    if (refreshToken) {
      await logout({ refreshToken }).catch(() => undefined); // offline: the token still expires on its own
    }
    await endSession();
    await clearGym();
    queryClient.clear();
    router.replace('/welcome');
  }, [queryClient, clearGym]);
}
