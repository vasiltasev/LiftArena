import { configureApi } from '@liftarena/shared/api';
import { endSession, ensureAccessToken, refreshSession } from '@/auth/session';
import { apiBaseUrl } from '@/lib/env';
import { i18n } from '@/lib/i18n';

/**
 * Connects the generated API client (packages/shared) to this app, once at startup: where the API is, the in-memory
 * access token, the current language (sent as Accept-Language), and what to do when the token has expired.
 */
export function setupApi(): void {
  configureApi({
    baseUrl: apiBaseUrl,
    getAccessToken: ensureAccessToken,
    getLanguage: () => i18n.language,
    refreshAccessToken: refreshSession,
    onUnauthorized: endSession,
  });
}
