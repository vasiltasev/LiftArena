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

## Alternatives

- **`httpOnly` cookies now.** The safest option on paper, but cross-site cookies on two different public suffixes are unreliable in modern browsers.
- **Proxy the API through the web app's origin** (e.g. Cloudflare Pages Functions) to make cookies same-site. Possible, but adds a moving part in front of every request and WebSocket connection for a portfolio deployment.
- **Both tokens in local storage, no rotation.** Simple, but a stolen refresh token would work until it expires.

## Consequences

- Works reliably on the free hosting setup today.
- An XSS bug could still read the web refresh token; rotation and reuse detection limit the damage, and CSP lowers the chance.
- The API must support both cookie-based and body-based refresh, so the switch to cookies later is a configuration change, not a redesign.
- When a domain is bought, this ADR is superseded by one recording the cookie setup.
