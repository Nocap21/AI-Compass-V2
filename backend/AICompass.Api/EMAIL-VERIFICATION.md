# Email verification and delivery

## Registration and confirmation

`POST /api/auth/register` validates the request and returns the same HTTP 202 response for valid registrations of new and existing email addresses. New accounts are created with `EmailConfirmed = false`, receive only the server-assigned `User` role, and do not receive an access token or refresh cookie. Identity's confirmed-email sign-in requirement prevents an unverified account from logging in. Internal persistence or role-provisioning failures are logged without sensitive details and still return the generic 202 response; the transaction leaves no partial user, role, or outbox row, and a retry may be needed.

For a new account, the API creates an ASP.NET Core Identity email-confirmation token and builds a link under the first configured exact `AllowedOrigins:Origins` frontend origin. The link uses the `/confirm-email` frontend route and carries the token in its URL fragment, so browsers do not send it to the frontend server as an HTTP path or referrer. The frontend should remove the fragment from browser history and submit the token and user identifier to `POST /api/auth/confirm-email`. The API accepts no return URL or caller-supplied redirect destination. Invalid, expired, already-used, and unknown-user confirmations share a generic failure response.

## Transactional outbox

Account creation, default role assignment, and outbox insertion run in one SQL Server transaction. A transaction-owned SQL application lock keyed by a SHA-256 digest of the normalized email serializes same-address registrations; the unique email index remains the final database invariant.

Expected Identity email/username unique-index collisions retain the generic response without logging provider error details. Unexpected unique-index collisions are logged as a generic registration persistence failure and also retain the generic response. Registration attempts are limited per remote IP using an in-process fixed window: 10 attempts per minute by default, configurable with a positive `RateLimiting:RegistrationPermitLimit`. Reverse-proxy deployments must configure trusted forwarded headers for client-IP partitioning. This reduces automated attempts but does not guarantee constant-time responses; no artificial delay is used.

Outbox rows contain a recipient and message type plus a Data Protection protected payload. Statuses are pending, processing, sent, or failed. The worker claims a bounded batch atomically using SQL Server update locks and `READPAST`; a unique claim identifier prevents an expired worker from updating a message after another worker reclaimed it. Batch sends are bounded by the configured batch size, and each sender call receives a cancellation timeout shorter than the processing lease. Failed sends retry with exponential backoff, capped by `EmailOutbox:MaximumRetryDelay`, until `EmailOutbox:MaximumAttempts` is reached. Processing messages older than `EmailOutbox:ProcessingLease` are recovered. Sent and terminally failed messages are retained for 30 days from `CompletedAt`, then purged in bounded batches; pending and processing rows are excluded. Poll interval, batch size, retry limits/delays, delivery timeout, and processing lease are configurable under the `EmailOutbox` options section.

Delivery is at least once. A crash after a provider accepts the message and before the database records success may cause duplicate email delivery. Exactly-once delivery is not claimed. Delivery exceptions are not persisted verbatim; the outbox stores only a bounded exception-type summary and logs a message identifier and attempt count, not message content or token material.

No production email provider is selected or configured by default. `SmtpEmailSender` uses MailKit and supports provider-independent SMTP configuration (`StartTls` on port 587, `ImplicitTls` on port 465, `Auto`, or `None`). When no `Smtp` settings are configured, the API starts normally in development and throws `EmailDeliveryNotConfiguredException` if delivery is attempted. When any `Smtp` setting is provided, `SmtpOptionsValidator` validates `Host`, `FromAddress`, `Port`, `TimeoutMilliseconds`, `SecurityMode`, and `Username`/`Password` consistency at startup.

### Configuring SMTP Safely (User Secrets / Environment Variables)

Never commit real SMTP credentials to `appsettings.json` or source control. Use .NET User Secrets in development or environment variables in deployed environments:

```json
{
  "Smtp": {
    "Host": "smtp.example.test",
    "Port": 587,
    "SecurityMode": "StartTls",
    "FromAddress": "no-reply@example.test",
    "FromDisplayName": "AI Compass",
    "TimeoutMilliseconds": 15000
  }
}
```

Set credentials via User Secrets:

```powershell
dotnet user-secrets set "Smtp:Host" "smtp.example.test"
dotnet user-secrets set "Smtp:Port" "587"
dotnet user-secrets set "Smtp:SecurityMode" "StartTls"
dotnet user-secrets set "Smtp:FromAddress" "no-reply@example.test"
dotnet user-secrets set "Smtp:Username" "<smtp-username>"
dotnet user-secrets set "Smtp:Password" "<smtp-password>"
```

Or via environment variables (`Smtp__Host`, `Smtp__Port`, `Smtp__SecurityMode`, `Smtp__FromAddress`, `Smtp__Username`, `Smtp__Password`).

## Data Protection Key Persistence & Multi-Instance Deployment

ASP.NET Core Data Protection encrypts `EmailOutboxMessages.ProtectedPayload` (via `EmailOutboxQueue` using purpose `"AICompass.EmailOutbox.Payload.v1"`) as well as ASP.NET Core Identity email confirmation tokens.

- **Persist across restarts**: If Data Protection keys are ephemeral, restarting the API or background worker generates a new key ring, making previously queued outbox payloads and issued confirmation tokens undecryptable (`CryptographicException`).
- **Share across instances**: If multiple API or worker instances run behind a load balancer without a shared key ring, an outbox message encrypted by instance A cannot be unprotected by instance B.
- **Production requirement**: Production deployments must configure a persistent, shared Data Protection key ring (such as shared encrypted storage or a cloud key vault/storage provider) with strict access control and key encryption at rest.

The `EmailOutboxMessages` migration (`20261208203046_AddEmailOutboxMessages`) includes nullable SQL Server `datetimeoffset` `CompletedAt` and a `(Status, CompletedAt)` retention index, in addition to checks that keep status, sent timestamp, completion timestamp, attempt count, and processing claim fields consistent.
