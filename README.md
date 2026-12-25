# AI Compass V2 — AI Tool Discovery Platform

[![.NET](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![Angular](https://img.shields.io/badge/Angular-22.3-DD0031?logo=angular)](https://angular.dev/)
[![TypeScript](https://img.shields.io/badge/TypeScript-6.0-3178C6?logo=typescript)](https://www.typescriptlang.org/)
[![SQL Server](https://img.shields.io/badge/SQL%20Server-EF%20Core%2010-CC2927?logo=microsoftsqlserver)](https://learn.microsoft.com/en-us/ef/core/)
[![Tests](https://img.shields.io/badge/Tests-xUnit%20%2B%20Testcontainers%20%2B%20Vitest-2EA44F)](#testing)

**AI Compass V2** is a full-stack web application for discovering, evaluating, comparing, and curating AI tools. Built with **Angular 22**, **ASP.NET Core (.NET 10)**, **Entity Framework Core**, and **SQL Server**, it combines a public discovery experience with role-based administration and an automated, SSRF-hardened AI tool acquisition pipeline.

---

## Table of Contents

- [Project Overview](#project-overview)
- [Key Features](#key-features)
- [Screenshots](#screenshots)
- [Technology Stack](#technology-stack)
- [System Architecture](#system-architecture)
- [Project Structure](#project-structure)
- [Getting Started](#getting-started)
- [Configuration and Environment Variables](#configuration-and-environment-variables)
- [Authentication and Security](#authentication-and-security)
- [Automated AI Tool Acquisition](#automated-ai-tool-acquisition)
- [API Documentation](#api-documentation)
- [Testing](#testing)
- [Future Enhancements](#future-enhancements)
- [Contributing](#contributing)
- [License](#license)
- [Author](#author)

---

## Project Overview

### Problem Statement
The AI tool ecosystem grows daily across fragmented directories, feeds, and repositories. Users struggle to find trustworthy tools tailored to their actual tasks, compare tools side by side without marketing noise, or keep track of saved tools across sessions. Meanwhile, platform operators need a safe, repeatable way to ingest candidate tools without publishing unverified or duplicate entries.

### Objectives & Intended Users
- **Visitors & Registered Users:** Search, filter, and compare published AI tools; describe a task in plain language using the **AI Tool Finder**; and save bookmarks seamlessly across anonymous and authenticated sessions.
- **Administrators:** Manage categories and catalog records, configure automated acquisition sources, monitor background ingestion jobs, and enforce a strict **Verify → Approve → Publish** governance workflow before any tool becomes publicly visible.

---

## Key Features

### Public Discovery & User Workflows
- **AI Tool Discovery & Catalog (`/ai-tools`):** Server-side pagination, debounced search, active-category filtering, and sorting by name or creation date.
- **AI Tool Details (`/ai-tools/:slug`):** Full tool profile with description, category metadata, safe external links (`rel="noopener noreferrer"`), and initial-monogram fallbacks for broken logos.
- **Side-by-Side Tool Comparison (`/compare-tools` & `/compare`):**
  - `/compare-tools` lets users pick any two published tools side by side to inspect categories, descriptions, official websites, and publication status.
  - `/compare` + the persistent `ComparisonBar` supports session-backed comparison directly from catalog and detail pages.
- **AI Tool Finder (`/`):** Anonymous-friendly deterministic matching (`POST /api/tools/match`) that accepts a 3–500 character task description, returns up to 3 published tools with matched use cases and grounded reasons, and never exposes internal scoring weights.
- **Anonymous & Authenticated Bookmarks (`/bookmarks`):** Works offline in `localStorage` for anonymous visitors and automatically migrates/syncs to SQL Server (`POST /api/bookmarks/import`) upon sign-in with retry support.
- **User Onboarding & Recommendations Infrastructure:**
  - Authenticated first-time users receive an accessible onboarding dialog (`OnboardingPrompt`) to select category and use-case interests.
  - The backend provides `/api/preferences` and `/api/recommendations` (scoring published tools by saved interests and optional browsing history) plus view-history tracking (`POST /api/recommendations/history/{toolSlug}`).
  - *Current homepage behavior:* The homepage `Recommended for You` section currently displays 6 featured published tools; wiring `RecommendationService` directly into the homepage recommendation grid is a planned enhancement.
- **Account Management:** Registration with email confirmation, login, CSRF-protected refresh-token rotation, forgot/reset password via fragment-based tokens, `logout`, and `logout-all` session revocation.

### Admin & Automated Acquisition Workflows
- **Admin Dashboard (`/admin`):** Role-protected (`Admin`) workspace with shared navigation, public-site shortcut, and logout.
- **Category & Tool Management (`/admin/categories`, `/admin/tools`):** Create/edit categories and tools with automatic unique slug allocation, `NormalizedOfficialUrl` deduplication, and `409 Conflict` handling.
- **Automated Acquisition Pipeline (`/admin/acquisition`):** Configure `Rss`, `Sitemap`, and `GitHubDataset` sources, trigger manual or scheduled runs, submit bulk URL batches (up to 200 URLs), inspect job items (with 500-item display limit & truncation metadata), and cancel pending/processing jobs.
- **Review & Publication Governance (`/admin/review`, `/admin/publication`):** Multi-stage lifecycle enforcement (`VerificationStatus`: Pending/Verified/Rejected; `ApprovalStatus`: Pending/Approved/Rejected) backed by SQL Server check constraints so only **Verified + Approved** tools can be published.

---

## Screenshots

> Screenshots are not yet committed to the repository. Placeholder slots are reserved below:

| Public Home & AI Tool Finder | Catalog & Side-by-Side Comparison |
|---|---|
| `<!-- Add docs/screenshots/home-tool-finder.png -->` | `<!-- Add docs/screenshots/compare-tools.png -->` |

| Admin Acquisition & Job Inspector | Admin Review & Publication Queue |
|---|---|
| `<!-- Add docs/screenshots/admin-acquisition.png -->` | `<!-- Add docs/screenshots/admin-review.png -->` |

---

## Technology Stack

| Layer | Technologies |
|---|---|
| **Frontend** | Angular `22.3.4`, TypeScript `~6.0.2`, RxJS `~7.8.0`, Standalone Components & Signals, SCSS |
| **Backend API** | ASP.NET Core Web API (`.NET 10.0`), C#, Swashbuckle / OpenAPI `10.3.1` |
| **Data & ORM** | Entity Framework Core `10.0.16`, SQL Server (`Microsoft.EntityFrameworkCore.SqlServer`) |
| **Auth & Security** | ASP.NET Core Identity `10.0.16`, JWT Bearer `10.0.14`, Antiforgery (`X-CSRF-TOKEN`), IP Rate Limiting |
| **Acquisition & Email** | `AngleSharp 1.11.3` (HTML parsing), `Tomlyn 2.11.6` (TOML datasets), `MailKit 5.2.0` (SMTP outbox) |
| **Testing** | xUnit `2.9.3`, `Microsoft.AspNetCore.Mvc.Testing 10.0.14`, `Testcontainers.MsSql 4.16.0`, Vitest `5.1.2`, `jsdom 30.0.0` |

---

## System Architecture

```mermaid
flowchart LR
    Browser["Angular 22 SPA<br/>(Signals, Guards, AuthInterceptor)"]
    Proxy["Dev Proxy / Reverse Proxy<br/>(/api/**)"]
    API["ASP.NET Core Web API (.NET 10)<br/>Middleware: ForwardedHeaders -> SecurityHeaders -> CORS -> RateLimiter -> Auth"]
    Services["Domain & Application Services<br/>(ToolMatcher, Auth/Refresh, EmailOutbox, AcquisitionPipeline)"]
    Workers["Background Services<br/>(AcquisitionWorker, EmailOutboxWorker)"]
    DB[("SQL Server<br/>EF Core 10 + Identity + Constraints")]
    External["External Targets<br/>(RSS, Sitemaps, GitHub, SMTP)"]

    Browser <-->|HTTPS / JSON + Cookies| Proxy
    Proxy <--> API
    API --> Services
    Services <--> DB
    Workers <--> DB
    Workers -->|SafeHttpFetcher + SSRF + HostRateLimiter| External
```

- **Frontend (`frontend/`):** Single-page application using standalone components, signal-based state, `authInterceptor` (single-flight `401` refresh-and-retry), and route guards (`adminGuard`).
- **API Layer (`Controllers/`):** Thin REST controllers returning `ProblemDetails` / `ValidationProblemDetails`, enforcing `[Authorize]` / `Admin` policies, and applying IP-based rate-limit policies.
- **Service & Background Layer (`Services/`, `Authentication/`, `Email/`):** Encapsulates deterministic tool matching, refresh-token rotation, encrypted email outbox queueing/delivery, and lease-based acquisition processing.
- **Database Layer (`Data/`, `Models/`):** SQL Server schema managed via EF Core migrations with check constraints, filtered unique indexes (`UX_AiTools_NormalizedOfficialUrl`, `UX_RefreshTokens_FamilyId_Active`), `SERIALIZABLE` transactions, and `sp_getapplock` coordination.

---

## Project Structure

```text
AI-Compass-V2/
├── backend/
│   ├── AICompass.sln
│   ├── AICompass.Api/
│   │   ├── Authentication/        # JWT access tokens, refresh token rotation, password reset
│   │   ├── Authorization/         # Application roles (User, Admin) and policies
│   │   ├── Configuration/         # Strongly-typed options & startup validators
│   │   ├── Contracts/             # Request/response DTOs and query models
│   │   ├── Controllers/           # Public, user, auth, health, and admin API endpoints
│   │   ├── Data/                  # AICompassDbContext, EF configurations, and migrations
│   │   ├── Email/                 # Data-protected outbox queue, worker, and MailKit sender
│   │   ├── Identity/              # Identity setup, role initializer, registration, dev bootstrap
│   │   ├── Models/                # Domain entities and enums
│   │   ├── Security/              # Security headers middleware & allowed-origin validation
│   │   └── Services/              # Matching, HTML extraction, SSRF fetcher, acquisition pipeline
│   ├── AICompass.Api.Tests/       # Fast unit tests (matching, auth, SSRF, rate limiter, SMTP)
│   └── AICompass.Api.IntegrationTests/ # Full-stack SQL Server + Testcontainers integration tests
└── frontend/
    ├── angular.json
    ├── proxy.conf.json            # Proxies /api/** to http://localhost:5097 in development
    └── src/app/
        ├── auth/                  # AuthService, authInterceptor, authGuard/adminGuard
        ├── components/            # Shared UI components (BrandLogo)
        ├── config/                # API base URL configuration (/api)
        ├── layout/                # MainLayout, Navbar, AdminNav, ComparisonBar, OnboardingPrompt
        ├── models/                # TypeScript interfaces matching backend DTOs
        ├── pages/                 # Public, auth, and admin route pages + Vitest specs
        ├── services/              # HTTP API services and shared admin error extractor
        └── utils/                 # Navigation scroll and accessible modal focus-trap helpers
```

---

## Getting Started

### Prerequisites
- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [Node.js](https://nodejs.org/) (LTS) and `npm` (`10.9+`)
- SQL Server (LocalDB, SQL Server Express, or Docker SQL Server)
- Docker Desktop (optional for local DB, **required** for SQL Server Testcontainers integration tests)

### 1. Clone the Repository
```bash
git clone https://github.com/Nocap21/AI-Compass-V2.git
cd AI-Compass-V2
```

### 2. Configure Backend User Secrets
```bash
cd backend/AICompass.Api
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=(localdb)\\mssqllocaldb;Database=AICompassV2;Trusted_Connection=True;MultipleActiveResultSets=true"
dotnet user-secrets set "Jwt:SigningKey" "replace-with-a-secure-random-signing-key-at-least-32-chars"
dotnet user-secrets set "AllowedOrigins:Origins:0" "http://localhost:4200"
```

### 3. Apply Database Migrations
```bash
dotnet ef database update --project backend/AICompass.Api
```

### 4. Run the Backend API (HTTP Profile for Angular Proxy)
Use the `http` launch profile so `UseHttpsRedirection` does not redirect proxied requests from `http://localhost:5097`:
```bash
dotnet run --project backend/AICompass.Api --launch-profile http
```
- API base URL: `http://localhost:5097`
- Swagger UI (Development): `http://localhost:5097/swagger`

### 5. Install Frontend Dependencies & Start Angular
In a separate terminal:
```bash
cd frontend
npm install
npm start
```
- Frontend URL: `http://localhost:4200` (proxies `/api/**` to `http://localhost:5097` via `frontend/proxy.conf.json`)

---

## Configuration and Environment Variables

Use `.NET User Secrets` in Development and environment variables / secret management in deployed environments. Never commit real credentials.

| Setting Key | Required | Description | Example / Placeholder |
|---|---|---|---|
| `ConnectionStrings:DefaultConnection` | Yes | SQL Server connection string | `Server=...;Database=AICompassV2;...` |
| `Jwt:SigningKey` | Yes | Symmetric HS256 signing key (min 32 chars) | `<32+-char-secret-key>` |
| `Jwt:Issuer` / `Jwt:Audience` | Yes | Token issuer and audience (`appsettings.json`) | `AICompass.Api` / `AICompass.Client` |
| `AllowedOrigins:Origins:0` | Yes | Allowed frontend origin(s) for CORS & email links | `http://localhost:4200` |
| `AllowedHosts` | Yes (Prod) | Allowed host header(s) (`appsettings.Production.json` defaults to `localhost`) | `your-domain.example` |
| `ForwardedHeaders:Enabled` | Behind Proxy | Enables `X-Forwarded-For` / `X-Forwarded-Proto` with explicit `KnownProxies`/`KnownNetworks` | `false` (dev) |
| `Smtp:Host`, `Smtp:Port`, `Smtp:FromAddress`, `Smtp:Username`, `Smtp:Password` | Optional (for live email) | MailKit SMTP settings; validated on startup if any SMTP key is set | `smtp.example.com`, `587`, `no-reply@example.com` |
| `RefreshTokenCookie:SecureInDevelopment` | Optional | Defaults to `true` (`localhost` works over HTTP in Chromium/Firefox; set `false` for non-localhost HTTP testing) | `true` |

---

## Authentication and Security

- **JWT + Refresh Token Rotation:** Short-lived JWT access tokens (default 15 minutes, kept in memory on the Angular client) paired with `HttpOnly`, `SameSite=Lax`, `Path=/api/auth` refresh cookies. Refresh tokens are 32-byte CSPRNG values stored as SHA-256 hashes with family tracking (`FamilyId`), `RowVersion` optimistic concurrency, and reuse detection that revokes the active token family on replay.
- **CSRF & Origin Protection:** State-changing cookie endpoints (`/api/auth/refresh`, `/api/auth/logout`) validate both `Origin` (against `AllowedOrigins`) and ASP.NET Core Antiforgery (`X-CSRF-TOKEN` header + `AICompass.Antiforgery` `SameSite=Strict` cookie).
- **Password & Recovery Security:** ASP.NET Core Identity password hashing (`PasswordHasher`) with lockout protection; `/api/auth/forgot-password` returns uniform `202 Accepted` responses to prevent account enumeration, delivers reset links using URL fragments (`#...`) cleared immediately from browser history, and `/api/auth/reset-password` atomically updates the password and revokes all active refresh-token families in one `SERIALIZABLE` transaction.
- **Role-Based Authorization:** `User` and `Admin` roles initialized idempotently at startup (`ApplicationRoleInitializer`), with `Admin` policy protecting `/api/admin/**`.
- **Rate Limiting & Security Headers:** Six IP-partitioned `FixedWindowRateLimiter` policies (`RegistrationAttempts`, `ResendConfirmationAttempts`, `ConfirmEmailAttempts`, `PasswordResetAttempts`, `LoginAttempts`, `ToolMatchAttempts`), plus HSTS (non-Development), `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy`, and `Content-Security-Policy`.

---

## Automated AI Tool Acquisition

1. **Supported Sources:**
   - `Rss` (RSS 2.0 / Atom feeds)
   - `Sitemap` (XML sitemaps & sitemap indexes, up to 10 child sitemaps)
   - `GitHubDataset` (public GitHub JSON/TOML datasets via API or raw URLs, 5 MB cap)
   - Ad-hoc `BulkUrls` batches (up to 200 URLs per submission)
2. **Background Processing & Concurrency Safety:**
   - `AcquisitionWorker` materializes due scheduled sources atomically (`OUTPUT` clause in `AcquisitionJobStore`), claims jobs with `UPDLOCK, READPAST, READCOMMITTEDLOCK` and a `ClaimId` lease, and renews leases periodically via `RenewLeaseAsync`.
   - Persistently failing scheduled sources apply bounded exponential backoff (base `ScheduleIntervalMinutes`, capped at 24 hours) without overwriting newer administrator schedule edits.
3. **SSRF, Redirect & Rate-Limit Protections:**
   - `SafeHttpFetcher` + `SafeSocketsHttpTransport` validate URLs, block private/loopback/link-local IP ranges both before request and inside `SocketsHttpHandler.ConnectCallback` (preventing DNS rebinding), disable automatic redirects (`AllowAutoRedirect = false`), strip `BearerToken` on cross-origin redirects, cap response sizes, and enforce bounded per-host throttling (`HostRateLimiter`, max 1,024 reference-counted host slots).
4. **Atomic Persistence & Governance:**
   - Each newly discovered candidate `AiTool` (`VerificationStatus = Pending`, `ApprovalStatus = Pending`, `IsPublished = false`) and its `AcquisitionJobItem` provenance row commit atomically in a single transaction, deduplicated by `NormalizedOfficialUrl` and `(SourceId, ExternalReferenceId)`.

---

## API Documentation

Swagger / OpenAPI is enabled in `Development` at `/swagger` (`Program.cs`).

| Group | Base Route | Key Endpoints |
|---|---|---|
| **Health** | `/api/health` | `GET /`, `GET /ready` |
| **Auth** | `/api/auth` | `GET /me`, `GET /csrf`, `POST /login`, `POST /register`, `POST /confirm-email`, `POST /resend-confirmation`, `POST /refresh`, `POST /logout`, `POST /logout-all`, `POST /forgot-password`, `POST /reset-password` |
| **Public Discovery** | `/api/tools`, `/api/categories`, `/api/use-cases` | `GET /api/tools`, `GET /api/tools/{slug}`, `POST /api/tools/match`, `GET /api/categories`, `GET /api/use-cases` |
| **User Personalization** | `/api/bookmarks`, `/api/preferences`, `/api/recommendations`, `/api/collections` | Bookmarks CRUD + `/import`; Preferences `GET`/`PUT` + `/skip-onboarding` + `/browsing-history`; Recommendations `GET` + `/history/{toolSlug}`; Collections CRUD |
| **Admin Catalog & Review** | `/api/admin` | `GET /access`, Categories CRUD, Tools CRUD, `/verification/{verify\|reject\|reopen}`, `/approval/{approve\|reject\|reopen}`, `/publication/{publish\|unpublish}` |
| **Admin Acquisition** | `/api/admin/acquisition` | `GET`/`POST /sources`, `PUT /sources/{id}`, `POST /sources/{id}/run`, `POST /bulk-urls`, `GET /jobs`, `GET /jobs/{id}`, `POST /jobs/{id}/cancel` |

---

## Testing

### Backend Unit Tests (`xUnit`)
```bash
dotnet test backend/AICompass.Api.Tests/AICompass.Api.Tests.csproj
```

### Backend SQL Server Integration Tests (`xUnit` + `Testcontainers.MsSql`)
Requires **Docker** running:
```powershell
$env:AICOMPASS_IT_START_SQLSERVER = "1"
$env:AICOMPASS_IT_APPLY_MIGRATIONS = "1"
dotnet test backend/AICompass.Api.IntegrationTests/AICompass.Api.IntegrationTests.csproj
```

### Frontend Unit Tests (`Vitest`)
```bash
cd frontend
npx ng test --watch=false
```

### Builds
```bash
dotnet build backend/AICompass.sln
cd frontend && npm run build
```

---

## Future Enhancements

- **Persistent Data Protection Key Ring:** Persist ASP.NET Core Data Protection keys (`PersistKeysToDbContext`) with at-rest encryption for multi-instance and restart-safe outbox/antiforgery/Identity tokens.
- **Personalized Homepage Recommendations UI:** Connect `RecommendationService` to the homepage `Recommended for You` section for authenticated users with configured onboarding interests (with public featured tools as fallback).
- **Collections Frontend UI:** Build Angular UI on top of the existing `/api/collections` backend endpoints.
- **Production Deployment Configuration:** Configure live SMTP verified sender domain, production `AllowedHosts`, `AllowedOrigins`, and reverse-proxy `ForwardedHeaders`.

---

## Contributing

Contributions and feedback are welcome:
1. Fork the repository and create a feature branch from `main`.
2. Keep changes focused and add/update unit or integration tests for new behavior.
3. Ensure backend builds, backend unit/integration tests, and `ng test --watch=false` pass before opening a pull request.

---

## License

No license file is currently included in this repository. All rights are reserved by the author unless a license is added.

---

## Author

**Harsh Randive**  
GitHub: [@Nocap21](https://github.com/Nocap21)
