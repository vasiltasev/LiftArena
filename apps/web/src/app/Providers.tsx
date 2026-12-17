import { QueryClientProvider, type QueryClient } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { I18nextProvider } from 'react-i18next';
import { Toaster } from '@/components/Toaster';
import { i18n } from '@/lib/i18n';
import { LiveProvider } from '@/live/live';
import { ThemeProvider } from '@/theme/ThemeProvider';

/** Everything every screen needs. Tests wrap screens in the same providers, so they run like the real app. */
export function Providers({ queryClient, children }: { queryClient: QueryClient; children: ReactNode }) {
  return (
    <I18nextProvider i18n={i18n}>
      <QueryClientProvider client={queryClient}>
        <LiveProvider enabled={import.meta.env.MODE !== 'test'}>
          <ThemeProvider>
            {children}
            <Toaster />
          </ThemeProvider>
        </LiveProvider>
      </QueryClientProvider>
    </I18nextProvider>
  );
}
