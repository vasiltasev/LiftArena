/**
 * NativeWind 4 runs on Tailwind 3 (the web app uses Tailwind 4); both read the same tokens from @liftarena/shared,
 * so the colours are identical.
 *
 * No colour is written here: every colour is a CSS variable that ThemeProvider sets at runtime with NativeWind's
 * `vars()` from the shared theme (semantic tokens for the mode + the selected gym's computed brand). Switching gym or
 * light/dark swaps variables; no styles are rebuilt. The names match the web app's.
 */
const v = (name) => `var(--${name})`;

/** @type {import('tailwindcss').Config} */
module.exports = {
  content: ['./src/**/*.{ts,tsx}'],
  presets: [require('nativewind/preset')],
  theme: {
    extend: {
      colors: {
        canvas: v('color-bg-canvas'),
        surface: v('color-bg-surface'),
        'surface-raised': v('color-bg-surface-raised'),
        muted: v('color-bg-muted'),
        inverse: v('color-bg-inverse'),
        foreground: v('color-text-primary'),
        'muted-foreground': v('color-text-secondary'),
        subtle: v('color-text-muted'),
        disabled: v('color-text-disabled'),
        'on-inverse': v('color-text-inverse'),
        border: v('color-border-default'),
        strong: v('color-border-strong'),
        focus: v('color-border-focus'),
        primary: v('brand-primary'),
        'primary-hover': v('brand-primary-hover'),
        'primary-foreground': v('brand-on-primary'),
        'brand-secondary': v('brand-secondary'),
        'on-brand-secondary': v('brand-on-secondary'),
        'brand-accent': v('brand-accent'),
        'on-brand-accent': v('brand-on-accent'),
        ...Object.fromEntries(
          ['success', 'warning', 'danger', 'info'].flatMap((status) => [
            [`${status}-subtle`, v(`color-status-${status}-subtle`)],
            [`${status}-text`, v(`color-status-${status}-text`)],
            [status, v(`color-status-${status}-solid`)],
            [`on-${status}`, v(`color-status-${status}-on-solid`)],
          ]),
        ),
      },
      // React Native needs one font family per weight (it can't synthesise bold from a regular file).
      fontFamily: {
        inter: ['Inter_400Regular'],
        'inter-medium': ['Inter_500Medium'],
        'inter-semibold': ['Inter_600SemiBold'],
        'inter-bold': ['Inter_700Bold'],
      },
      borderRadius: { sm: '6px', md: '10px', lg: '14px', xl: '20px', '2xl': '24px' },
    },
  },
};
