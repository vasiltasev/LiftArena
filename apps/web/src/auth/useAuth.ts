import { useQueryClient } from '@tanstack/react-query';
import { useCallback, useSyncExternalStore } from 'react';
import { logout, type TokenResponse } from '@liftarena/shared/api';
import { clearCurrentGym } from '@/gym/currentGym';
import { endSession, getRefreshToken, isSignedIn, startSession, subscribe } from './session';

/** Whether someone is signed in; re-renders on sign-in / sign-out, also from another tab. */
export function useIsSignedIn(): boolean {
  return useSyncExternalStore(subscribe, isSignedIn, isSignedIn);
}

/** Starts a session from POST /auth/login's answer. */
export function signIn(tokens: TokenResponse): void {
  startSession({ accessToken: tokens.accessToken, refreshToken: tokens.refreshToken });
}

/**
 * Signs out: tells the server to end this device's session (so the refresh token is dead even if it was copied), then
 * forgets the tokens and every cached response, so the next person on this computer sees nothing of the last one.
 */
export function useSignOut(): () => Promise<void> {
  const queryClient = useQueryClient();
  return useCallback(async () => {
    const refreshToken = getRefreshToken();
    if (refreshToken) {
      await logout({ refreshToken }).catch(() => undefined); // offline: the token still expires on its own
    }
    endSession();
    clearCurrentGym();
    queryClient.clear();
  }, [queryClient]);
}
