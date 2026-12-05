# 0006. Rotating, signed QR codes for check-in

Status: Accepted · Date: 2026-12-05

## Context

Members show a QR code when entering the gym, and staff use one to clock in and out. A static QR code (e.g. the
member ID) can be screenshotted and shared, letting non-members in. Gyms are often in basements with poor signal, so
the code must also work without an internet connection.

## Decision

Use **TOTP-style rotating codes**, the same idea as two-factor authentication apps:

- After login, the phone receives a **per-member, per-gym secret**, stored in Expo SecureStore.
- Every 30 seconds the app computes `HMAC(secret, gymUserId + time window)`. The QR contains `version.gymUserId.window.purpose.signature`, where `purpose` is `Entry` or `TimeClock`.
- The server recomputes the signature and accepts the current window ±1 to tolerate clock drift.
- **The secret is never stored**: the server derives it as `HMAC(master key in Key Vault, gymUserId + CredentialVersion)`. Losing a phone means bumping `CredentialVersion`; old codes stop working immediately.
- **Replay protection**: the last used window is stored, and a code can't be used twice.
- The scan result shows the member's **photo**, so the front desk can spot a borrowed phone.
- Every scan, including denied ones, is stored with a reason.

## Alternatives

- **Static QR code / member card number.** Trivial to share.
- **Server-issued short-lived tokens.** Secure, but the phone needs a connection at the door.
- **NFC cards or biometrics.** Need dedicated hardware at every gym.

## Consequences

- Screenshots stop working within about a minute; codes work offline.
- No secret is stored in the database, and revoking a lost phone is instant.
- The master key in Key Vault is critical: rotating it invalidates every member's codes (plan this as a versioned key).
- Phones with a badly wrong clock fail validation; the app shows a clear message and can resync time from the server when online.
- Phones without a working camera at the front desk fall back to manual check-in by name, which is logged.
