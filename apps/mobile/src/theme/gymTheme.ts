import AsyncStorage from '@react-native-async-storage/async-storage';
import { getPublicGym } from '@liftarena/shared/api';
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

/** Where themes come from (the API in the app, fakes in tests). */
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
 * The real source (#23): the public gym endpoint carries the branding and its version (Postgres xmin, which changes on
 * every save). One small request answers both "has it changed?" and "what is it?". Heading fonts other than Inter
 * aren't loaded on mobile yet, so headings fall back to Inter.
 */
export const apiThemeSource: ThemeSource = {
  getVersion: async (_gymId, slug) => (await getPublicGym(slug)).branding.version,
  getTheme: async (gymId, slug) => {
    const { branding } = await getPublicGym(slug);
    return {
      gymId,
      version: branding.version,
      branding: {
        primaryColor: branding.primaryColor,
        secondaryColor: branding.secondaryColor,
        accentColor: branding.accentColor,
        fontFamily: branding.fontFamily,
      },
    };
  },
};
