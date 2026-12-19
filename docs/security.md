# Security notes

What protects LiftArena, and the security decisions that were weighed and deliberately left as they are. Each entry
says why, so the trade-off can be revisited when the situation changes (for example, when real gyms use the app).

## Main protections

| Area | How |
|---|---|
| Tenant isolation | EF Core query filter on every tenant table + Postgres row-level security as the backstop (ADR 0002); 404 for other gyms' data |
| Sessions | 15-minute JWT, refresh tokens hashed and rotated with reuse detection, every request checks the session (logout works at once), login backoff instead of lockout |
| Browser | Strict Content Security Policy from `apps/web/security-headers.ts` (scripts only from the app and Stripe.js, network only to the API, its hub, storage and Stripe, frames only Stripe's card fields, no `eval`), `nosniff`, no framing, camera only for the app itself |
| Uploads | Write-only links to a staging container, type checked by magic bytes, copied to a name the client never had access to, unconfirmed uploads deleted hourly |
| Payments | Stripe webhooks are the source of truth, signed and stored in an inbox; idempotency keys on every purchase |
| Check-in | Rotating HMAC QR codes (ADR 0006); the secret is derived, never stored |
| Audit | Append-only audit log: the app's database role can't update or delete it |
| Secrets | Key Vault in Azure; outside Development the API refuses to start while any setting still holds a public `development-only` key |
| Background work | Failed outbox / inbox messages are kept 90 days, counted for the platform admin and can be retried (`/api/v1/admin/messaging/*`) |

## The public demo (#207)

Anyone can sign in as the demo gyms' people (`POST /api/v1/auth/demo`, only when `Demo:Enabled`), so those accounts
carry a `demo` claim and are refused (403 `common.demo_not_allowed`) whatever would outlast the nightly reset outside
the demo gyms, reach real people or lock the next visitor out: profile, password and account deletion, session list and
"log out everywhere", photo / logo / class picture uploads (they'd be public), staff invitations (email anyone), new
gyms, Stripe onboarding and LiftArena's own Checkout / portal. A real email provider never gets `.local` addresses (the
demo accounts' domain). Rate limits: login 5/min/IP, demo login 20/min/IP, register 3/h/IP. Everything visitors change
inside the demo gyms is replaced every night by `--mode demo`.

## Decided, not changed

Items from the code review of 2026-12-08 and later checks that stay as they are, with the reason.

| Item | Decision | Why |
|---|---|---|
| 9: the API sets storage CORS at startup | Kept for local use only | It runs only when `Storage:CorsAllowedOrigins` is set, which is the Azurite setup in development. In Azure the setting is empty and Terraform owns the CORS rules. |
| 10: the inbox marks event types without a handler as processed | Kept | Stripe sends many event types; the endpoint receives only the ones Compose and the Stripe dashboard subscribe to. An unknown type is logged, and treating it as failed would retry it for nothing. |
| 13: Data Protection keys are stored unencrypted in the database | Fix with the deploy (#12) | In Azure the keys are wrapped with a Key Vault key (`ProtectKeysWithAzureKeyVault`, package `Azure.Extensions.AspNetCore.DataProtection.Keys`), so reading the table alone is not enough to forge links. Locally there is nothing to protect. |
| 17: demo gym buttons in the mobile app | Kept until #207 | They are the demo's entry point; #207 replaces them with the demo login. `User.CreateConfirmed` with a fixed phone number is used only by the development seeder. |
| 19: `cn` from the npm package `cn` | Kept | It is shadcn's own published helper (clsx + tailwind-merge), checked in #15. |
| 21: child rows' `gym_id` isn't tied to the parent's by a composite foreign key | Kept | Every reference is looked up through the tenant-filtered DbContext before it is saved, and row-level security checks the child's own `gym_id` on insert. Composite keys on every table would be defence in depth at the cost of a migration across all modules; worth adding if a raw-SQL write path is ever introduced. |
| 23: the shared package regenerates the API client on install | Kept | The client is generated from the committed OpenAPI document, which is regenerated and committed before every merge; the generated files are gitignored, so there's nothing to drift. |
| 24: brand colour contrast is checked only in the client | Kept | The text colour on a brand colour is always computed (black or white, whichever reads better), so no stored colour makes text unreadable; only a narrow band of mid-greys falls short of 4.5:1, and the settings page warns about it. |
| 25: integration tests sign in with a test header | Kept, covered separately | The real JWT path (login, refresh, rotation, reuse, session check, platform admin flag) has its own tests in `AuthTests`; the header login keeps the other ~500 tests fast and focused on their feature. |
| Web money inputs are in denars (× 100) | Kept | Gyms use MKD only (decided in #22). Display always uses the currency's own decimals (`toMajorUnits`, `Money.MinorUnits`). |

## Dependency advisories (checked 2026-12-18)

`dotnet list package --vulnerable`: none. `pnpm audit`: 12 moderate, all in the mobile app's dependencies:

| Package | Comes from | Ships in the app? | Decision |
|---|---|---|---|
| glob, minimatch (denial of service through crafted patterns) | `jest`, `jest-expo` | No: test tooling on the developer's machine | Accepted. Patterns come from our own config. Update with the next Expo SDK. |
| css-what (deeply nested selectors) | `react-native-svg` → `css-select` | Yes | Accepted. It parses only CSS inside SVGs, and the app draws only its own (QR codes, signatures). Forcing css-what 8 under css-select 5 would skip a major version below Expo's pinned package. Update with the next Expo SDK. |

Re-check both commands before the deploy (#13) and with every Expo SDK upgrade.
