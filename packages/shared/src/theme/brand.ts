import { formatHex, modeLrgb, modeOklab, modeOklch, modeRgb, parse, useMode, wcagContrast } from 'culori/fn';

// culori's tree-shakable entry: register only the colour spaces used here (hex/rgb in, OKLCH for lightness, linear
// RGB for WCAG luminance) instead of all ~30, which keeps ~100 kB out of every app bundle.
// (`useMode` is culori's function name, not a React hook.)
useMode(modeRgb);
useMode(modeLrgb);
useMode(modeOklab);
const oklch = useMode(modeOklch);
import { neutral, semanticColors, type ColorMode, type HeadingFont } from './tokens';

/** What a gym chooses (GymBranding). Everything else is computed, so text stays readable on any brand. */
export interface GymBrandingInput {
  primaryColor: string;
  secondaryColor: string;
  accentColor: string;
  fontFamily?: HeadingFont | string;
}

export interface Brand {
  primary: string;
  primaryHover: string;
  onPrimary: string;
  secondary: string;
  onSecondary: string;
  accent: string;
  onAccent: string;
  fontHeading: string;
}

/** WCAG 2 contrast ratio between two colors (1 to 21). */
export function contrastRatio(a: string, b: string): number {
  return wcagContrast(a, b);
}

/** White or near-black, whichever reads better on the color (DESIGN.md: on-* is computed, target 4.5:1). */
export function onColor(background: string): string {
  return contrastRatio(background, neutral[0]) >= contrastRatio(background, neutral[950]) ? neutral[0] : neutral[950];
}

/** Moves a color's OKLCH lightness (perceptual, so hue and chroma stay the same). */
export function adjustLightness(color: string, delta: number): string {
  const value = oklch(parse(color));
  if (!value) {
    throw new Error(`Not a color: ${color}`);
  }

  return formatHex({ ...value, l: Math.min(1, Math.max(0, value.l + delta)) });
}

/**
 * Dark mode: a dark brand color (Iron Peak's red) is under 3:1 against the dark surface, too faint for icons and
 * the active tab. Raise its lightness in small steps until it reaches 3:1.
 */
export function ensureContrast(color: string, background: string, minimum: number): string {
  let result = color;
  for (let i = 0; i < 50 && contrastRatio(result, background) < minimum; i++) {
    result = adjustLightness(result, 0.02);
  }

  return result;
}

/** Lower-case #rrggbb, so computed and unchanged colors look the same. */
export function normalizeHex(color: string): string {
  const hex = formatHex(parse(color));
  if (!hex) {
    throw new Error(`Not a color: ${color}`);
  }

  return hex;
}

export function computeBrand(input: GymBrandingInput, mode: ColorMode): Brand {
  const surface = semanticColors[mode]['color-bg-surface'];
  const base = normalizeHex(input.primaryColor);
  const primary = mode === 'dark' ? ensureContrast(base, surface, 3) : base;

  return {
    primary,
    primaryHover: adjustLightness(primary, mode === 'dark' ? 0.08 : -0.08),
    onPrimary: onColor(primary),
    secondary: normalizeHex(input.secondaryColor),
    onSecondary: onColor(input.secondaryColor),
    accent: normalizeHex(input.accentColor),
    onAccent: onColor(input.accentColor),
    fontHeading: input.fontFamily ?? 'Inter',
  };
}

/** For the Branding page warning: can on-primary reach 4.5:1 with white or near-black? */
export function checkBranding(input: GymBrandingInput): { onPrimaryContrast: number; readable: boolean } {
  const ratio = contrastRatio(input.primaryColor, onColor(input.primaryColor));
  return { onPrimaryContrast: Math.round(ratio * 10) / 10, readable: ratio >= 4.5 };
}
