import { computeBrand, type GymBrandingInput } from './brand';
import { semanticColors, type ColorMode } from './tokens';

/**
 * CSS variables for one mode and brand: semantic colors (--color-bg-surface, ...) plus brand slots
 * (--brand-primary, ...). Web sets them on <html>; mobile passes them to NativeWind's vars().
 */
export function toCssVariables(mode: ColorMode, branding: GymBrandingInput): Record<string, string> {
  const brand = computeBrand(branding, mode);
  const variables: Record<string, string> = {};

  for (const [name, value] of Object.entries(semanticColors[mode])) {
    variables[`--${name}`] = value;
  }

  Object.assign(variables, {
    '--brand-primary': brand.primary,
    '--brand-primary-hover': brand.primaryHover,
    '--brand-on-primary': brand.onPrimary,
    '--brand-secondary': brand.secondary,
    '--brand-on-secondary': brand.onSecondary,
    '--brand-accent': brand.accent,
    '--brand-on-accent': brand.onAccent,
    '--brand-font-heading': brand.fontHeading,
  });

  return variables;
}

/** The same variables as a CSS rule, e.g. toCssText(':root', vars). */
export function toCssText(selector: string, variables: Record<string, string>): string {
  const body = Object.entries(variables).map(([name, value]) => `  ${name}: ${value};`).join('\n');
  return `${selector} {\n${body}\n}`;
}
