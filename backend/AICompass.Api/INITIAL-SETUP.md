# Initial Development Setup & Catalog Population

This guide covers bootstrapping the first `Admin` account, confirming email in Development without live SMTP delivery, and populating the first published AI tools in **AI Compass V2**.

---

## Prerequisites

1. **Migrations applied** to your development SQL Server database (`AICompassDb` on `DESKTOP-SU35L9K\SQLEXPRESS`).
2. **User Secrets configured** in `backend\AICompass.Api` (`ConnectionStrings:DefaultConnection`, `Jwt:SigningKey`, `AllowedOrigins:Origins`).
3. **An existing registered account** (created via `/signup` or `POST /api/auth/register`). Registration creates accounts with `EmailConfirmed = false` and only the `User` role.

---

## 1. Initial Admin Provisioning (Development Only)

Run the one-time CLI bootstrap command from the repository root, specifying the email of an existing account:

```powershell
dotnet run --project backend\AICompass.Api\AICompass.Api.csproj --launch-profile http -- bootstrap-admin --email <user@example.com>
```

### Behavior & Safeguards
- **Development-only:** Refuses to run unless `ASPNETCORE_ENVIRONMENT=Development` (provided by `--launch-profile http`).
- **Explicit invocation:** Never runs automatically on web server startup.
- **Existing user required:** Refuses if no account exists for `--email`.
- **Single initial Admin:** Assigns the existing `Admin` role using ASP.NET Core Identity APIs. Refuses if a *different* user already holds the `Admin` role.
- **Idempotent:** Re-running with the same already-provisioned Admin account reports its current state without modifying privileges.

---

## 2. Development Email Confirmation

Login requires `EmailConfirmed = true`. If SMTP delivery is not configured or not yet verified in Development, confirm the account using ASP.NET Core Identity's token workflow via one of the two Development-only options below:

### Option A — Confirm directly via Identity token (recommended)
Generates an Identity email-confirmation token and immediately redeems it through `UserManager.ConfirmEmailAsync` (without printing the token):

```powershell
dotnet run --project backend\AICompass.Api\AICompass.Api.csproj --launch-profile http -- confirm-email-dev --email <user@example.com>
```

### Option B — Generate a local browser confirmation link
Generates an Identity email-confirmation token and prints a one-time `/confirm-email#userId=...&token=...` URL under the first configured `AllowedOrigins:Origins` origin to interactive `stdout` (requires both backend and frontend running to submit the form):

```powershell
dotnet run --project backend\AICompass.Api\AICompass.Api.csproj --launch-profile http -- confirm-email-dev --email <user@example.com> --link
```

---

## 3. Start the Application & Sign In as Admin

1. Start the backend (`http` profile):
   ```powershell
   dotnet run --project backend\AICompass.Api\AICompass.Api.csproj --launch-profile http
   ```
2. In another terminal, start the Angular frontend:
   ```powershell
   cd frontend
   npm start
   ```
3. Open `http://localhost:4200/login` and sign in with the confirmed Admin account.
4. Navigate to `http://localhost:4200/admin`.

---

## 4. Create Categories

Create active categories **before** importing tools so automated acquisition can map category hints/tags automatically:

1. Open **Admin → Categories** (`/admin/categories`).
2. Click **Add Category**.
3. Enter a **Name** (e.g. `Writing`, `Coding`, `Image Generation`, `Productivity`) and optional **Description**, then click **Create category**.
4. Newly created categories default to `IsActive = true` with an auto-generated unique slug.

---

## 5. Populate Initial Tools

Choose one or more of the supported Admin workflows:

### Option A — Bulk URLs (Fastest for initial curated tools)
1. Open **Admin → Acquisition** (`/admin/acquisition`).
2. Under **Submit Bulk URLs**, enter one public HTTP/HTTPS tool URL per line.
3. Click **Submit URLs** (`POST /api/admin/acquisition/bulk-urls`).
4. Monitor the job under **Acquisition Jobs** (click **Refresh** or **Details** to inspect per-URL item outcomes).

### Option B — Automated Acquisition Source (`Rss`, `Sitemap`, or `GitHubDataset`)
1. Open **Admin → Acquisition** (`/admin/acquisition`).
2. Click **Add Source**, enter:
   - **Name** and **Source type** (`Rss`, `Sitemap`, or `GitHubDataset`)
   - **Base URL** (public `http://` or `https://` URL)
   - Ensure **Active** is checked (and optionally configure **Scheduled** + interval in minutes)
   - For `GitHubDataset`, provide **Configuration JSON** matching `GitHubDatasetConfig` (e.g., `owner`, `repository`, `filePath`, `branchOrRef`, `format`, `retrievalMethod`, `itemsPath`, `enrichFromHtml`, `fieldMapping`).
3. Click **Create source**, then click **Run now** on the source row (`POST /api/admin/acquisition/sources/{id}/run`).

### Option C — Manual Creation
1. Open **Admin → Tools** (`/admin/tools`).
2. Click **Add AI Tool**, fill in **Name**, **Short description**, **Description**, **Official URL**, optional **Logo URL**, and **Category**, then click **Create tool**.

> All newly acquired or manually created tools start with `VerificationStatus = Pending`, `ApprovalStatus = Pending`, and `IsPublished = false`.

---

## 6. Review, Verify, Approve, and Publish

1. Open **Admin → Review** (`/admin/review`).
2. In the **Verification** tab:
   - Click **Details & Edit** if you need to adjust metadata or assign a **Category** before review.
   - Click **Verify** (`VerificationStatus` → `Verified`).
3. Switch to the **Approval** tab:
   - Click **Approve** (`ApprovalStatus` → `Approved`).
4. Open **Admin → Publication** (`/admin/publication`):
   - Locate the tool under **Ready for publication** and click **Publish** → **Confirm publish** (`IsPublished = true`).

---

## 7. Confirm Public Catalog Visibility

1. Open `http://localhost:4200/ai-tools`.
2. Confirm that active categories appear under **Browse by category** and published tools appear under **Featured tools** (with search, category filtering, sorting, and details pages working).
