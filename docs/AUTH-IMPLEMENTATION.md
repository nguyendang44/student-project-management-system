# Authentication Implementation v0.3

> Phạm vi chức năng dưới đây là tài liệu lịch sử. Cách cài database hiện tại dùng một file SQL tổng; xem [database/README.md](../database/README.md).

## Phạm vi

- ASP.NET Core 10 + SQL Server + Entity Framework Core 10.
- Users (1 role / user) -> Roles (Student, Lecturer, Admin), role names used as policy claims.
- JWT HS256, expiry 30 minutes; server validates active account, role and token version on EVERY authenticated request.
- POST `/api/v1/auth/login` (public), POST `/api/v1/auth/logout` (authenticated), GET `/api/v1/auth/me` (authenticated).
- Logout invalidates **all access tokens for that account** by incrementing `TokenVersion`. No refresh token is issued. Client keeps access token only in memory and requires re-login on refresh.
- Only Authentication functions are implemented; every other existing placeholder retains 501 (after authenticated/role check).
- Dev Admin only created when `AuthBootstrap:Email` and `AuthBootstrap:Password` user secrets are set, and only during Development startup.

## Windows setup (current database baseline)

1. For a fresh installation, execute the complete `database/StudentProjectsFull.sql` once in SSMS. It creates all 40 tables and verifies the schema before committing.
2. Set `ConnectionStrings:Default` to the resulting database; preserve your SQL Server instance and authentication method.
3. Keep existing JWT/Admin settings. If you need to configure development credentials, `scripts/setup-auth.ps1` restores/builds the project and sets local secrets only. It does not run SQL, create migrations or update the database. It generates a new JWT key when run, so existing sessions will require login again.
4. Start the API with `dotnet run --project backend/StudentProjects.Api` and the frontend with `npm run dev` in `frontend`.
5. In Development, the existing AuthBootstrap mechanism creates an Admin if the configured email is absent. No Admin password is embedded in SQL.

For an existing configured database, retain it and its data. The complete SQL is a fresh-installation baseline, not an in-place upgrade. Do not rerun historical stage installers.

## Integration tests

`dotnet test backend/StudentProjects.IntegrationTests/StudentProjects.IntegrationTests.csproj`

Uses EF Core InMemory provider with WebApplicationFactory to check invalid login, unauthorized, forbidden, current user, logout revocation and disabled accounts. This does NOT test SQL Server relational constraints or SQL migration; those require a separate database-backed test environment.

## Security / restrictions

- No registration endpoint: Admin credentials are seeded in Development with secrets. Student/Lecturer accounts and administration CRUD remain future modules.
- Keep JWT key, DB credentials and admin password outside Git; `appsettings.Development.json` contains only an example LocalDB connection.
- A valid JWT does not authorize access to another user's private data; ownership checks must be implemented with each future business handler.
- Login has IP-based fixed-window rate limiting (20/minute per remote IP); production reverse proxies need trusted forwarded header configuration.
- Authentication validates the DB every request for active user/role/token version, which trades extra DB reads for immediate revocation.
- No automatic schema creation or EF migrations in the API startup path. Fresh installation uses the consolidated SQL once.
- Logout is all-session revocation; multi-session selective logout, refresh tokens, account lockout, password reset and email verification are outside this scope.
- Do not use Development bootstrap/secrets flow as a production user-provisioning process.
