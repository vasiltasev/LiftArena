import { createContext, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import { liftArenaBranding, type ColorMode, type GymBrandingInput } from '@liftarena/shared/theme';
import { ensureHeadingFont } from './headingFont';
import { applyTheme, readThemePreference, saveThemePreference, systemMode, type ThemePreference } from './theme';

interface ThemeContextValue {
  /** What the user chose: light, dark or follow the system. */
  preference: ThemePreference;
  /** What is shown now. */
  mode: ColorMode;
  setPreference: (preference: ThemePreference) => void;
  /** The gym brand in use; LiftArena's neutral indigo until a gym is chosen (DESIGN.md). */
  setBranding: (branding: GymBrandingInput | null) => void;
}

const ThemeContext = createContext<ThemeContextValue | null>(null);

export function ThemeProvider({ children }: { children: ReactNode }) {
  const [preference, setPreferenceState] = useState<ThemePreference>(readThemePreference);
  const [system, setSystem] = useState<ColorMode>(systemMode);
  const [branding, setBranding] = useState<GymBrandingInput | null>(null);
  const mode = preference === 'system' ? system : preference;

  useEffect(() => {
    applyTheme(mode, branding ?? liftArenaBranding);
    ensureHeadingFont(branding?.fontFamily);
  }, [mode, branding]);

  useEffect(() => {
    if (preference !== 'system' || typeof window.matchMedia !== 'function') {
      return;
    }
    const query = window.matchMedia('(prefers-color-scheme: dark)');
    const onChange = () => setSystem(query.matches ? 'dark' : 'light');
    query.addEventListener('change', onChange);
    return () => query.removeEventListener('change', onChange);
  }, [preference]);

  const value = useMemo<ThemeContextValue>(
    () => ({
      preference,
      mode,
      setPreference: (next) => {
        saveThemePreference(next);
        setPreferenceState(next);
      },
      setBranding,
    }),
    [preference, mode],
  );

  return <ThemeContext value={value}>{children}</ThemeContext>;
}

export function useTheme(): ThemeContextValue {
  const context = useContext(ThemeContext);
  if (!context) {
    throw new Error('useTheme must be used inside ThemeProvider');
  }
  return context;
}
