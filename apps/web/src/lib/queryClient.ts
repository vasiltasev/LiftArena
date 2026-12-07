import { ApiError } from '@liftarena/shared/api';
import { errorKey } from '@liftarena/shared/i18n';
import { MutationCache, QueryClient } from '@tanstack/react-query';
import { toast } from 'sonner';
import { i18n } from '@/lib/i18n';

/**
 * TanStack Query defaults for the whole app.
 *
 * - Retries: only failures that might succeed a moment later (network, 5xx, 429). A 404 or 409 won't change by
 *   asking again, so the error shows immediately.
 * - Errors of reads are shown where the data would be (ErrorMessage inside the page). Errors of writes (mutations)
 *   become a toast, unless the form handles them itself (`meta: { handlesErrors: true }`, e.g. to show field errors).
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
    mutationCache: new MutationCache({
      onError: (error, _variables, _context, mutation) => {
        if (mutation.meta?.handlesErrors) {
          return;
        }
        const code = error instanceof ApiError ? error.code : undefined;
        toast.error(i18n.t(errorKey(code)));
      },
    }),
  });
}

function isRetryable(error: unknown): boolean {
  if (!(error instanceof ApiError)) {
    return false;
  }
  return error.status === 0 || error.status === 429 || error.status >= 500;
}

declare module '@tanstack/react-query' {
  interface Register {
    mutationMeta: { handlesErrors?: boolean };
  }
}
