import { liftArenaBranding, toCssVariables, type ColorMode, type GymBrandingInput } from '@liftarena/shared/theme';

/**
 * Applies a mode and a gym brand to the page by writing CSS variables onto <html> (see styles/index.css).
 * Kept outside React so main.tsx can call it before the first render: the first paint already has the right colours,
 * with no white flash for dark-mode users.
 */

export type ThemePreference = ColorMode | 'system';

const storageKey = 'liftarena.theme';

export function readThemePreference(): ThemePreference {
  try {
    const saved = localStorage.getItem(storageKey);
    if (saved === 'light' || saved === 'dark' || saved === 'system') {
      return saved;
    }
  } catch {
    // storage blocked
  }
  return 'system';
}

export function saveThemePreference(preference: ThemePreference): void {
  try {
    localStorage.setItem(storageKey, preference);
  } catch {
    // storage blocked: the choice lasts for this tab only
  }
}

export function systemMode(): ColorMode {
  return typeof window.matchMedia === 'function' && window.matchMedia('(prefers-color-scheme: dark)').matches
    ? 'dark'
    : 'light';
}

export function resolveMode(preference: ThemePreference): ColorMode {
  return preference === 'system' ? systemMode() : preference;
}

export function applyTheme(mode: ColorMode, branding: GymBrandingInput = liftArenaBranding, root = document.documentElement): void {
  for (const [name, value] of Object.entries(toCssVariables(mode, branding))) {
    root.style.setProperty(name, value);
  }
  root.dataset.theme = mode;
  root.style.colorScheme = mode; // native controls (scrollbars, date pickers) match
}
