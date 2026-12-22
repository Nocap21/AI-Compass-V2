# Authentication HTTP Integration Tests

These tests use the existing xUnit collection, `WebApplicationFactory`, and fixture-owned SQL Server database. Ordinary test runs do not start SQL Server or apply migrations. To run the database-backed tests, set both exact opt-in values before invoking the test project:

```powershell
$env:AICOMPASS_IT_START_SQLSERVER = "1"
$env:AICOMPASS_IT_APPLY_MIGRATIONS = "1"

try {
    dotnet test backend\AICompass.Api.IntegrationTests\AICompass.Api.IntegrationTests.csproj
}
finally {
    Remove-Item Env:AICOMPASS_IT_START_SQLSERVER -ErrorAction SilentlyContinue
    Remove-Item Env:AICOMPASS_IT_APPLY_MIGRATIONS -ErrorAction SilentlyContinue
}
```

The fixture provisions test-only roles after migrations and owns disposal of its isolated container. Do not substitute an application connection string or point the fixture at `AICompassDb`.

## Coverage

- `RegistrationIntegrationTests` verifies the server-assigned `User` role, ignored client Admin fields, generic HTTP 202 registration responses, duplicate submissions without account mutation, invalid model/password validation, and no registration session.
- `EmailVerificationIntegrationTests` verifies unconfirmed account persistence, protected outbox payloads, account/role/outbox transaction rollback (including failure after the outbox insert), valid/invalid/expired/reused confirmation tokens, concurrent confirmation submission, unverified-login rejection, retry exhaustion, abandoned-message recovery, completed-message retention, concurrent outbox claims, and registration/`/me` CORS policy responses.
- `AuthenticationSmokeTests` verifies the SQL-backed login HTTP flow, safe response fields, and refresh-cookie attributes.
- `LoginIntegrationTests` covers generic credential failures, persisted failed-attempt behavior, five-attempt lockout, and absence of refresh-token records on failed login.
- `JwtAuthorizationIntegrationTests` verifies the real bearer middleware and `/api/auth/me` contract, invalid token classes, anonymous categories/tools, and health responses. Its unique SQL-backed catalog rows include an otherwise eligible but unpublished tool to independently verify the `IsPublished` filter.
- `RefreshTokenIntegrationTests` covers refresh/replay, session isolation, logout persistence, cookie deletion, concurrent refresh requests, and refresh concurrent with logout.
- `CsrfCorsIntegrationTests` covers CSRF and Origin rejection, cookie attributes, credentialed CORS headers, and allowed/disallowed preflight headers.

## Concurrency and tracked limitations

Refresh rotation is intentionally strict: when two requests present the same predecessor, one may receive 200 and create a successor while replay detection from the other request revokes that family. The first response may therefore contain a successor that is subsequently revoked. The tests preserve this behavior and assert persisted family state rather than inferring session validity from a 200 response. A concurrency conflict may also return 503 where the store cannot confirm consumption.

The concurrent HTTP tests release two independent clients from a shared start gate and assert final SQL Server state without assuming which request wins. Their actual SQL Server locking, RowVersion, transaction, filtered-index, and deadlock behavior remains unverified until the separately authorized runtime run.

The `UserOnly` and `AdminOnly` policies exist, but no current production HTTP route applies either policy. No artificial endpoint is added, and these tests do not claim HTTP role-policy verification. Unit policy tests are not HTTP integration coverage.

CORS tests assert server response headers. `HttpClient` cannot prove browser enforcement. Allowed and disallowed OPTIONS requests verify the configured preflight response only.

## Runtime status

The added and strengthened scenarios in this project have not been runtime executed as part of this implementation. No runtime status is asserted here. Before runtime verification, use the fixture's exact opt-in gates above; ordinary unit-test runs remain Docker independent.

## Email verification and outbox

Registration returns the same HTTP 202 response for valid new and existing email addresses. A new account is created unverified, assigned only the server-controlled `User` role, and receives no access token or refresh cookie. User creation, role assignment, and the protected confirmation-email outbox row share one SQL transaction. Duplicate registrations do not update the existing account or enqueue another confirmation message. Internal persistence/role failures also retain the generic response and roll back the transaction; clients may need to retry. Confirmation tokens are generated and verified by ASP.NET Core Identity and are included only inside a Data Protection protected outbox payload.

Registration is rate limited per remote IP to 10 attempts per minute by default; a positive `RateLimiting:RegistrationPermitLimit` changes the per-process limit. This reduces automated attempts but does not claim constant-time account-enumeration responses. Reverse-proxy deployments need trusted forwarded-header configuration for the remote address to represent the originating client.

The SQL Server worker claims bounded batches with update locks and skips rows claimed by other workers. Failed delivery uses exponential retry delays; after the configured maximum attempts, the message is terminally marked failed. Processing rows older than the configured lease are eligible for recovery. The delivery contract is at least once: a process crash after the provider accepts an email but before the row is marked sent can cause the email to be sent again. Delivery cannot be exactly once without provider-side idempotency.

Completed sent and terminally failed outbox rows are retained for 30 days from `CompletedAt` and purged in bounded batches. Pending and processing rows are excluded. The schema requires nullable SQL Server `datetimeoffset` `CompletedAt`, a `(Status, CompletedAt)` index, and check constraints that keep status, sent timestamp, completion timestamp, and processing claim fields consistent. No migration has been generated or applied.

The integration host replaces the unconfigured production sender with a recording test sender. The production sender intentionally fails delivery until a provider adapter is selected and configured; it never marks an email sent without delivery. Before deployment with multiple API instances or across restarts, persist and share the ASP.NET Core Data Protection key ring so outbox payloads and confirmation tokens remain decryptable. The provider and credentials remain a separate deployment dependency.

The new `EmailOutboxMessages` table requires a separate EF Core migration. Migration files were intentionally not generated or applied in this implementation, so the SQL Server integration tests cannot run successfully until that migration is reviewed and applied through the separately authorized migration workflow.
