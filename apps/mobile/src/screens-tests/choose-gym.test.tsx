import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen } from '@testing-library/react-native';
import { I18nextProvider } from 'react-i18next';
import { SelectedGymProvider } from '@/gym/SelectedGymProvider';
import { setupApi } from '@/lib/api';
import { i18n } from '@/lib/i18n';
import { ThemeProvider } from '@/theme/ThemeProvider';
import ChooseGym from '@/app/choose-gym';

jest.mock('expo-router', () => ({ router: { replace: jest.fn() } }));

function renderScreen() {
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <I18nextProvider i18n={i18n}>
      <QueryClientProvider client={queryClient}>
        <SelectedGymProvider>
          <ThemeProvider>
            <ChooseGym />
          </ThemeProvider>
        </SelectedGymProvider>
      </QueryClientProvider>
    </I18nextProvider>,
  );
}

beforeAll(setupApi);
afterEach(() => jest.restoreAllMocks());

describe('choose gym screen', () => {
  it('checks the address with the shared Zod schema, in Macedonian', async () => {
    await i18n.changeLanguage('mk');
    await renderScreen();

    await fireEvent.changeText(await screen.findByPlaceholderText('iron-peak'), 'Iron Peak!');
    await fireEvent.press(screen.getByText('Отвори теретана'));

    expect(await screen.findByText('Користете 3–50 мали латинични букви, бројки и цртички, на пр. iron-peak.')).toBeOnTheScreen();
  });

  it('shows the translated API error for an unknown gym', async () => {
    await i18n.changeLanguage('en');
    jest
      .spyOn(globalThis, 'fetch')
      .mockResolvedValue(new Response(JSON.stringify({ status: 404, code: 'tenancy.gym_not_found', traceId: 't-1' }), { status: 404 }));
    await renderScreen();

    await fireEvent.changeText(await screen.findByPlaceholderText('iron-peak'), 'no-such-gym');
    await fireEvent.press(screen.getByText('Open gym'));

    expect(await screen.findByText("This gym doesn't exist or isn't available.")).toBeOnTheScreen();
  });
});
