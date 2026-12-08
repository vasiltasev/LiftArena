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
   docker compose up -d db migrate azurite mailpit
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
4. Sign in with the demo account `owner@ironpeak.local` / `LiftArena-demo-1`, or register: the confirmation email
   lands in Mailpit (http://localhost:8025), and its link opens the web app's confirmation page (`pnpm --filter
   @liftarena/web dev`). Then pick a gym (`iron-peak` / `zen-flow`), and try Profile: photo, details, devices.

   Profile photos go to Azurite on the PC (port 10000). In development the app rewrites `localhost` storage links to
   the PC's address (`reachableStorageUrl` in `src/lib/env.ts`), so the phone can upload and show them.

| Script | What it does |
|---|---|
| `start` | Expo dev server (QR code for Expo Go) |
| `test` | Jest + React Native Testing Library |
| `lint` / `typecheck` | ESLint (workspace rules + React hooks) / `tsc` |

## Layout

```
src/
  app/             screens (Expo Router: file = screen; (auth)/ = signed-out screens, (tabs)/ = the member tab bar,
                   account/ = profile settings pushed from the Profile tab)
  account/         profile photo: pick, crop, shrink, upload straight to storage
  auth/            session store (SecureStore, refresh rotation, ADR 0007), sign-in / sign-out helpers
  components/      Button, ErrorMessage, Screen, Segmented, TextField, DateField, OptionList
  gym/             the selected gym (remembered)
  lib/             API setup, API address, i18n, TanStack Query client
  theme/           ThemeProvider (mode + gym brand as NativeWind variables), gym theme cache
  screens-tests/   screen tests (kept out of src/app, where every file would become a screen)
  test/            Jest setup (in-memory AsyncStorage and SecureStore, router spies), renderScreen, fake API
```

## How things fit together

- **Theming.** `@liftarena/shared/theme` computes the variables for the mode and the gym brand; `ThemeProvider` passes
  them to NativeWind's `vars()`, and `tailwind.config.js` maps the same names as the web app (`bg-surface`,
  `text-primary-foreground`, `bg-danger-subtle`, ...) to those variables. Places that need a real colour (tab bar,
  icons, status bar) read `palette` from `useTheme()`.
- **Gym theme cache.** The selected gym's theme is cached in AsyncStorage with its branding `version`: shown instantly at
  start (also offline), then refreshed only when the version changed. The theme and its version come from the public gym endpoint
  (`apiThemeSource`; the version is the branding row's Postgres xmin, which changes on every save). Heading fonts other
  than Inter aren't bundled yet, so mobile headings use Inter.
- **Tokens (ADR 0007).** Both tokens in SecureStore (Keychain / Keystore), the access token cached in memory. The shared
  fetcher refreshes once on a 401 (parallel requests share it) and retries. The session is a small store
  (`useSessionStatus`: loading → signedIn / signedOut). The root layout is the guard: signed-out people only see the
  `(auth)` screens, so a session the server ended sends the member to the welcome screen from anywhere.
- **Auth screens.** Welcome (language, sign in, register) → sign in, or register in three steps (account · personal
  details · emergency contact) with one form and the shared schema; "Next" validates only the current step. Email
  links (confirm, reset password) open the web app, so one link works on any device. After sign-in: the gym picker
  (my gyms from `/me/gyms`, plus open by address) or straight to the tabs when a gym is remembered.
- **Date of birth** is typed as `DD.MM.YYYY` with automatic dots (faster than scrolling a date wheel back decades,
  no extra native module) and stored as the API's `YYYY-MM-DD`.
- **Photo.** Picked and cropped square with `expo-image-picker`, resized to 512 px and re-saved as JPEG with
  `expo-image-manipulator` (drops EXIF incl. GPS), then the same signed-link upload as the web app.
- **Languages.** First start follows the phone's language (mk / en, else Macedonian); the choice in Profile is
  remembered. Same translation files as the web app.
- **Monorepo.** Metro bundles `packages/shared` from source. `metro.config.js` (and `jest.config.js`) force one copy of
  React, React Native and TanStack Query, because the shared package has its own `node_modules`. With pnpm,
  `react-native-css-interop` must be a direct dependency (NativeWind's Babel plugin imports it into every file).
- **Versions.** Native packages must match the Expo SDK: add them with `npx expo install <package>`, then pin the exact
  version in `package.json` like the rest of the repo. `npx expo install --check` verifies them.
