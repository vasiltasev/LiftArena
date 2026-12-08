# 0007. Login token storage on web vs mobile

Status: Accepted · Date: 2026-12-05

## Context

LiftArena uses short-lived JWT access tokens and longer-lived refresh tokens. Where they are stored decides how
exposed they are to theft (XSS on the web, a lost phone on mobile). The usual recommendation for the web is an
`httpOnly` cookie for the refresh token, which JavaScript cannot read. But the portfolio deployment has no custom
domain: the web app runs on `*.pages.dev` and the API on `*.azurecontainerapps.io`. These are different sites, and
browsers increasingly block cookies sent across sites, so cookie-based refresh would be unreliable.

## Decision

- **Mobile:** access and refresh tokens are stored in **Expo SecureStore** (encrypted by the operating system).
- **Web, now (no domain):**
  - The access token lives **only in memory** (never in storage), with a short lifetime.
  - The refresh token is kept in browser storage, protected by **rotation** (every refresh issues a new token) and **reuse detection** (using an old token revokes all tokens of that device).
  - A strict **Content Security Policy** and no third-party scripts reduce the XSS risk.
- **Web, later (own domain):** `app.<domain>` and `api.<domain>` are the same site, so the refresh token moves to an `httpOnly`, `Secure`, `SameSite` cookie.
- Refresh tokens are stored hashed in the database, per device, which also powers "log out of all devices".

## Implementation (#19)

- **Access token:** JWT, HMAC-SHA256, 15 minutes; claims `sub`, `sid` (session), `email`, `platform_admin` when set. No gym roles (looked up per request).
- **Sessions:** one `UserSession` per logged-in device (listed and revocable under `/me/sessions`). Each refresh token belongs to a session; refreshing replaces it (`ReplacedByTokenId`) and slides the session's 30-day expiry.
- **Reuse detection:** presenting a replaced token ends the whole session. The token row is locked (`SELECT ... FOR UPDATE`) during rotation, so two parallel refreshes with one token can't both rotate (clients refresh single-flight; the web also across tabs with the Web Locks API).
- **Grace period for lost answers (#76):** a token replaced less than 30 s ago (`Auth:RefreshReuseGracePeriod`, `replaced_at`) whose replacement hasn't been used yet gets a new pair instead of ending the session: the phone most likely sent the refresh but never received the answer. The window isn't restarted by such a retry, and once the replacement has been used, the old token is treated as stolen.
- **Immediate revocation (#76):** every authenticated request checks that the token's session is still active and the user not deleted (`SessionCheck`, one primary-key lookup in `JwtBearerEvents.OnTokenValidated`); `platform_admin` is re-read from the database there. Ending a session therefore ends its access token at once, not after up to 15 minutes. The JWT's lifetime still limits a token whose signing key leaked.
- **Clients sign out only when the server refuses the refresh token** (401 / 400). Offline, 5xx and 429 keep the tokens and the request fails like a network error, so a member with weak signal isn't logged out (#76).
- **Storage:** only the SHA-256 hash of a refresh token is stored. Tokens are 256 random bits, so no salt or slow hash is needed (that is for guessable passwords); a leaked database yields no usable tokens.
- **Endings:** logout (one session), logout-all, revoke from "my sessions", password change (other sessions), password reset (all sessions), account deletion (all sessions, same transaction as the anonymization), token reuse (that session).
- **Confirmation / reset links** are ASP.NET Core Identity Data Protection tokens (they include the security stamp, so a reset link dies once the password changes). The worker creates them, the API checks them, so the key ring is shared through the database (`identity.data_protection_keys`; encrypted with Key Vault in Azure, #12).
- Login requires a confirmed email; rate limits per IP on login, register and account emails.
- **No hard lockout (#76):** Identity's "5 wrong passwords lock the account for 15 minutes" let anyone lock anyone out and its answer revealed that the account exists. Instead `LoginThrottle` makes the client wait (429 + Retry-After, 30 s doubling up to 15 min) after 5 failures per email + IP, and after 50 per email across all IPs; unknown emails are counted the same. In memory for now (one instance).
- **Registration doesn't reveal accounts (#76):** it always answers 202. An address that already has an account gets an email instead ("you already have an account": sign in / reset password; at most one per hour), or the confirmation again if it was never confirmed. The existing-account path still hashes the password so both answers take as long.

## Alternatives

- **`httpOnly` cookies now.** The safest option on paper, but cross-site cookies on two different public suffixes are unreliable in modern browsers.
- **Proxy the API through the web app's origin** (e.g. Cloudflare Pages Functions) to make cookies same-site. Possible, but adds a moving part in front of every request and WebSocket connection for a portfolio deployment.
- **Both tokens in local storage, no rotation.** Simple, but a stolen refresh token would work until it expires.

## Consequences

- Works reliably on the free hosting setup today.
- An XSS bug could still read the web refresh token; rotation and reuse detection limit the damage, and CSP lowers the chance.
- The API must support both cookie-based and body-based refresh, so the switch to cookies later is a configuration change, not a redesign.
- When a domain is bought, this ADR is superseded by one recording the cookie setup.
