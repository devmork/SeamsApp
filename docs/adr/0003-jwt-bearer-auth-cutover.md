# JWT Bearer Auth Cutover

**Status: superseded by [ADR 0004](0004-refresh-tokens.md) (its no-refresh rule only)**

## Context

Tickets #51–#55 added JWT bearer authentication and then attempted a hard
cutover, but the merged result was incoherent: the startup path no longer
registered Identity or `JwtOptions`, sign-in still used the cookie-based
`PasswordSignInAsync` and returned no token, and no bearer validation was
registered — so the API could not start its auth pipeline at all (the whole
integration suite failed in host creation).

The product owner has also superseded spec #50's refresh parts: there is
**no refresh concept at all**. The 15-minute access token expiring means the
client signs in again.

## Decision

Access-token-only JWT bearer authentication is the single authentication
scheme. No cookie authentication, no CSRF/antiforgery machinery, and no
refresh tokens in any form.

- **Startup (`Program.cs`)**:
  - `JwtOptions.Load(builder.Configuration)` runs eagerly and is registered
    as a singleton. Startup **fails fast** when `Jwt:Issuer` or
    `Jwt:Audience` is missing, or when `Jwt:Key` is missing or shorter than
    32 UTF-8 bytes (the error names `Jwt:Key`).
  - Identity is registered with `AddIdentityCore<User>` +
    `AddRoles<IdentityRole<int>>` + EF stores + `AddSignInManager` +
    default token providers, so `UserManager<User>`/`SignInManager<User>`
    resolve without registering any cookie authentication scheme.
  - `AddAuthentication` defaults to `JwtBearerDefaults.AuthenticationScheme`
    and `AddJwtBearer` validates issuer, audience, lifetime, and the HS256
    signing key from `Jwt:*` (`ClockSkew` 30s). Inbound claims are mapped
    (`MapInboundClaims = true`, `NameClaimType`/`RoleClaimType` set) so the
    token's short claims — `sub`, `email`, `role` — arrive as
    `ClaimTypes.NameIdentifier`, `ClaimTypes.Email`, and `ClaimTypes.Role`,
    which existing `[Authorize(Roles = ...)]` attributes and
    `Utilities/ClaimsUtility.cs` already read.
  - CORS `FrontendPolicy` does not use `AllowCredentials()`: bearer auth
    travels in the `Authorization` header, not ambient credentials. Swagger
    keeps its Bearer security definition.
  - Startup still seeds roles and the single super admin via
    `IdentitySeeder.SeedAsync` (logged only in Development, rethrown
    otherwise).

- **Sign-in (`POST /api/auth/login`)**: after the inactive-account
  pre-check (`IsActive != 1` is refused), credentials are verified with the
  check-only `SignInManager.CheckPasswordSignInAsync(..., lockoutOnFailure: true)`
  — lockout is preserved but no cookie session is issued. On success the
  existing `AccessTokenService` issues a 15-minute HS256 token and the
  response is `{userId, email, role, accessToken, expiresAt}`. Any failure
  (unknown account, inactive, bad password, locked out) returns one generic
  `401 { error: "Invalid credentials or inactive account." }`.

- **No refresh**: there is no `POST /api/auth/refresh` endpoint, no refresh
  DTOs, no refresh-token store, and no `refreshToken` field anywhere.
  Expiry of the access token means re-login.

- **Logout (`POST /api/auth/logout`)**: `[Authorize]`, no request body,
  `204 No Content`. Bearer auth is stateless — there is no server session
  to revoke, so the service is a deliberate no-op and the client discards
  its token.

- **Current user (`GET /api/auth/me`)**: `[Authorize]`; works with a valid
  bearer token (200). Missing, tampered, or expired token → 401.

- **Request authorization**: token identity is only the account lookup key. On
  every protected request, the current database account must still exist and
  be active, and the database's current role replaces any role claim carried by
  the token. Missing, invalid, expired, inactive, or deleted accounts receive
  401; an authenticated account whose current role does not satisfy an endpoint
  receives 403. The application recognizes exactly `super_admin`,
  `department_admin`, `department_officer`, and `student`; unknown role values
  are rejected rather than mapped to a fallback role.

- **Removed machinery**: the `Identity.Application` cookie scheme
  (`AddIdentityCookies`, `seams.auth`), the dual-mode `SeamsDualAuth`
  policy scheme, antiforgery/`GET /api/auth/csrf-token`, and CORS
  credentials. A request carrying only a legacy cookie authenticates
  nothing (401).

## Consequences

- Authentication is exclusively via `Authorization: Bearer <access-token>`.
- Login returns `{userId, email, role, accessToken, expiresAt}`; `/me`
  returns the same DTO with the token fields null (current-user lookup
  never mints a token).
- Clients must handle the 15-minute expiry by signing in again; there is
  no silent renewal path.
- An access token is a credential, not a refresh token or a server session.
  The SPA may keep a token-backed session locally, but the server does not
  retain a session to revoke. Logout is therefore client-side discard after the
  bodyless 204 response.
- The database account status and role are authoritative over token contents:
  deactivation/deletion invalidates a token for protected requests, and a role
  change takes effect without waiting for token expiry. 401 denotes failure to
  authenticate; 403 denotes insufficient authorization.
- A missing/short `Jwt:Key` (or missing issuer/audience) refuses startup —
  a misconfigured deploy cannot issue forgeable tokens.
- The one-role-per-user invariant (ADR 0002) and all four-role doors and
  lifecycles are unchanged; role claims ride in the token exactly as the
  existing authorization attributes expect.
- The only valid roles are `super_admin`, `department_admin`,
  `department_officer`, and `student`; unknown roles are rejected and never
  silently treated as another role.
- No CSRF token flow exists: with no ambient cookie credential there is
  nothing for a cross-site request to ride on, and unsafe methods require
  the bearer header.

## Alternatives Considered

- **Keep dual-mode cookie + bearer indefinitely**: rejected — the owner
  decided on a single bearer scheme, and the cookie path is what made the
  merged backend incoherent.
- **Access + refresh tokens with rotation/revocation (spec #50's original
  refresh parts)**: rejected by the product owner — no refresh endpoint,
  token, store, or field; expiry means re-login.
- **Cookie-only retention**: rejected — the objective is the completed
  cutover to bearer auth.

## Related

- ADR 0001: Five-tier roles, school/department org model, and school-level subscriptions (superseded by ADR 0002)
- ADR 0002: Four-role doors and lifecycles
- SeamsApp tickets: #50 (JWT bearer spec, refresh parts superseded by owner decision), #51 (output cache), #52 (bearer tracer), #53 (refresh rotation — superseded), #54 (contract cutover), #55 (docs)
- SeamsWeb tickets: #92 (bearer client)
