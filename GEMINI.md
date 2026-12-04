# GEMINI.md — Literature Millionaire (`Kitabxana 2.0` / `Ayın kitabı`)

## Project Overview

**Literature Millionaire** is a full-stack quiz game web application (kiosk & web) built around Azerbaijani literature, general knowledge, and botanical collections (`Ədəbiyyat Dünyası`, `Bilik yarışı`, `Yaşıl Bakı`, `Green Garden Kolleksiyası`, and monthly book campaigns).

The repository is organized into four main areas:
- `backend/` — ASP.NET Core 10 Web API (`LiteratureMillionaire.API`) and xUnit test suite (`LiteratureMillionaire.Tests`)
- `frontend/` — React 19 + TypeScript + Vite 8 + Tailwind CSS v4 SPA
- `deploy/` — Production Docker Compose stack (`postgres:16-alpine`, `migrate`, `api`, `web` Nginx) and backup scripts
- `tools/` & `docs/` — Python question/image import scripts, integration docs (`qrlog-integration.md`, `qrlog-phone-signin.md`, `admin-panel-plan.md`), and UI screenshots

---

## Architecture & Tech Stack

### Backend (`backend/LiteratureMillionaire.API`)
- **Framework**: .NET 10 (`net10.0`), ASP.NET Core Web API
- **Database**: PostgreSQL 16+ via EF Core 10 & `Npgsql.EntityFrameworkCore.PostgreSQL` (SQLite is used *only* in `LiteratureMillionaire.Tests`)
- **API Documentation**: Swashbuckle.AspNetCore (`SwaggerGen` / `SwaggerUI` in `Development`)
- **Image Processing**: `SkiaSharp` (for uploaded question/category images)
- **Authentication & Authorization**:
  - **Players**: QRLog sign-in (`QrLoginController` / `QrLoginService`, HMAC-signed vouch via `QrLog__VouchSecret`) and Email 6-digit code sign-in (`EmailLoginController` / `EmailLoginService`). Controlled by `GameSignInPolicy` (`Game:RequireQrLogin`, fail-closed outside `Development`/`Testing`).
  - **Admins**: Cookie authentication (`kitabxana_admin`, `HttpOnly`, `Secure`, `SameSite=Strict`, 8h absolute) authorized against `Admin__Phones` via `AdminRequirementHandler`. State-changing `/api/admin/*` requests require a custom CSRF header (`AdminAuth.CsrfHeader = "1"`). Break-glass login supported via `--admin-link <phone> [name]`.
- **Game State**: Active game sessions and pending login tickets live in `IMemoryCache`.
- **Embedded Seed Data**: Question banks (`bilik-yarisi`, `edebiyyat-dunyasi`, `yasil-baki`, `green-garden`) are compiled as `EmbeddedResource` JSON files in `Seed/Data/` and seeded by `DbSeeder`.
- **Key Entities** (`Entities/`): `Book`, `MonthlyCampaign`, `QuizMode`, `Question`, `Participant`, `QuizAttempt`, `UploadedImage`, `AdminAuditEntry`, `AdminLoginLink`.
- **Controllers** (`Controllers/`):
  - Public/Player: `GameController`, `CampaignsController`, `BooksController`, `QuestionsController`, `QrLoginController`, `EmailLoginController`
  - Admin (`/api/admin/*`): `AdminSessionController`, `AdminCampaignsController`, `AdminCategoriesController`, `AdminBooksController`, `AdminQuestionsController`, `AdminImportController`, `AdminResultsController`, `AdminUploadsController`, `AdminAuditController`
- **Health Check**: `GET /health` checks PostgreSQL connectivity.

### Frontend (`frontend/`)
- **Framework**: React 19, TypeScript 6, Vite 8, Tailwind CSS v4 (`@tailwindcss/vite`), React Router v7, Axios
- **Linter**: `oxlint`
- **Dev Proxy**: Vite dev server runs on `http://localhost:5173` and proxies `/api` to `http://localhost:5169`.
- **Key Routes** (`src/App.tsx`):
  - Kiosk/Player: `/`, `/register/:campaignId`, `/game`, `/leaderboard/:campaignId`, `/qr/:code`
  - Admin: `/admin/link`, `/admin/*` (campaigns, books, images, results, audit, questions-editor, import, categories)

### Deployment (`deploy/`)
- `deploy/compose.yml` runs 4 services: `db` (PostgreSQL 16), `migrate` (one-shot `dotnet LiteratureMillionaire.API.dll --migrate-only`), `api` (port 8080 internal), and `web` (Nginx serving frontend + read-only `/uploads` + proxying `/api`).
- Public HTTPS is terminated by an external reverse proxy on `shared-proxy`.

---

## Common Commands

### Backend
```bash
# Run API locally (Development, http://localhost:5169)
cd backend/LiteratureMillionaire.API
dotnet run --launch-profile http

# Run tests (xUnit + SQLite in-memory)
cd backend
dotnet test

# Apply EF Core migrations manually
cd backend/LiteratureMillionaire.API
dotnet ef database update

# Add a new EF Core migration
dotnet ef migrations add <MigrationName>
```

### Frontend
```bash
cd frontend
npm install
npm run dev      # Vite dev server on http://localhost:5173
npm run build    # TypeScript check + production build
npm run lint     # Run oxlint
```

---

## Configuration & Conventions

- **Never commit secrets**: Database passwords, `QrLog__VouchSecret`, SMTP credentials, and `Admin__Phones` are supplied via environment variables (`ConnectionStrings__DefaultConnection`, etc.) or `deploy/.env`.
- **PII / Error Sanitization**: Database failures (including migrations and unique-index violations on phone numbers) must never log raw PostgreSQL exception details (`PostgresErrors` extracts safe `SqlState` and constraint names only).
- **UI Language**: User-facing strings, validation messages, and admin UI are primarily in Azerbaijani.
- **No Unsolicited Git Operations**: Do not commit or push changes unless explicitly requested.
