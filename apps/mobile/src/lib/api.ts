import { configureApi } from '@liftarena/shared/api';
import { endSession, getAccessToken, refreshSession } from '@/auth/session';
import { apiBaseUrl } from '@/lib/env';
import { i18n } from '@/lib/i18n';

/** Connects the generated API client (packages/shared) to this app, once at startup. Same fetcher as the web app. */
export function setupApi(): void {
  configureApi({
    baseUrl: apiBaseUrl,
    getAccessToken,
    getLanguage: () => i18n.language,
    refreshAccessToken: refreshSession,
    onUnauthorized: () => void endSession(),
  });
}
