# apps/web

The React web app: owner and manager dashboard, front desk, kiosk mode, public gym pages (`/g/{slug}`) and the
platform admin. React 19 + TypeScript + Vite, React Router (data mode), TanStack Query, React Hook Form + Zod,
Tailwind CSS v4 + shadcn/ui, react-i18next (mk / en).

## Run

```bash
pnpm install                      # from the repo root; also generates the API client in packages/shared
pnpm --filter @liftarena/web dev  # http://localhost:5173
```

Start the API too (`docker compose up -d db migrate` + `dotnet run` in `apps/api/src/LiftArena.Host`, or the whole
`docker compose up`): the dev server forwards `/api` and `/hubs` to http://localhost:5080, so the browser never makes a
cross-origin request locally. A deployed build sets `VITE_API_URL` to the API's address at build time.

| Script | What it does |
|---|---|
| `dev` | Dev server with hot reload |
| `build` | Production build into `dist/` (static files for Cloudflare Pages; `public/_redirects` serves `index.html` for every path) |
| `test` | Vitest + React Testing Library, API faked with MSW |
| `lint` / `typecheck` | ESLint (workspace rules + React hooks) / `tsc` |

## Layout

```
src/
  app/          providers, routes, layouts, route error screen
  account/      profile photo: shrink in the browser, upload straight to Blob Storage
  auth/         session (ADR 0007), sign-in / sign-out hooks, RequireAuth route guard, device name
  components/   app components (ErrorMessage, form fields, LanguageSwitcher, ThemeToggle, ...)
  components/ui shadcn/ui components (generated source, adapted to DESIGN.md)
  gym/          current gym (remembered per browser) and the gym switcher
  lib/          API setup, i18n, TanStack Query client, env
  pages/        one file per page, lazy-loaded (auth/ = sign-in, register, email links; dashboard/account/)
  styles/       Tailwind entry: tokens → utilities
  theme/        applies mode + gym brand as CSS variables
  test/         MSW server, setup, renderRoute helper
```

## How things fit together

- **Theming.** `@liftarena/shared/theme` computes the CSS variables for a mode and a gym brand (hover and text-on-brand
  colours computed, dark-mode primary lightened for contrast). `theme/theme.ts` writes them onto `<html>`;
  `styles/index.css` maps them to Tailwind utilities with `@theme inline`, under both shadcn's names (`bg-primary`,
  `text-muted-foreground`) and LiftArena's (`bg-surface`, `text-danger-text`). Components never contain colours.
  Changing gym or light/dark only swaps variables. The theme is applied before the first render (no flash).
- **API.** The client is generated from the backend's OpenAPI document (`useGetPublicGym`, ...). `lib/api.ts`
  configures the shared fetcher once: base URL, in-memory access token, `Accept-Language`, refresh on 401.
- **Tokens (ADR 0007).** Access token in memory only; refresh token in `localStorage`, rotated on every refresh. Parallel
  401s in a tab share one refresh (in the fetcher), and tabs take turns via the Web Locks API, because a second
  refresh with an already-rotated token would trip the server's reuse detection. After a reload the access token is
  gone, so the first request restores it from the refresh token (`ensureAccessToken`) instead of failing with 401.
  Signing out calls `/auth/logout` (the server ends the device's session), then clears the tokens and the query cache.
- **Auth pages.** `/sign-in`, `/register`, `/check-inbox`, `/forgot-password`, plus `/confirm-email` and
  `/reset-password`, which are the paths in the account emails. `/dashboard/*` is wrapped in `RequireAuth` (signed-out
  visitors go to `/sign-in?next=...`; only same-site paths are followed). After sign-in: owners, managers and front
  desk land on the dashboard, everyone else on their account page (members' web portal is Phase 5).
- **Gym, permissions and brand.** `useGymAccess()` gives the current gym and the caller's permissions from
  `GET /gyms/{id}/me` (buttons are hidden by permission; the API still checks). The dashboard applies the gym's branding
  (`useGymBranding`) and loads its heading font from Google Fonts on demand (`theme/headingFont.ts`).
- **Settings.** `/dashboard/settings/branding` (colors, heading font, light/dark preview, contrast warning; saves with
  `If-Match`, reloads on 412) and `/dashboard/settings/locations` (locations and weekly hours).
- **Photo upload.** The browser shrinks the photo to 512 px through a canvas (drops EXIF, incl. GPS), gets a signed
  link from the API, PUTs to Blob Storage directly, then reports the file name. Locally the API sets CORS on Azurite
  for `http://localhost:5173` (`Storage:CorsAllowedOrigins`).
- **Errors.** The API's ProblemDetails `code` is translated (`errors.<code>`), never the server's English text. Reads
  show `ErrorMessage` in place (with retry and trace ID); failed mutations show a toast unless the form handles them
  (`meta: { handlesErrors: true }`). Only network errors, 429 and 5xx are retried.
- **Forms.** React Hook Form + a Zod schema from `@liftarena/shared/validation`; messages are error codes, translated
  the same way as API errors, so mobile and web share rules and texts.
- **Tests** render the real routes and providers at a URL (`renderRoute('/g/iron-peak', { language: 'mk' })`); MSW
  answers the HTTP calls, and any unexpected request fails the test.

## Adding a shadcn/ui component

```bash
cd apps/web && pnpm dlx shadcn@4.24.1 add dialog
```

Then check it against `design/DESIGN.md` (e.g. destructive actions are outlined, status colours never use the brand)
and pin any new dependency it added to an exact version.
