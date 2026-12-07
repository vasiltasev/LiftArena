/**
 * Design tokens from design/DESIGN.md as code: primitives → semantic Light / Dark maps. CSS variable names match the
 * code syntax set on every Figma variable (var(--color-bg-surface)), so design and code use the same names.
 */

export const neutral = {
  0: '#FFFFFF', 50: '#FAFAFA', 100: '#F4F4F5', 200: '#E4E4E7', 300: '#D4D4D8', 400: '#A1A1AA',
  500: '#71717A', 600: '#52525B', 700: '#3F3F46', 800: '#27272A', 900: '#18181B', 950: '#09090B',
} as const;

const green = { 100: '#DCFCE7', 300: '#86EFAC', 700: '#15803D', 950: '#052E16' } as const;
const amber = { 100: '#FEF3C7', 300: '#FCD34D', 400: '#FBBF24', 700: '#B45309', 950: '#451A03' } as const;
const red = { 100: '#FEE2E2', 300: '#FCA5A5', 600: '#DC2626', 700: '#B91C1C', 950: '#450A0A' } as const;
const blue = { 100: '#DBEAFE', 300: '#93C5FD', 600: '#2563EB', 700: '#1D4ED8', 950: '#172554' } as const;

export type ColorMode = 'light' | 'dark';

/** Semantic color tokens; keys are the CSS variable names without the leading "--". */
export type SemanticColors = Record<
  | 'color-bg-canvas' | 'color-bg-surface' | 'color-bg-surface-raised' | 'color-bg-muted' | 'color-bg-inverse'
  | 'color-text-primary' | 'color-text-secondary' | 'color-text-muted' | 'color-text-disabled' | 'color-text-inverse'
  | 'color-border-default' | 'color-border-strong' | 'color-border-focus'
  | `color-status-${'success' | 'warning' | 'danger' | 'info'}-${'subtle' | 'text' | 'solid' | 'on-solid'}`,
  string
>;

// Status solids are the same in both modes (DESIGN.md); success uses green/700 so white text reaches 4.5:1.
const statusSolid = {
  'color-status-success-solid': green[700], 'color-status-success-on-solid': neutral[0],
  'color-status-warning-solid': amber[400], 'color-status-warning-on-solid': neutral[950],
  'color-status-danger-solid': red[600], 'color-status-danger-on-solid': neutral[0],
  'color-status-info-solid': blue[600], 'color-status-info-on-solid': neutral[0],
} as const;

export const semanticColors: Record<ColorMode, SemanticColors> = {
  light: {
    'color-bg-canvas': neutral[50], 'color-bg-surface': neutral[0], 'color-bg-surface-raised': neutral[0],
    'color-bg-muted': neutral[100], 'color-bg-inverse': neutral[900],
    'color-text-primary': neutral[900], 'color-text-secondary': neutral[600], 'color-text-muted': neutral[500],
    'color-text-disabled': neutral[400], 'color-text-inverse': neutral[0],
    'color-border-default': neutral[200], 'color-border-strong': neutral[300], 'color-border-focus': neutral[900],
    'color-status-success-subtle': green[100], 'color-status-success-text': green[700],
    'color-status-warning-subtle': amber[100], 'color-status-warning-text': amber[700],
    'color-status-danger-subtle': red[100], 'color-status-danger-text': red[700],
    'color-status-info-subtle': blue[100], 'color-status-info-text': blue[700],
    ...statusSolid,
  },
  dark: {
    'color-bg-canvas': neutral[950], 'color-bg-surface': neutral[900], 'color-bg-surface-raised': neutral[800],
    'color-bg-muted': neutral[800], 'color-bg-inverse': neutral[50],
    'color-text-primary': neutral[50], 'color-text-secondary': neutral[300], 'color-text-muted': neutral[400],
    'color-text-disabled': neutral[600], 'color-text-inverse': neutral[950],
    'color-border-default': neutral[800], 'color-border-strong': neutral[700], 'color-border-focus': neutral[50],
    'color-status-success-subtle': green[950], 'color-status-success-text': green[300],
    'color-status-warning-subtle': amber[950], 'color-status-warning-text': amber[300],
    'color-status-danger-subtle': red[950], 'color-status-danger-text': red[300],
    'color-status-info-subtle': blue[950], 'color-status-info-text': blue[300],
    ...statusSolid,
  },
};

/** 4 px grid, same steps as Tailwind (key = token suffix, value = px). */
export const spacing = { '0': 0, '0-5': 2, '1': 4, '2': 8, '3': 12, '4': 16, '5': 20, '6': 24, '8': 32, '10': 40, '12': 48, '16': 64 } as const;

export const radius = { none: 0, sm: 6, md: 10, lg: 14, xl: 20, '2xl': 24, full: 9999 } as const;

/** Heading font presets a gym can choose; every one supports Cyrillic. Body text is always Inter. */
export const headingFonts = ['Inter', 'Manrope', 'Montserrat', 'Roboto', 'Rubik', 'Nunito Sans', 'IBM Plex Sans', 'Open Sans'] as const;
export type HeadingFont = (typeof headingFonts)[number];

/** Neutral LiftArena brand used before a gym is chosen (sign-up, gym picker). */
export const liftArenaBranding = {
  primaryColor: '#4F46E5', secondaryColor: '#1E1B4B', accentColor: '#F59E0B', fontFamily: 'Inter',
} as const;
