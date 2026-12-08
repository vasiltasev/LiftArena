import AsyncStorage from '@react-native-async-storage/async-storage';
import { setupApi } from '@/lib/api';
import { apiThemeSource, loadGymTheme, type GymTheme, type ThemeSource } from './gymTheme';

const ironPeak = (version: number): GymTheme => ({
  gymId: 'gym-1',
  version,
  branding: { primaryColor: version === 1 ? '#B91C1C' : '#7F1D1D', secondaryColor: '#1F2937', accentColor: '#F59E0B' },
});

function sourceAt(version: number) {
  return {
    getVersion: jest.fn().mockResolvedValue(version),
    getTheme: jest.fn().mockResolvedValue(ironPeak(version)),
  } satisfies ThemeSource;
}

beforeEach(() => AsyncStorage.clear());

describe('gym theme cache (GymBranding.Version)', () => {
  it('downloads and caches the theme on first use', async () => {
    const source = sourceAt(1);

    const { cached, fresh } = await loadGymTheme('gym-1', 'iron-peak', source);

    expect(cached).toBeNull();
    await expect(fresh).resolves.toEqual(ironPeak(1));
    expect(JSON.parse((await AsyncStorage.getItem('liftarena.gymTheme.gym-1'))!)).toEqual(ironPeak(1));
  });

  it('shows the cached theme at once and skips the download when the version is unchanged', async () => {
    await loadGymTheme('gym-1', 'iron-peak', sourceAt(1)).then((r) => r.fresh);
    const source = sourceAt(1);

    const { cached, fresh } = await loadGymTheme('gym-1', 'iron-peak', source);

    expect(cached).toEqual(ironPeak(1));
    await expect(fresh).resolves.toBeNull();
    expect(source.getTheme).not.toHaveBeenCalled();
  });

  it('downloads again when the gym changed its branding', async () => {
    await loadGymTheme('gym-1', 'iron-peak', sourceAt(1)).then((r) => r.fresh);

    const { cached, fresh } = await loadGymTheme('gym-1', 'iron-peak', sourceAt(2));

    expect(cached?.version).toBe(1);
    await expect(fresh).resolves.toEqual(ironPeak(2));
  });

  it('keeps the cached theme when the network fails', async () => {
    await loadGymTheme('gym-1', 'iron-peak', sourceAt(1)).then((r) => r.fresh);
    const offline: ThemeSource = { getVersion: () => Promise.reject(new TypeError('Network request failed')), getTheme: jest.fn() };

    const { cached, fresh } = await loadGymTheme('gym-1', 'iron-peak', offline);

    expect(cached).toEqual(ironPeak(1));
    await expect(fresh).resolves.toBeNull();
  });
});

describe('theme from the API', () => {
  it('reads branding and version from the public gym page', async () => {
    setupApi();
    jest.spyOn(globalThis, 'fetch').mockResolvedValue(
      new Response(
        JSON.stringify({
          id: 'g-1',
          slug: 'iron-peak',
          name: 'Iron Peak',
          tagline: null,
          status: 'Active',
          branding: { primaryColor: '#B91C1C', secondaryColor: '#1F2937', accentColor: '#F59E0B', fontFamily: 'Montserrat', version: 42 },
        }),
        { status: 200 },
      ),
    );

    const theme = await apiThemeSource.getTheme('g-1', 'iron-peak');

    expect(theme).toEqual({
      gymId: 'g-1',
      version: 42,
      branding: { primaryColor: '#B91C1C', secondaryColor: '#1F2937', accentColor: '#F59E0B', fontFamily: 'Montserrat' },
    });
    jest.restoreAllMocks();
  });
});
