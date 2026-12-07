import { describe, expect, it } from 'vitest';
import { checkBranding, computeBrand, contrastRatio } from './brand';
import { liftArenaBranding, semanticColors } from './tokens';
import { toCssVariables } from './css';

const ironPeak = { primaryColor: '#B91C1C', secondaryColor: '#1F2937', accentColor: '#F59E0B', fontFamily: 'Montserrat' };
const zenFlow = { primaryColor: '#0F766E', secondaryColor: '#334155', accentColor: '#F472B6', fontFamily: 'Manrope' };
const darkSurface = semanticColors.dark['color-bg-surface'];

describe('computeBrand', () => {
  it.each([ironPeak, zenFlow, liftArenaBranding])('on-colors reach 4.5:1 (%o)', (branding) => {
    for (const mode of ['light', 'dark'] as const) {
      const brand = computeBrand(branding, mode);
      expect(contrastRatio(brand.primary, brand.onPrimary)).toBeGreaterThanOrEqual(4.5);
      expect(contrastRatio(brand.secondary, brand.onSecondary)).toBeGreaterThanOrEqual(4.5);
      expect(contrastRatio(brand.accent, brand.onAccent)).toBeGreaterThanOrEqual(4.5);
    }
  });

  it('lightens a dark primary in dark mode until it reaches 3:1 (Iron Peak red)', () => {
    expect(contrastRatio(ironPeak.primaryColor, darkSurface)).toBeLessThan(3);

    const dark = computeBrand(ironPeak, 'dark');
    expect(dark.primary).not.toBe(ironPeak.primaryColor.toLowerCase());
    expect(contrastRatio(dark.primary, darkSurface)).toBeGreaterThanOrEqual(3);
  });

  it('keeps a primary that is already readable in dark mode (Zen Flow teal)', () => {
    expect(computeBrand(zenFlow, 'dark').primary).toBe(zenFlow.primaryColor.toLowerCase());
  });

  it('hover is darker in light mode and lighter in dark mode', () => {
    const light = computeBrand(zenFlow, 'light');
    const dark = computeBrand(zenFlow, 'dark');
    expect(contrastRatio(light.primaryHover, '#FFFFFF')).toBeGreaterThan(contrastRatio(light.primary, '#FFFFFF'));
    expect(contrastRatio(dark.primaryHover, darkSurface)).toBeGreaterThan(contrastRatio(dark.primary, darkSurface));
  });

  it('warns about the rare colors that neither white nor near-black text can sit on', () => {
    // Only a narrow band of mid-luminance colors fails both (grey #777777: 4.48 with white, 4.44 with near-black);
    // a mid green like #4C9A2A passes with near-black text (5.6:1).
    expect(checkBranding(ironPeak).readable).toBe(true);
    expect(checkBranding({ ...ironPeak, primaryColor: '#4C9A2A' }).readable).toBe(true);
    expect(checkBranding({ ...ironPeak, primaryColor: '#777777' }).readable).toBe(false);
  });
});

describe('toCssVariables', () => {
  it('produces the semantic and brand variables', () => {
    const variables = toCssVariables('light', ironPeak);
    expect(variables['--color-bg-surface']).toBe('#FFFFFF');
    expect(variables['--brand-primary']).toBe('#b91c1c');
    expect(variables['--brand-on-primary']).toBe('#FFFFFF');
    expect(variables['--brand-font-heading']).toBe('Montserrat');
  });
});
