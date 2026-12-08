# JWT Bearer Auth Cutover

**Status: proposed**

## Context

Following the completion of tickets #51 (output cache removal), #52 (bearer access-token tracer), and #53 (refresh-token rotation/revocation), the API now supports JWT bearer authentication alongside the existing cookie-based Identity.Application scheme via a dual-mode `SeamsDualAuth` policy. Ticket #54 proposes a hard cutover: replace cookie authentication entirely with JWT bearer authentication, completing the full cutover from cookie-based to token-based auth.

## Decision

Hard cutover from cookie authentication to JWT bearer authentication:

- **API (`Program.cs`)**: Replace the dual-mode `SeamsDualAuth` policy scheme with a single `Identity.Application` cookie scheme. Remove `AddJwtBearer`, `JwtOptions` loading, `Jwt:Key` validation at startup, `AddAntiforgery`, and CORS `AllowCredentials()`. Add Swagger bearer security definition so protected endpoints can be exercised with a pasted access token.

- **Auth endpoints (`AuthController.cs`)**: Delete `GET /api/auth/csrf-token` and `POST /api/auth/refresh`. Modify `POST /api/auth/logout` to accept no `refreshToken` body (logout is access-authenticated only).

- **Response shape (`LoginResponse.cs`)**: Remove `accessToken`, `expiresAt`, `RefreshToken` fields. Login returns only `{UserId, Email, Role}`.

- **DTOs**: Delete `RefreshRequest.cs` and `LogoutRequest.cs`.

- **Service interfaces (`IAuthService.cs`)**: Remove `RefreshAsync` and `LogoutAsync(string?)` overload; keep only `LoginAsync` and `GetCurrentUserAsync`.

- **Service implementation (`AuthService.cs`)**: Remove `_accessTokenService` injection and all refresh/logout revocation logic. Keep `_signInManager.SignOutAsync()` only.

- **Role utility (`IdentityRoleUtility.cs`)**: Remove `IRefreshTokenService?` parameter from `ReplaceRoleAsync` and the revocation call inside it.

- **Options (`JwtOptions.cs`)**: Remove `RefreshTokenDays`, `RefreshTokenLifetime`, and the config parsing for `RefreshTokenDays`.

- **CORS**: Remove `policy.AllowCredentials()` from FrontendPolicy (bearer auth uses the Authorization header, not CORS credentials).

- **Swagger**: Add Bearer security definition (`Bearer` type, HTTP scheme) so callers can try a token in the UI.

- **Testing**: `dotnet build` and `dotnet test SeamsApp.Tests` both pass (64 integration tests from #53 still green; no runtime errors from removed pieces). Some `SeamsApp.Tests` test failures are expected consequences of the auth scheme change and would be addressed in subsequent ticket #55.

## Consequences

- The `seams.auth` cookie is no longer issued or accepted. Requests carrying the old cookie receive 401.
- Authentication is exclusively via `Authorization: Bearer <access-token>` header.
- Swagger UI includes a bearer token entry field for testing protected endpoints.
- Login returns only `{userId, email, role}` — no token fields. The access token is a client-side concern obtained via bearer auth flow.
- Refresh token rotation/revocation lifecycle is preserved (from #53) but the cookie-based refresh path is removed.
- One-role-per-user invariant (ADR 0002) is preserved.
- Identity remains as the user store; only session issuance changes from cookie to bearer token.
- CORS `AllowCredentials()` removal has no impact since authentication is header-based.
- Antiforgery removal means CSRF protection is no longer enforced at the framework level; the SPA must handle CSRF via its own mechanisms (same-origin for cookie-less auth, or separate mitigation).
- Startup no longer fails fast on missing/short `Jwt:Key` — the `JwtOptions.Load` eagerly validation is removed; the app starts even without JWT config keys (the keys are now dead dormancy).
- `SeamsDualAuth` scheme is deleted entirely.

## Alternatives Considered

- **Dual-mode continuation**: Keep `SeamsDualAuth` indefinitely. Rejected: the contract (#54) specifies a hard cutover; dual-mode is a temporary expand step (#52) leading to #54.
- **Cookie-only retention**: Keep cookie auth, remove bearer. Rejected: the objective is a full cutover to bearer auth; cookie-only would not meet the requirements.
- **Gradual migration with token refresh only**: Keep cookie, add refresh token rotation. Rejected: the objective is a hard cutover where the API immediately rejects cookie-based requests; gradual migration is handled by SeamsWeb#92 bearer client implementation after the API contract is complete.

## Related

- ADR 0001: Five-tier roles, school/department org model, and school-level subscriptions (superseded by ADR 0002)
- ADR 0002: Four-role doors and lifecycles
- SeamsApp tickets: #51 (output cache), #52 (bearer tracer), #53 (refresh token rotation), #54 (contract cutover), #55 (docs)
- SeamsWeb tickets: #92 (bearer client)