# Questionnaire Builder — Agent Instructions

React 19 + TypeScript SPA for building, sharing, and analysing questionnaires using **SurveyJS**. See [PLAN.md](Docs/Completed/PLAN.md) for full project history and [Docs/SurveyJS/](Docs/SurveyJS/README.md) for SurveyJS component docs.

---

## Commands

All commands can be run from the repo root (workspace delegates to `Frontend/`) or from `Frontend/` directly.

```bash
pnpm dev            # Vite dev server (http://localhost:5173)
pnpm build          # tsc -b && vite build
pnpm lint           # ESLint on Frontend/src/
pnpm lint:fix       # ESLint --fix
pnpm format         # Prettier on Frontend/src/
pnpm test           # Vitest (unit + integration)
pnpm coverage       # Vitest with coverage
pnpm test:e2e       # Playwright
```

Use `pnpm`, not `npm` or `yarn`.

### Backend

`Backend/` is an ASP.NET Core 10 + EF Core 10 API on PostgreSQL. It replaced a Django backend (milestone "Backend: Django to .NET") and kept its `/api` contract. See [Backend/README.md](Backend/README.md).

```bash
just dev            # Postgres (docker compose) + EF migrations + API on :8000 + Vite on :5173
just net-dev        # API only, on :8000
just net-migrate    # EF migrations; adopts a Django-built database on first run
just net-migration Name   # add an EF migration
just net-test       # xUnit + Testcontainers Postgres, under the shared test lock
just net-coverage   # same tests plus a per-file line coverage table (98.4% at last run)
uv run --no-project --with rich Backend/scripts/parity.py <api-a>/api <api-b>/api   # diff every GET endpoint of two APIs on one DB
```

- `just dev` frees ports 8000 and 5173 when it exits. Do not run it while other agents use servers on those ports.
- `Backend/docker-compose.yml` holds Postgres and an opt-in `api` service (`--profile api`, built from `Backend/Dockerfile`). The compose project name `backend` comes from the folder name and owns the dev DB volume, so do not move the file.
- Keep the JSON contract stable, because both frontends depend on it: field order, DRF-style error bodies, DRF datetime format (`ApiJson.cs`).
- `Frontend/e2e/backend-flows.spec.ts` runs against whatever backend is behind `/api` (start Vite with `VITE_API_BASE_URL=/api`; `Frontend/.env` points at a LAN IP). Set `E2E_API_URL` to target a backend directly.

> **Repo layout**: Frontend code lives in `Frontend/`. The root `package.json` and `pnpm-workspace.yaml` delegate all scripts to the `Frontend` package. To add dependencies, run `pnpm add <pkg>` from inside `Frontend/`.

---

## Architecture

| Concern | Tool | Key file |
|---------|------|----------|
| Routing | TanStack Router (file-based) | `Frontend/src/routes/` |
| Server state | TanStack React Query | `Frontend/src/hooks/` |
| Forms | Controlled React state (TanStack Form is installed but unused) | — |
| HTTP | Axios | `Frontend/src/lib/axios.ts` |
| Styling | Tailwind CSS v4 + Radix UI | `Frontend/src/index.css` |
| Types | Central interfaces | `Frontend/src/types/index.ts` |
| Form builder UI | React visual editor + raw JSON `<textarea>` | `Frontend/src/routes/questionnaire-types/$id/json.tsx` |
| Survey renderer | `survey-react-ui` | `Frontend/src/components/survey/SurveyRenderer.tsx` — accepts optional `theme` prop (key from `SURVEY_THEMES`); applies `themeJson` from `surveyJson` when present |
| Results | Metric cards from `calculatedValues` | `Frontend/src/routes/questionnaires/$id/results.tsx`. `SurveyDashboard.tsx` and `RawResponsesTable.tsx` exist but no route renders them |
| PDF export | Server side | `GET /api/questionnaires/:id/pdf/`, opened from the results page |
| Metrics utility | Pure functions | `Frontend/src/lib/metrics.ts` |
| Visual editor patch helpers | Pure functions | `Frontend/src/lib/surveyPatch.ts` — `patchSurveyJson`, `spliceJsonArray`, `getNestedValue` |
| Type API | Axios | `Frontend/src/api/questionnaireTypes.ts` |
| Instance API | Axios | `Frontend/src/api/questionnaires.ts` |
| Type hooks | TanStack React Query | `Frontend/src/hooks/useQuestionnaireTypes.ts` |
| Instance hooks | TanStack React Query | `Frontend/src/hooks/useQuestionnaires.ts` |
| Battery type API | Axios | `Frontend/src/api/batteryTypes.ts` — CRUD against `/battery-types/` |
| Battery instance API | Axios | `Frontend/src/api/batteries.ts` — CRUD against `/batteries/`; `getBatteryByToken(token)` hits `/batteries/by-token/:token/`; `createBattery` uses `{ battery_type, name }` |
| Battery type hooks | TanStack React Query | `Frontend/src/hooks/useBatteryTypes.ts` — `batteryTypeKeys`, `useBatteryTypes`, `useBatteryType`, `useCreateBatteryType`, `useUpdateBatteryType`, `useDeleteBatteryType` |
| Battery instance hooks | TanStack React Query | `Frontend/src/hooks/useBatteries.ts` — `batteryKeys`, `useBatteries`, `useBattery`, `useBatteryByToken`, `useCreateBattery`, `useDeleteBattery` |

