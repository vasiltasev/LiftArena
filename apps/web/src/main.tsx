import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { createBrowserRouter, RouterProvider } from 'react-router';
import { Providers } from '@/app/Providers';
import { routes } from '@/app/routes';
import { setupApi } from '@/lib/api';
import { createQueryClient } from '@/lib/queryClient';
import { applyTheme, readThemePreference, resolveMode } from '@/theme/theme';
import '@/styles/index.css';

// Colours before the first paint (no light flash for dark-mode users); ThemeProvider takes over after.
applyTheme(resolveMode(readThemePreference()));
setupApi();

const router = createBrowserRouter(routes);

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <Providers queryClient={createQueryClient()}>
      <RouterProvider router={router} />
    </Providers>
  </StrictMode>,
);
