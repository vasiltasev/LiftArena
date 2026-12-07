# apps/mobile

The Expo (React Native) app for members, trainers and specialists: QR check-in, bookings, appointments, workout
logging, messaging. One app for all gyms, themed per selected gym.

Expo SDK 58 (React Native 0.88, React 19.3.0 as pinned by the SDK), Expo Router, TanStack Query, React Hook Form + Zod,
NativeWind 4 (Tailwind 3), react-i18next + expo-localization, Expo SecureStore. Tests: Jest (`jest-expo`) + React
Native Testing Library.

## Run on your phone (Expo Go)

1. Install **Expo Go** from the App Store / Play Store (it must support SDK 58).
2. Start the API so the phone can reach it (it listens on your network, not just this PC):

   ```bash
   docker compose up -d db migrate
   dotnet run --project apps/api/src/LiftArena.Host --launch-profile lan
   ```

   The first time, Windows asks whether to allow the API through the firewall: allow it on **private** networks.
3. Start the app's dev server and scan the QR code (Android: in Expo Go; iPhone: with the Camera app):

   ```bash
   pnpm --filter @liftarena/mobile start
   ```

   Phone and PC must be on the same Wi-Fi. The app finds the API by itself: Expo Go loads the JavaScript from the dev
   server on your PC, and the API is on the same PC at port 5080 (`src/lib/env.ts`). To use another API, set
   `EXPO_PUBLIC_API_URL`.
4. In the app, tap a demo gym (`iron-peak` / `zen-flow`, seeded in Development) and switch language / theme in Profile.

| Script | What it does |
|---|---|
| `start` | Expo dev server (QR code for Expo Go) |
| `test` | Jest + React Native Testing Library |
| `lint` / `typecheck` | ESLint (workspace rules + React hooks) / `tsc` |

## Layout

```
src/
  app/             screens (Expo Router: file = screen, (tabs)/ = the member tab bar)
  auth/            session: tokens in SecureStore, refresh rotation (ADR 0007)
  components/      Button, ErrorMessage, Screen, Segmented
  gym/             the selected gym (remembered)
  lib/             API setup, API address, i18n, TanStack Query client
  theme/           ThemeProvider (mode + gym brand as NativeWind variables), gym theme cache
  screens-tests/   screen tests (kept out of src/app, where every file would become a screen)
  test/            Jest setup (in-memory AsyncStorage and SecureStore)
```

## How things fit together

- **Theming.** `@liftarena/shared/theme` computes the variables for the mode and the gym brand; `ThemeProvider` passes
  them to NativeWind's `vars()`, and `tailwind.config.js` maps the same names as the web app (`bg-surface`,
  `text-primary-foreground`, `bg-danger-subtle`, ...) to those variables. Places that need a real colour (tab bar,
  icons, status bar) read `palette` from `useTheme()`.
- **Gym theme cache.** The selected gym's theme is cached in AsyncStorage with its branding `version`: shown instantly at
  start (also offline), then refreshed only when the version changed. Until #23 adds branding to the API, a stub
  supplies the demo brands (`stubThemeSource` in `src/theme/gymTheme.ts`).
- **Tokens (ADR 0007).** Both tokens in SecureStore (Keychain / Keystore), the access token cached in memory. The shared
  fetcher refreshes once on a 401 (parallel requests share it) and retries. Login endpoints arrive in #19.
- **Languages.** First start follows the phone's language (mk / en, else Macedonian); the choice in Profile is
  remembered. Same translation files as the web app.
- **Monorepo.** Metro bundles `packages/shared` from source. `metro.config.js` (and `jest.config.js`) force one copy of
  React, React Native and TanStack Query, because the shared package has its own `node_modules`. With pnpm,
  `react-native-css-interop` must be a direct dependency (NativeWind's Babel plugin imports it into every file).
- **Versions.** Native packages must match the Expo SDK: add them with `npx expo install <package>`, then pin the exact
  version in `package.json` like the rest of the repo. `npx expo install --check` verifies them.
