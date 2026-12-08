import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render } from '@testing-library/react-native';
import type { ReactElement } from 'react';
import { I18nextProvider } from 'react-i18next';
import { SelectedGymProvider } from '@/gym/SelectedGymProvider';
import { i18n } from '@/lib/i18n';
import { ThemeProvider } from '@/theme/ThemeProvider';

/** Renders a screen inside the app's providers (like the root layout does), with retries off. */
export function renderScreen(screen: ReactElement) {
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false }, mutations: { retry: false } } });
  return render(
    <I18nextProvider i18n={i18n}>
      <QueryClientProvider client={queryClient}>
        <SelectedGymProvider>
          <ThemeProvider>{screen}</ThemeProvider>
        </SelectedGymProvider>
      </QueryClientProvider>
    </I18nextProvider>,
  );
}

type Handler = (request: { method: string; url: string; body: unknown }) => { status: number; body?: unknown } | undefined;

/**
 * A fake API on top of fetch: each request goes to the first handler that answers it; anything unanswered fails the
 * test, so no request goes unnoticed. Returns the requests made, for assertions.
 */
export function fakeApi(...handlers: Handler[]) {
  const requests: { method: string; url: string; body: unknown }[] = [];
  jest.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
    const url = String(input);
    const method = init?.method ?? 'GET';
    const body = typeof init?.body === 'string' ? (JSON.parse(init.body) as unknown) : init?.body;
    const request = { method, url, body };
    requests.push(request);
    for (const handler of handlers) {
      const answer = handler(request);
      if (answer) {
        return new Response(answer.body === undefined ? null : JSON.stringify(answer.body), { status: answer.status });
      }
    }
    throw new Error(`Unexpected request ${method} ${url}`);
  });
  return requests;
}

/** Matches METHOD + path (ignoring the host); `answer` may depend on the request. */
export function on(method: string, path: string | RegExp, answer: Parameters<Handler>[0] extends infer R ? ((request: R) => { status: number; body?: unknown }) | { status: number; body?: unknown } : never): Handler {
  return (request) => {
    const pathname = new URL(request.url).pathname;
    const matches = request.method === method && (typeof path === 'string' ? pathname === path : path.test(pathname));
    if (!matches) return undefined;
    return typeof answer === 'function' ? answer(request) : answer;
  };
}
