import AsyncStorage from '@react-native-async-storage/async-storage';
import type { GymBrandingInput } from '@liftarena/shared/theme';

/**
 * The selected gym's theme, cached on the phone.
 *
 * One app serves every gym, so the colours come from the server. The cached copy is shown instantly at start (also
 * offline); then the app asks for the current branding `version` (GymBranding.Version) and downloads the theme
 * again only when it changed. Without the cache, every start would flash the neutral LiftArena colours first.
 */

export interface GymTheme {
  gymId: string;
  version: number;
  branding: GymBrandingInput;
}

const cacheKey = (gymId: string) => `liftarena.gymTheme.${gymId}`;

export async function readCachedTheme(gymId: string): Promise<GymTheme | null> {
  try {
    const raw = await AsyncStorage.getItem(cacheKey(gymId));
    return raw ? (JSON.parse(raw) as GymTheme) : null;
  } catch {
    return null; // unreadable cache: behave as if empty
  }
}

export async function writeCachedTheme(theme: GymTheme): Promise<void> {
  await AsyncStorage.setItem(cacheKey(theme.gymId), JSON.stringify(theme)).catch(() => undefined);
}

/** Where themes come from. Replaced by the real API in #23 (branding + version on the public gym endpoint). */
export interface ThemeSource {
  /** Cheap check: the current branding version. */
  getVersion(gymId: string, slug: string): Promise<number>;
  /** Full theme (later: also logo URL to prefetch). */
  getTheme(gymId: string, slug: string): Promise<GymTheme>;
}

/**
 * Returns the theme to show now (cached, or null) and a promise of a newer one, if the server has it.
 * Network failures keep the cached theme.
 */
export async function loadGymTheme(
  gymId: string,
  slug: string,
  source: ThemeSource,
): Promise<{ cached: GymTheme | null; fresh: Promise<GymTheme | null> }> {
  const cached = await readCachedTheme(gymId);

  const fresh = (async () => {
    try {
      const version = await source.getVersion(gymId, slug);
      if (cached && cached.version === version) {
        return null; // unchanged: nothing to download
      }
      const theme = await source.getTheme(gymId, slug);
      await writeCachedTheme(theme);
      return theme;
    } catch {
      return null;
    }
  })();

  return { cached, fresh };
}

/**
 * Stand-in until #23 adds branding to the API: the two demo gyms from DESIGN.md (Iron Peak red on purpose, to test
 * that the brand never looks like the danger colour; Zen Flow teal). Other gyms get LiftArena's neutral theme.
 */
const demoBranding: Record<string, GymBrandingInput> = {
  'iron-peak': { primaryColor: '#B91C1C', secondaryColor: '#1F2937', accentColor: '#F59E0B', fontFamily: 'Montserrat' },
  'zen-flow': { primaryColor: '#0F766E', secondaryColor: '#334155', accentColor: '#F472B6', fontFamily: 'Manrope' },
};

export const stubThemeSource: ThemeSource = {
  getVersion: () => Promise.resolve(1),
  getTheme: (gymId, slug) =>
    Promise.resolve({
      gymId,
      version: 1,
      branding: demoBranding[slug] ?? { primaryColor: '#4F46E5', secondaryColor: '#1E1B4B', accentColor: '#F59E0B' },
    }),
};
