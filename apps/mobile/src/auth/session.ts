import * as SecureStore from 'expo-secure-store';
import { useSyncExternalStore } from 'react';
import { apiBaseUrl } from '@/lib/env';

/**
 * Login tokens on mobile (ADR 0007): both tokens live in Expo SecureStore (iOS Keychain / Android Keystore, encrypted
 * by the operating system and unreadable to other apps). The access token is also kept in memory so every request
 * doesn't wait for the keychain.
 *
 * Refresh rotation and "one refresh for many parallel 401s" are handled by the shared fetcher (packages/shared). Unlike
 * the web, there is only ever one instance of the app, so no cross-tab lock is needed.
 *
 * The session status is a tiny store screens subscribe to (`useSessionStatus`): "loading" until SecureStore has been
 * read at start, then "signedIn" / "signedOut". When the server ends the session (refresh refused), the status turns
 * "signedOut" and the navigation sends the person to the welcome screen.
 */

const accessKey = 'liftarena.accessToken';
const refreshKey = 'liftarena.refreshToken';
const refreshPath = '/api/v1/auth/refresh';

export type SessionStatus = 'loading' | 'signedIn' | 'signedOut';

let accessToken: string | null = null;
let loaded = false;
let status: SessionStatus = 'loading';
const listeners = new Set<() => void>();

export interface SessionTokens {
  accessToken: string;
  refreshToken: string;
}

function setStatus(next: SessionStatus): void {
  if (status !== next) {
    status = next;
    listeners.forEach((listener) => listener());
  }
}

/** Reads SecureStore once at start: a stored refresh token means the person is still signed in. */
export async function loadSession(): Promise<SessionStatus> {
  const [access, refresh] = await Promise.all([SecureStore.getItemAsync(accessKey), SecureStore.getItemAsync(refreshKey)]);
  accessToken = access;
  loaded = true;
  setStatus(refresh ? 'signedIn' : 'signedOut');
  return status;
}

export function getSessionStatus(): SessionStatus {
  return status;
}

export function subscribeToSession(listener: () => void): () => void {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

export function useSessionStatus(): SessionStatus {
  return useSyncExternalStore(subscribeToSession, getSessionStatus, getSessionStatus);
}

/** Reads the stored access token once at startup; afterwards the in-memory copy is used. */
export async function getAccessToken(): Promise<string | null> {
  if (!loaded) {
    accessToken = await SecureStore.getItemAsync(accessKey);
    loaded = true;
  }
  return accessToken;
}

/** For POST /auth/logout, which ends this device's session on the server. */
export function getRefreshToken(): Promise<string | null> {
  return SecureStore.getItemAsync(refreshKey);
}

export async function startSession(tokens: SessionTokens): Promise<void> {
  accessToken = tokens.accessToken;
  loaded = true;
  await Promise.all([
    SecureStore.setItemAsync(accessKey, tokens.accessToken),
    SecureStore.setItemAsync(refreshKey, tokens.refreshToken),
  ]);
  setStatus('signedIn');
}

export async function endSession(): Promise<void> {
  accessToken = null;
  loaded = true;
  await Promise.all([SecureStore.deleteItemAsync(accessKey), SecureStore.deleteItemAsync(refreshKey)]);
  setStatus('signedOut');
}

/** Exchanges the refresh token for a new pair (the old one stops working). Called by the shared fetcher on a 401. */
export async function refreshSession(): Promise<boolean> {
  const refreshToken = await SecureStore.getItemAsync(refreshKey);
  if (!refreshToken) {
    return false;
  }

  let response: Response;
  try {
    // Plain fetch, not apiFetch: a 401 here must not trigger another refresh.
    response = await fetch(`${apiBaseUrl}${refreshPath}`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
      body: JSON.stringify({ refreshToken }),
    });
  } catch {
    return false; // offline: keep the tokens, try again later
  }

  if (!response.ok) {
    await endSession(); // expired, revoked or reused
    return false;
  }

  await startSession((await response.json()) as SessionTokens);
  return true;
}
