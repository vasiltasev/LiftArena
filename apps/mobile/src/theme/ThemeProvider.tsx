import AsyncStorage from '@react-native-async-storage/async-storage';
import { vars } from 'nativewind';
import { createContext, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import { useColorScheme, View } from 'react-native';
import { liftArenaBranding, toCssVariables, type ColorMode, type GymBrandingInput } from '@liftarena/shared/theme';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { apiThemeSource, loadGymTheme, type ThemeSource } from './gymTheme';
import { defaultHeadingFont, loadHeadingFont } from './headingFonts';

export type ThemePreference = ColorMode | 'system';

interface ThemeContextValue {
  preference: ThemePreference;
  mode: ColorMode;
  setPreference: (preference: ThemePreference) => void;
  /**
   * The same values as the CSS variables, for the few places that need a real colour instead of a className
   * (React Navigation's tab bar and headers, the status bar, icon colours).
   */
  palette: Record<string, string>;
  /** The loaded heading font of the selected gym (Inter until it's loaded, or for the LiftArena brand). */
  headingFont: string;
}

const storageKey = 'liftarena.theme';
const ThemeContext = createContext<ThemeContextValue | null>(null);

/**
 * Applies light / dark and the selected gym's brand. The shared theme computes the variables (contrast-safe
 * on-colours, dark-mode primary lightened); NativeWind's `vars()` hands them to every `className` below this View.
 */
export function ThemeProvider({ children, source = apiThemeSource }: { children: ReactNode; source?: ThemeSource }) {
  const system = useColorScheme();
  const { gym } = useSelectedGym();
  const [preference, setPreferenceState] = useState<ThemePreference>('system');
  // Remembered together with the gym it belongs to, so switching gym never shows the previous gym's colours.
  const [loaded, setLoaded] = useState<{ gymId: string; branding: GymBrandingInput } | null>(null);
  const branding = gym && loaded?.gymId === gym.id ? loaded.branding : null;
  const family = branding?.fontFamily;
  const [font, setFont] = useState<{ family: string | undefined; name: string }>({ family: undefined, name: defaultHeadingFont });
  const headingFont = font.family === family ? font.name : defaultHeadingFont;

  useEffect(() => {
    AsyncStorage.getItem(storageKey)
      .then((saved) => {
        if (saved === 'light' || saved === 'dark' || saved === 'system') {
          setPreferenceState(saved);
        }
      })
      .catch(() => undefined);
  }, []);

  useEffect(() => {
    if (!gym) {
      return;
    }

    let active = true;
    void loadGymTheme(gym.id, gym.slug, source).then(({ cached, fresh }) => {
      if (!active) return;
      if (cached) setLoaded({ gymId: gym.id, branding: cached.branding });
      void fresh.then((theme) => {
        if (active && theme) setLoaded({ gymId: gym.id, branding: theme.branding });
      });
    });
    return () => {
      active = false;
    };
  }, [gym, source]);

  // The brand's heading font: loaded once, then titles switch to it (Inter in the meantime, never a blank title).
  useEffect(() => {
    let active = true;
    void loadHeadingFont(family).then((name) => {
      if (active) setFont({ family, name });
    });
    return () => {
      active = false;
    };
  }, [family]);

  const mode: ColorMode = preference === 'system' ? (system === 'dark' ? 'dark' : 'light') : preference;
  const palette = useMemo(() => toCssVariables(mode, branding ?? liftArenaBranding), [mode, branding]);

  const value = useMemo<ThemeContextValue>(
    () => ({
      preference,
      mode,
      palette,
      headingFont,
      setPreference: (next) => {
        setPreferenceState(next);
        void AsyncStorage.setItem(storageKey, next).catch(() => undefined);
      },
    }),
    [preference, mode, palette, headingFont],
  );

  return (
    <ThemeContext value={value}>
      <View style={[{ flex: 1 }, vars(palette)]} className="bg-canvas">
        {children}
      </View>
    </ThemeContext>
  );
}

export function useTheme(): ThemeContextValue {
  const context = useContext(ThemeContext);
  if (!context) {
    throw new Error('useTheme must be used inside ThemeProvider');
  }
  return context;
}
