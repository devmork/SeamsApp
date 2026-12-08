# Refresh Tokens for Bearer Sessions

**Status: accepted**

## Context

ADR 0003 cut authentication over to access-token-only JWT bearer auth with
no refresh concept: the 15-minute access token expiring meant the user signed
in again. In practice users were signed out every quarter hour, which the
product owner rejected for the day-to-day workflow.

Spec #60 reverses that rule. Sign-in now also issues an opaque refresh token
so the SPA can obtain new access tokens silently, while the access token keeps
its 15-minute lifetime and the current-account checks from ADR 0003 still
apply on every protected request. This ADR supersedes ADR 0003's no-refresh
rule; the rest of ADR 0003 stands.

## Decision

Authentication stays bearer-only. Sign-in and refresh return a 15-minute
HS256 access token together with an opaque refresh token. No cookies, no
CORS credentials, and no CSRF machinery are added.

- **Access token**: unchanged. It lasts `Jwt:AccessTokenMinutes` (default 15),
  is sent as `Authorization: Bearer <token>`, and is still validated against
  the current account on every protected request.

- **Refresh token**: an opaque random value. The database stores only its
  SHA-256 hash. The plaintext is returned once, by sign-in or refresh, and is
  never persisted. Each row records its owner, last-used time, sliding
  expiry, absolute expiry, and revocation timestamp and reason.

- **Sign-in (`POST /api/auth/login`)**: the response is
  `{userId, email, role, accessToken, expiresAt, refreshToken, refreshTokenExpiresAt}`.
  `refreshTokenExpiresAt` is the absolute cap, 30 days from sign-in.

- **Refresh (`POST /api/auth/refresh`)**: anonymous. The body is
  `{refreshToken}`. A valid token is revoked with reason `rotated`, and the
  response has the same shape as sign-in with a newly issued refresh token.
  The role in the new access token is read from the database at refresh time.

- **Rotation**: every successful refresh rotates the refresh token. Only the
  latest value stays valid.

- **Concurrent-refresh grace window (30 seconds)**: a rotated token presented
  within 30 seconds of its rotation returns 401 and revokes nothing. This lets
  two concurrent requests, or two browser tabs, share one rotation. The SPA
  re-reads stored credentials before it treats the failure as final, so a tab
  adopts the newer token another tab already stored.

- **Reuse detection**: a rotated token presented after the grace window
  revokes every active refresh token of that user (reason `reuse_detected`)
  and returns 401. This is treated as theft.

- **Unknown, expired, or logged-out tokens**: return 401 and revoke nothing.
  Ordinary expiry must not sign the user out everywhere.

- **Inactive or deleted accounts**: a refresh for such an account returns 401
  and revokes that token (reason `account_revoked`). Deactivation, deletion,
  and role changes therefore take effect at the next refresh, within the
  access-token lifetime.

- **Logout (`POST /api/auth/logout`)**: authenticated (`[Authorize]`, bearer
  header required). The body is `{refreshToken}`. The response is `204 No Content`.
  It revokes that token (reason `logged_out`) only if it belongs to the caller.
  Another user's token, an unknown token, and an already-revoked token change
  nothing, and all still return 204. The client clears its local state
  regardless of the outcome.

- **Lifetimes**:
  - `Jwt:RefreshTokenDays` (default 7): sliding idle limit, counted from last use.
  - `Jwt:RefreshTokenMaxDays` (default 30): absolute limit, counted from sign-in.
  - `RefreshTokenDays` must not exceed `RefreshTokenMaxDays`; startup fails otherwise.

- **Transport**: the refresh token travels in the JSON request and response
  body. It is never set as a cookie, and CORS keeps `AllowCredentials()` off.

- **Client (SeamsWeb)**: the persisted auth store keeps the refresh token and
  its absolute expiry. The client refreshes about 60 seconds before the access
  token expires, shares one in-flight refresh across concurrent requests, and
  retries the original request once. A failed refresh clears auth and routes to
  login. On reload, an expired access token with a valid refresh token triggers
  a refresh instead of a sign-out.

- **Accepted risk**: the refresh token sits in browser storage, where any XSS
  payload can read it. Rotation, reuse detection, and the 30-day cap limit
  the damage but do not prevent theft. Content Security Policy and other XSS
  hardening are out of scope.

- **Release order and compatibility**: the migration is additive. Deploy the
  backend with the migration first, then the SPA. The previous SPA ignores the
  new fields and still works with 15-minute re-login.

## Consequences

- Clients stay signed in for up to 7 days of inactivity and at most 30 days
  from sign-in, with silent access-token renewal.
- Login now returns `refreshToken` and `refreshTokenExpiresAt` in addition to
  the ADR 0003 fields. Current-user lookup (`GET /api/auth/me`) still returns
  those fields null.
- Logout is no longer bodyless. It requires a valid bearer token and a
  `refreshToken` body, and returns 204 for every outcome that does not fail
  authentication.
- A stolen refresh token is contained: replay after the grace window signs the
  account out everywhere, and the 30-day cap bounds long-lived theft.
- Expired and revoked refresh rows are retained and ignored. Background purge is
  a follow-up.
- Sign out everywhere and a device list are not part of this decision.

## Alternatives Considered

- **Keep access-token-only (ADR 0003)**: rejected. Re-login every 15 minutes
  was the product problem this decision solves.
- **Cookie-based refresh tokens**: rejected. Cookies bring back ambient
  credentials, CORS credentials, and CSRF, which ADR 0003 removed.
- **Stateless refresh JWTs without a store**: rejected. Rotation, reuse
  detection, and per-device logout need server-side state.
- **Store refresh tokens in plaintext**: rejected. A database leak would expose
  usable tokens. Only SHA-256 hashes are stored.
- **Zero grace window**: rejected. Two tabs or two concurrent requests
  refreshing at the same moment would revoke each other's sessions.

## Related

- ADR 0003: JWT bearer auth cutover (no-refresh rule superseded by this ADR)
- ADR 0002: Four-role doors and lifecycles
- SeamsApp spec #60 (refresh tokens for bearer sessions); tickets #61 through #63
- SeamsWeb ticket #94 (refresh client)
