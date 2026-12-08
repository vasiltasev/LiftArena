import { apiBaseUrl } from '@/lib/env';

/**
 * Login tokens on the web (ADR 0007):
 * - The access token (short-lived JWT) lives only in this module's memory. A script injected by an XSS bug can't find
 *   it in storage, and closing the tab forgets it.
 * - The refresh token is kept in localStorage so a reload doesn't sign the user out. It is protected by the server:
 *   every refresh rotates it (the old one stops working) and using an old one again revokes the device's tokens.
 *   When LiftArena gets its own domain, the refresh token moves to an httpOnly cookie and this file shrinks.
 */

const refreshTokenKey = 'liftarena.refreshToken';
const refreshPath = '/api/v1/auth/refresh';

let accessToken: string | null = null;
const listeners = new Set<() => void>();

export interface SessionTokens {
  accessToken: string;
  refreshToken: string;
}

export function getAccessToken(): string | null {
  return accessToken;
}

/**
 * The token for an API request. After a page reload the access token (memory only) is gone while the refresh token
 * is still stored: without this, the first request would go out without a token, get 401 and sign the user out.
 * So a missing access token is restored from the refresh token first; parallel requests share that one refresh.
 */
let restoring: Promise<boolean> | null = null;

export async function ensureAccessToken(): Promise<string | null> {
  if (accessToken === null && readRefreshToken() !== null) {
    restoring ??= refreshSession().finally(() => {
      restoring = null;
    });
    await restoring;
  }
  return accessToken;
}

/** The stored refresh token, for POST /auth/logout (which ends this device's session on the server). */
export function getRefreshToken(): string | null {
  return readRefreshToken();
}

export function isSignedIn(): boolean {
  return accessToken !== null || readRefreshToken() !== null;
}

export function startSession(tokens: SessionTokens): void {
  accessToken = tokens.accessToken;
  writeRefreshToken(tokens.refreshToken);
  notify();
}

export function endSession(): void {
  accessToken = null;
  writeRefreshToken(null);
  notify();
}

/** For React (useSyncExternalStore): re-render when the user signs in or out, also in another tab. */
export function subscribe(listener: () => void): () => void {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

/**
 * Exchanges the refresh token for a new pair. The shared fetcher calls this on a 401 and retries the request once.
 *
 * Several tabs share one refresh token. If two tabs refreshed at the same moment, the second would send a token the
 * first had just rotated away, and the server's reuse detection would sign the device out. The Web Locks API makes
 * tabs take turns: inside the lock each tab reads the *current* refresh token, which may already be the one another
 * tab received. (The fetcher separately makes parallel requests in one tab share a single refresh.)
 */
export async function refreshSession(): Promise<boolean> {
  const locks = typeof navigator !== 'undefined' ? navigator.locks : undefined;
  return locks ? locks.request('liftarena-token-refresh', rotate) : rotate();
}

async function rotate(): Promise<boolean> {
  const refreshToken = readRefreshToken();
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
    return false; // offline: keep the refresh token, the next request can try again
  }

  if (!response.ok) {
    endSession(); // expired, revoked or reused: the server won't accept this token again
    return false;
  }

  startSession((await response.json()) as SessionTokens);
  return true;
}

function readRefreshToken(): string | null {
  try {
    return localStorage.getItem(refreshTokenKey);
  } catch {
    return null; // storage blocked (private mode, policy): behave as signed out
  }
}

function writeRefreshToken(value: string | null): void {
  try {
    if (value === null) {
      localStorage.removeItem(refreshTokenKey);
    } else {
      localStorage.setItem(refreshTokenKey, value);
    }
  } catch {
    // storage blocked: the session lasts until the tab closes
  }
}

function notify(): void {
  listeners.forEach((listener) => listener());
}

// Signing out in one tab removes the refresh token; other tabs notice and drop their access token too.
if (typeof window !== 'undefined') {
  window.addEventListener('storage', (event) => {
    if (event.key === refreshTokenKey && event.newValue === null) {
      accessToken = null;
      notify();
    }
  });
}
