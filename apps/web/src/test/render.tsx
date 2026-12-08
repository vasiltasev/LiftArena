import { render } from '@testing-library/react';
import { StrictMode } from 'react';
import { createMemoryRouter, RouterProvider } from 'react-router';
import { Providers } from '@/app/Providers';
import { routes } from '@/app/routes';
import { i18n } from '@/lib/i18n';
import { createQueryClient } from '@/lib/queryClient';
import type { Language } from '@liftarena/shared/i18n';

/**
 * Renders the real app (real routes, providers, lazy pages) at a URL, in memory instead of the browser address bar.
 * Testing through routes instead of single components catches wiring mistakes (wrong path, missing provider).
 */
export async function renderRoute(path: string, { language = 'en' }: { language?: Language } = {}) {
  await i18n.changeLanguage(language);
  const queryClient = createQueryClient();
  queryClient.setDefaultOptions({ queries: { ...queryClient.getDefaultOptions().queries, retry: false } });
  const router = createMemoryRouter(routes, { initialEntries: [path] });

  return {
    router,
    queryClient,
    ...render(
      // StrictMode like main.tsx: effects run twice in development, and tests should catch code that breaks on that.
      <StrictMode>
        <Providers queryClient={queryClient}>
          <RouterProvider router={router} />
        </Providers>
      </StrictMode>,
    ),
  };
}