---

## Feature Overview

The app has a **two-level model**: `QuestionnaireType` (the template/form definition) and `Questionnaire` (an instance/deployment with responses).

Three user flows:

```
1. Builder  →  /questionnaire-types/:id/json
              Raw JSON editor → saves surveyJson to QuestionnaireType via PATCH

2. Respondent  →  /take/:shareToken     (shareable public URL, no auth)
              Survey renderer reads surveyJson from QuestionnaireType
              → onComplete → PATCH /questionnaires/by-token/:token/submit/

3. Owner  →  /questionnaires/:id/results
              Fetches Questionnaire instance → metric cards from calculatedValues
              Download PDF → GET /api/questionnaires/:id/pdf/ (rendered by the backend)
```

**Shareable URL pattern**: `window.location.origin + /take/${questionnaire.shareToken}`
Copy-to-clipboard button lives on the questionnaire types page (`/questionnaire-types/share`).

---

## Route Structure

```
Frontend/src/routes/
  __root.tsx                         # layout (nav bar)
  index.tsx                          # redirect → /questionnaire-types
  questionnaire-types/
    index.tsx                        # list of QuestionnaireTypes with Edit / Deploy buttons
    new.tsx                          # create new QuestionnaireType → redirects to /json
    share.tsx                        # /questionnaire-types/share — shareable URLs for deployed instances
    $id/
      json.tsx                       # split-view: JSON editor (left) + live SurveyRenderer preview (right)
                                     # (no $id/index.tsx: /questionnaire-types/:id has no redirect)
  questionnaires/
    index.tsx                        # list of deployed Questionnaire instances (Submitted/Pending badges)
    new.tsx                          # deploy a new instance from a QuestionnaireType
    $id/
      results.tsx                    # metric cards + Download PDF
      index.tsx                      # redirect → results
      $responseId.tsx                # redirect → results
      view.tsx                       # placeholder ("Hello"), linked from the list's View button
  take/
    $id.tsx                          # Public respondent view — :id is the shareToken (no auth)
  battery-types/
    index.tsx                        # list of BatteryTypes with Edit / Deploy / Delete actions
    new.tsx                          # create new BatteryType → redirects to edit page
    $id.tsx                          # edit BatteryType — ordered list of QuestionnaireTypes (add/remove/reorder)
  batteries/
    index.tsx                        # list of Battery instances (Complete/Pending badges, Copy Link)
    new.tsx                          # deploy a new Battery from a BatteryType; accepts `batteryTypeId` search param
    $id.tsx                          # Battery detail — share link, per-questionnaire status table, Results links
  take-battery/
    $shareToken.tsx                  # Public respondent view — fetches battery by token, progress indicator, per-slot SurveyRenderer
```

Never edit `Frontend/src/routeTree.gen.ts` — it is auto-generated by the Vite plugin.

---

## SurveyJS Package Roles

| Package | npm install | Role | License |
|---------|-------------|------|---------|
| `survey-core` | peer dep | JSON model + logic engine | MIT |
| `survey-react-ui` | `pnpm add survey-react-ui` | Renders surveys to respondents | MIT |

See [Docs/SurveyJS/](Docs/SurveyJS/README.md) for full per-package docs.

---

## SurveyJS Integration Conventions

> See [`.github/instructions/surveyjs.instructions.md`](.github/instructions/surveyjs.instructions.md) for detailed patterns.

