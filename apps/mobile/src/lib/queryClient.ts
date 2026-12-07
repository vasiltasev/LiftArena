import { ApiError } from '@liftarena/shared/api';
import { focusManager, QueryClient } from '@tanstack/react-query';
import { AppState, type AppStateStatus } from 'react-native';

/**
 * TanStack Query for React Native. Browsers tell TanStack Query when the tab regains focus; on a phone the
 * equivalent is the app returning to the foreground, so AppState is wired to `focusManager` (stale data refreshes
 * when the member opens the app again). Retries only for failures that might pass later (network, 429, 5xx).
 */
export function createQueryClient(): QueryClient {
  return new QueryClient({
    defaultOptions: {
      queries: {
        staleTime: 30_000,
        retry: (failureCount, error) => failureCount < 2 && isRetryable(error),
      },
      mutations: { retry: false },
    },
  });
}

function isRetryable(error: unknown): boolean {
  return error instanceof ApiError && (error.status === 0 || error.status === 429 || error.status >= 500);
}

export function connectAppStateToQueries(): () => void {
  const subscription = AppState.addEventListener('change', (status: AppStateStatus) => {
    focusManager.setFocused(status === 'active');
  });
  return () => subscription.remove();
}

