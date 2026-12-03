# Questionnaire Builder

An Angular 22 SPA for building, sharing and scoring questionnaires with **SurveyJS**, backed by an ASP.NET Core API on PostgreSQL.

## Tech Stack

| Concern | Tool |
|---------|------|
| Framework | Angular 22 (standalone components, zoneless, signals) |
| Routing | Angular Router, one lazy route per page |
| Server state | `rxResource` reads, a small `mutation()` helper for writes |
| HTTP | Angular `HttpClient` with an interceptor |
| Styling | Tailwind CSS v4, CVA variants on attribute directives |
| Form builder | Own visual editor plus a raw JSON editor, with a live preview |
| Survey renderer | `survey-angular-ui` 2.5.22 (patched for Angular 22) |
| Results | Metric cards from the survey's `calculatedValues` |
| PDF export | Server side (QuestPDF), `GET /api/questionnaires/:id/pdf/` |
| Backend | ASP.NET Core 10 + EF Core 10 (`Backend/`, see [Backend/README.md](Backend/README.md)) |
| Database | PostgreSQL 16 (Docker Compose) |
| Unit tests | Vitest through `ng test` |
| E2E tests | Playwright |

## Getting Started

Needs the .NET 10 SDK, Node 24 through [nvm](https://github.com/nvm-sh/nvm) (corepack provides pnpm), Docker and [`just`](https://github.com/casey/just).

```bash
just install    # pnpm install with the pinned Node and pnpm
just dev        # Postgres + migrations + API on :8000 + Angular on http://localhost:4200
```

## Commands

```bash
just fe-dev       # Angular dev server only (proxies /api to :8000)
just build        # production build
just lint         # ESLint
just format       # Prettier
just test         # unit tests
just coverage     # unit tests with a merged line coverage table
just test-e2e     # Playwright (needs the API on :8000: just net-dev)
just fe <script>  # any other pnpm script in Frontend/
```

Run `just` to list the backend and database recipes.

## Feature Overview

Questionnaire types are templates. Questionnaires are deployed instances with a share link. Batteries group several types into one ordered sequence.

1. **Builder**: `/questionnaire-types/:id/json` edits the SurveyJS JSON in a visual or raw JSON mode, with a live preview.
2. **Respondent**: `/take/:shareToken` and `/take-battery/:shareToken` are public pages that render the survey and submit answers with computed metrics.
3. **Owner**: `/questionnaires/:id/results` shows the metric cards and links the PDF.

## Project Structure

```
Frontend/
  e2e/                 # Playwright specs
  src/app/
    api/               # HttpClient services and the interceptor
    builder/           # visual and JSON questionnaire editor
    lib/               # framework-free helpers (metrics, JSON patching, mutation)
    pages/             # one lazy component per route
    survey/            # SurveyRenderer
    testing/           # spec helpers and fixtures
    types/             # shared interfaces
    ui/                # button, input and dialog primitives
Backend/               # ASP.NET Core API, EF migrations, xUnit tests
```

See [AGENTS.md](AGENTS.md) for architecture and conventions.