- **`QuestionnaireType.surveyJson`** (type `object`) stores the raw SurveyJS JSON schema. The old `questions: Question[]` array is superseded by this field.
- **JSON editor** saves via `PATCH /questionnaire-types/:id` with `{ surveyJson: <parsed JSON> }`.
- **Survey Renderer** submits via `survey.onComplete.add` → `PATCH /questionnaires/by-token/:token/submit/` (sets `answers` and `submittedAt`).
- **SurveyJS components are not SSR-safe** — this is a Vite SPA so no issue, but do not attempt server rendering.
- Always import SurveyJS CSS explicitly (see instructions file).
- `survey-creator-react` and `survey-creator-core` have been **removed** — do not re-add them.

---

## Key Conventions

### Routing
- Routes live in `Frontend/src/routes/` — the Vite plugin auto-generates `Frontend/src/routeTree.gen.ts`. **Never edit that file.**
- Root layout: `Frontend/src/routes/__root.tsx`. New routes follow the same export pattern as `Frontend/src/routes/index.tsx`.

### State / Queries
- Follow the query-key factory pattern in [`Frontend/src/hooks/useQuestionnaires.ts`](Frontend/src/hooks/useQuestionnaires.ts).
- Mutations must call `queryClient.invalidateQueries()` on success to refresh lists.

### Forms
- Simple forms use controlled React state or `@tanstack/react-form`.
- Validators receive `{ value }` (not the raw value) — TanStack Form v1 API.

### API Layer
- Add typed functions to the relevant file under `Frontend/src/api/`. Follow the Omit pattern for payloads (`Omit<T, 'id' | 'createdAt' | 'updatedAt'>`).
- Auth token is read from `localStorage` by the Axios interceptor — no manual headers needed.
- Set `VITE_API_BASE_URL` in `Frontend/.env` to point at the backend; defaults to `/api`.
- **QuestionnaireType API**: `Frontend/src/api/questionnaireTypes.ts` — CRUD against `/questionnaire-types/`.
- **Questionnaire instance API**: `Frontend/src/api/questionnaires.ts` — CRUD against `/questionnaires/`; `getQuestionnaireByToken(token)` hits `/questionnaires/by-token/:token/`; `submitAnswers(token, answers)` PATCHes `/questionnaires/by-token/:token/submit/`.
- **QuestionnaireType hooks**: `Frontend/src/hooks/useQuestionnaireTypes.ts` — `questionnaireTypeKeys`, `useQuestionnaireTypes`, `useQuestionnaireType`, `useCreateQuestionnaireType`, `useDeleteQuestionnaireType`.
- **Questionnaire instance hooks**: `Frontend/src/hooks/useQuestionnaires.ts` — `questionnaireKeys`, `useQuestionnaires`, `useQuestionnaire`, `useQuestionnaireByToken`, `useCreateQuestionnaire`, `useDeleteQuestionnaire`, `useSubmitAnswers`.
- The `/take/:shareToken` route calls `useQuestionnaireByToken` (public, no auth); answers submitted without auth via `useSubmitAnswers`.

### UI Components
- Reusable primitives live in `Frontend/src/components/ui/`. Use the `cn()` helper from `Frontend/src/lib/utils.ts` for className merging.
- Use CVA variants + `asChild` (Radix Slot) pattern — see [`Button.tsx`](Frontend/src/components/ui/Button.tsx).
- The visual form builder uses a **patch-based architecture** (PLAN-21): the raw `surveyJson` object is the single source of truth. Visual mode reads from it directly and applies targeted patches via `patchSurveyJson` / `spliceJsonArray`. No parse→rebuild round-trips occur.
- The main visual editor component is `Frontend/src/components/formBuilder/VisualEditor.tsx` — fully controlled, receives `surveyJson` + `onChange(newJson)`. Unknown properties (not in its known-prop sets) are never modified.
- `VisualEditor` edits `text`, `comment`, `radiogroup`, `checkbox`, `dropdown`, `tagbox`, `rating`, `boolean`, `html` and `expression` inline. Complex types (`imagepicker`, `multipletext`, matrices, panels) show a "use JSON mode" badge.
- Tailwind v4: theme values are CSS variables (e.g. `var(--color-primary)`) defined in `Frontend/src/index.css`.

### TypeScript
- Strict mode + `noUnusedLocals` + `noUnusedParameters` — unused variables cause **build failures**.
- `QuestionnaireType.questionnaireJson` is `object` (raw SurveyJS JSON). The old `questions: Question[]` array is **not** used for SurveyJS-powered forms.
- `QuestionnaireType.questionnaireJson` is `object` (raw SurveyJS JSON). A recipient page (if present) is stored as the first entry in `questionnaireJson.pages` with `name: "recipient_page"`. All element names inside a recipient page **must** be prefixed `recipient__` (double underscore) to avoid name collisions with main survey questions.
- `Questionnaire` (instance) has `answers_json: Record<string, unknown>`, `metrics_json?: Record<string, unknown>` (pre-computed calculatedValues stored at submit time; empty `{}` if not yet submitted or pre-PLAN-15), `surveyJsonSnapshot: object` in the API (DB column `questionnaire_json_snapshot`; snapshot of the type's `questionnaireJson` taken at submit time; empty `{}` if not yet submitted), and `submittedAt: string | null` (null = not yet submitted).
- **`surveyPatch.ts`**: `patchSurveyJson(json, path, value)` returns a new object with one field updated; `spliceJsonArray(json, arrayPath, index, deleteCount, ...items)` returns a new object with an array mutated; `getNestedValue(obj, path)` reads without modifying.
- `colCount` on `radiogroup`/`checkbox`: `-1` = horizontal row, `0` = vertical, `2`/`3`/`4` = N-column grid.
- Import alias `@/` maps to `Frontend/src/`.

---

## Testing

- **Unit/integration**: Vitest + Testing Library. Files in `Frontend/src/test/`. Globals (`describe`, `it`, `expect`, `vi`) are available without importing.
- **Setup**: [`Frontend/src/test/setup.ts`](Frontend/src/test/setup.ts) imports `@testing-library/jest-dom`.
- Each test file should wrap components with `QueryClientProvider` using a fresh `QueryClient({ defaultOptions: { queries: { retry: false } } })` to avoid cache pollution and timeout flakiness.
- Mock API calls with `vi.mock('../api/<file>')` at the top of the test. See [`JsonEditorPage.test.tsx`](Frontend/src/test/JsonEditorPage.test.tsx) for the full pattern.
- To mock a class used with `new` (e.g. `survey-core` `Model`), use `vi.hoisted()` + a `class` in the factory — arrow functions in `mockImplementation` are not constructors. See [`ResultsPage.test.tsx`](Frontend/src/test/ResultsPage.test.tsx) for the pattern.
- Use exact string matching (`findByText('Pending')`) not regex (`/Pending/i`) when the regex could match multiple elements with similar text (e.g. badge vs. title).
- **Current test count**: 211 frontend tests (22 files), 114 backend tests (`just net-test`), 12 Playwright tests.
- **E2E parity suite**: `Frontend/e2e/`, run with `just e2e` (React) or `just e2e angular`. It is the behaviour contract for the Angular port (milestone "Angular frontend"), so it uses only URLs, roles, visible text and the `data-testid`s on the builder page. Never use framework-specific selectors.
  - Needs an API on :8000 (`just net-dev`). Playwright starts the dev server if none is running.
  - `E2E_BASE_URL`, `E2E_WEB_CMD` and `E2E_TARGET` select the app; `E2E_API_URL` targets a backend directly. Helpers live in `e2e/helpers.ts`.
  - Specs seed through the API with `uniqueName()` and delete what they create (`Cleanup`), because they run against the dev database.
  - `backend-flows.spec.ts`: respondent take, battery take, results, list pages. `owner-flows.spec.ts`: create from template, visual and JSON editing (unknown properties survive), rename, theme, deploy, copy link, battery type build and reorder, battery deploy, redirects. `home.spec.ts`: root redirect.
  - Screenshots at 1280 px and 390 px go to `Frontend/test-results/screenshots/<target>/`.
- **PDF parity**: the .NET PDF resolver prints answers with Python `str()` rules (`True`, `None`, `{'a': 1}`), so text matches the PDFs the old Django backend produced. Keep that when changing `Pdf/QuestionResolver.cs`.

### Frontend test files

| File | Covers |
|------|--------|
| `surveyPatch.test.ts` | `patchSurveyJson`, `spliceJsonArray`, `getNestedValue` — 21 cases covering nested objects, array indices, sibling preservation |
| `metrics.test.ts` | `evaluateMetrics`, `metricsFromStored`, `formatLabel` utilities |
| `CopyButton.test.tsx` | CopyButton UI component |
| `JsonEditorPage.test.tsx` | `/questionnaire-types/:id/json` split-view editor |
| `NewQuestionnairePage.test.tsx` | `/questionnaires/new` deploy form |
| `QuestionnairesPage.test.tsx` | `/questionnaires` list page |
| `RawResponsesTable.test.tsx` | RawResponsesTable component |
| `ResultsPage.test.tsx` | `/questionnaires/:id/results` metrics page |
| `ShareLinksPage.test.tsx` | `/questionnaire-types/share` shareable URLs |
| `TakePage.test.tsx` | `/take/:shareToken` respondent view |
| `api.batteries.test.ts` | `api/batteryTypes.ts` and `api/batteries.ts` functions |
| `useBatteries.test.tsx` | `useBatteryTypes` and `useBatteries` hooks |
| `BatteryTypesPage.test.tsx` | `/battery-types` list page |
| `BatteriesPage.test.tsx` | `/batteries` list page |
| `NewBatteryPage.test.tsx` | `/battery-types/new` and `/batteries/new` pages |
| `TakeBatteryPage.test.tsx` | `/take-battery/$shareToken` respondent view |
| `api.questionnaires.test.ts` | `api/questionnaires.ts` functions |
| `home.test.tsx` | root redirect |
| `useQuestionnaires.test.tsx` | `useQuestionnaireTypes` hooks (note: file name is a misnomer) |
| `useQuestionnairesHooks.test.tsx` | `useQuestionnaires` instance hooks incl. `useUpdateQuestionnaire`, `useSubmitAnswers` |
| `utils.test.ts` | `cn()`, `buildShareUrl()` utilities |

---

## Agent Customization — Auto-Create Policy

**Always create or update customization files as part of the task. Never only suggest them.**

When any of the triggers below apply, create the file immediately alongside the code changes.

### When to create / update each type

| Trigger | File type | Location |
|---------|-----------|----------|
| A new library, framework, or package is integrated | `.instructions.md` | `.github/instructions/<topic>.instructions.md` |
| A repeatable multi-step workflow is introduced (new resource, new route, new component pattern) | `.prompt.md` | `.github/prompts/<task>.prompt.md` |
| A convention is discovered that differs from common practice | Add a rule to the relevant `.instructions.md` | — |
| An existing `applyTo` glob doesn't cover new file paths being created | Update `applyTo` in the relevant `.instructions.md` | — |
| A set of steps would benefit from agent isolation or tool restriction | `.agent.md` | `.github/agents/<name>.agent.md` |
| `AGENTS.md` is missing context an agent would need to be productive | Update `AGENTS.md` | root |

### Rules

- **Do it, don't mention it.** Create or edit the file in the same response as the code. Do not end a response with "you could create a prompt for this".
- **Link, don't duplicate.** Reference existing docs with Markdown links rather than copying their content into the new file.
- **Minimal and actionable.** Every line in a customization file must guide concrete behaviour. Remove vague or obvious content.
- **Keep `applyTo` tight.** Use specific globs (e.g. `src/hooks/**`, `src/routes/take/**`). Avoid `**` unless the instruction genuinely applies everywhere.
- **Prompts include a verification step.** Every `.prompt.md` that scaffolds code must end with a step that runs `pnpm build` (or `pnpm test`) and fixes any errors.

### Existing customization files

| File | Covers |
|------|--------|
| [`AGENTS.md`](AGENTS.md) | Project-wide conventions, architecture, commands |
| [`.github/instructions/surveyjs.instructions.md`](.github/instructions/surveyjs.instructions.md) | SurveyJS component patterns (Renderer, Dashboard, PDF) |
| [`.github/instructions/survey-json.instructions.md`](.github/instructions/survey-json.instructions.md) | Survey definition JSON, response data shapes, calculated values, conditional logic, DB column mapping |
| [`.github/instructions/ui-primitives.instructions.md`](.github/instructions/ui-primitives.instructions.md) | CVA variants, Radix `asChild`, `cn()`, Tailwind v4 theming |
| [`.github/prompts/add-route.prompt.md`](.github/prompts/add-route.prompt.md) | Scaffold a single TanStack Router route + test |
| [`.github/prompts/add-query-hook.prompt.md`](.github/prompts/add-query-hook.prompt.md) | Scaffold a React Query hook + Axios API file |
| [`.github/prompts/implement-questionnaire-routes.prompt.md`](.github/prompts/implement-questionnaire-routes.prompt.md) | Full questionnaire build→share→respond→results workflow |
