# Form Builder — Agent Instructions

Two Angular 22 apps (`Frontend/`) for building, sharing and scoring forms with **SurveyJS**, on an ASP.NET Core API (`Backend/`): the Forms app (`Frontend/forms/src/`, at `/`) and the auth app (`Frontend/auth/`, under `/auth/`: sign in, register, forgot and reset password), with shared code in `Frontend/shared/` (issue #28). A MAUI mobile app (`Mobile/`, issue #29) is a client portal on the same APIs: sign in, and complete forms and batteries. Project history is in the closed `plan` issues (`gh issue list --label plan --state closed`) and the milestone "Backend: Django to .NET". See [Docs/SurveyJS/](Docs/SurveyJS/README.md) for the SurveyJS packages.

---

## Commands

Run everything through `just`. The frontend recipes call `nvm use` (Node 24 from `Frontend/.nvmrc`) and `corepack pnpm` (pnpm 10.33.2, pinned in both `package.json` files). Node 24 has no global `pnpm`, and a newer pnpm rejects the lockfile under its release-age policy.

```bash
just install        # pnpm install for the workspace
just dev            # Postgres and RabbitMQ (docker compose) + EF migrations + AuthApi on :8100 and FormApi on :8000 (dotnet watch) + Angular: Forms on :4200, auth on :4201
just fe-dev         # both Angular dev servers; open :4200, which proxies /auth to :4201, /api/auth to :8100 and the rest of /api to :8000 (proxy.conf.json)
just build          # ng build of both apps, to dist/forms and dist/auth (checks templates strictly)
just lint           # ng lint
just lint-fix       # ng lint --fix
just format         # Prettier on forms/src/, auth/src/, shared/ and e2e/
just test           # Forms unit tests, shared/ included (Vitest through ng test), under the shared test lock
just test-auth      # auth app unit tests, under the lock
just coverage       # unit tests in three batches (two Forms, one auth) + merged TypeScript line coverage table (99.7% at last run)
just test-e2e       # Playwright, under the lock; needs both APIs (:8100 and :8000)
just fe <script> [args]   # any pnpm script in Frontend/, arguments passed quoted
```

To add a dependency: `just fe add <pkg>` (or `just fe add -D <pkg>`).

### Backend

`Backend/` holds two ASP.NET Core 10 + EF Core 10 APIs on PostgreSQL (issue #23): `src/FormBuilder.AuthApi` (:8100, everything under `/api/auth`) and `src/FormBuilder.FormApi` (:8000, the rest), with shared code in `src/FormBuilder.Common`. They replaced a Django backend (milestone "Backend: Django to .NET"). Issue #11 renamed "questionnaire" to "form" across the stack, and issue #12 replaced the DRF compatibility layer with .NET conventions. See [Backend/README.md](Backend/README.md).

```bash
just net-dev        # AuthApi on :8100 and FormApi on :8000, without RabbitMQ
just net-dev-second # second FormApi on :8001 next to `just dev`, to see signals cross RabbitMQ
just mq-up          # RabbitMQ; management page on :15672. just mq-down stops it
just mq-report      # queue depths, dead letters and unpublished outbox rows per tenant (target: 0 dead, 0 unpublished)
just net-migrate    # EF migrations: the auth database, the catalog, then every tenant; stops while the users are only in the catalog
just net-migration tenant Name   # add an EF migration; contexts: auth, registry (the catalog), tenant
just net-create-user email [colleague]  # create a user (asks for the password), in the tenant of the colleague if given; needed when registration is off
just net-secret SMTP_URL smtp://host:1025   # setting of this machine in .NET user secrets, never in a tracked file; here: send emails to Mailpit
just net-test       # xUnit + Testcontainers Postgres and RabbitMQ, under the shared test lock
just register-bench # p50 and p95 from a registration to the first form type, with a database per tenant (throwaway databases)
just net-tenant-backup <tenant>   # one tenant to Backend/backups/ (holds answers: never commit it); just net-tenant-restore <tenant> <file>
just net-tenant-backup-check      # backup and restore on throwaway tenants
just connection-bench [tenants]   # database connections of two instances with every tenant in use
just net-coverage   # the tests plus a per-file line coverage table (98.9% at last run)
just api-types      # regenerate Backend/openapi/FormBuilder.{FormApi,AuthApi}.json, the web types (schema.d.ts, auth-schema.d.ts) and the mobile API clients
just api-types-check  # fail if the types of the web or mobile app differ from the committed documents (also the api-types workflow)
just sync-bench     # p50 and p95 of a change until another client has loaded it, on one API and across two (throwaway database)
just list-bench     # p50, p95 and size of the list endpoints on 10,000 forms (throwaway database)
just events-report  # event log reliability per tenant and in total: mismatch and gap rates, latest problem forms, unsigned events
just audit-report   # change history (command_log) rows and bytes per tenant, per kind (owner, visitor, respondent) and per command, and the largest rows
```

- EF SQL logging (`Microsoft.EntityFrameworkCore.Database.Command`) is at `Warning` in `appsettings*.json`. Set it to `Information` to see the SQL. Development logs are single-line with a timestamp.
- `just dev` frees ports 8000, 8100 and 4200 when it exits. Do not run it while other agents use servers on those ports.
- `Backend/docker-compose.yml` holds Postgres, an opt-in `rabbitmq` service (`--profile mq`) and an opt-in `api` service (`--profile api`, built from `Backend/Dockerfile`). The compose project name `backend` comes from the folder name and owns the dev DB volume, so do not move the file.
- API conventions (controller actions, problem+json errors, typed requests checked by `[ApiController]`, `TypedResults`, OpenAPI at `/openapi/v1.json`, `TimeProvider`, snake case names) are in [Backend/README.md](Backend/README.md#api-conventions). The Angular apps and the mobile app are the clients: change the API, run `just api-types` (it writes the types of the web and the mobile app), then change the Angular service and spec, the mobile view model if the app uses the endpoint, and the e2e seeds in the same step. See [openapi-types.instructions.md](.github/instructions/openapi-types.instructions.md).
- API routes have no trailing slash (DRF needed one; ASP.NET routing does not). Write URLs without it in services, specs and e2e seeds.
- Write a rename migration as SQL renames (EF would drop and rebuild keys). `SchemaTests` fails if the names in a new database drift from the models.
- Use "form", never "questionnaire", in new code, routes, tables and UI text. Only the local database credentials keep the old word (a new name would not work with an existing Docker volume).
- The API's endpoints are controller actions (issue #25), and their writes go through commands (below); add one with [add-endpoint.prompt.md](.github/prompts/add-endpoint.prompt.md).

### Mobile

`Mobile/` holds the MAUI 11 app (issue #29). `Mobile/global.json` selects the SDK of the mobile workloads and the root `global.json` the one of the backend (which targets .NET 10), so run every mobile command from `Mobile/` (the recipes do). Details, the emulator in an LXC container or on another machine over an SSH tunnel, and scrcpy: [Docs/mobile.md](Docs/mobile.md).

```bash
just mobile-setup      # .NET 11 SDK, maui-android, OpenJDK 21, Android SDK, emulator (no sudo, safe to run again)
just mobile-build      # survey bundle (ng build embed) + debug Android build
just mobile-test       # Core xUnit tests + survey bundle specs, under the test lock
just mobile-test-live  # Core tests against own AuthApi :8110 and FormApi :8010
just mobile-coverage   # Core line coverage table (96.1% at last run, target 90%)
just mobile-api        # regenerate the Kiota clients; just mobile-api-check fails on drift
just mobile-emulator   # headless emulator (needs /dev/kvm; without it, use an emulator on another machine over SSH); just mobile-run installs and starts the app
just mobile-check      # the app on the emulator: form list, APIs, live stream, survey, share links, sign-in screen, background and return, batteries (needs just dev; --only batteries for that part)
just mobile-release <server>   # signed release package (https server only); just mobile-signing-key makes the key, outside the repository
just mobile-appium     # Appium tests of the installed app: every question type, file, signature, keyboard, jump back, live updates, sign-up to sign-out, private forms, names and sizes of controls, large text, landscape (needs just dev); the sign-up test leaves one account behind per run
just mobile-measure    # cold start and open times of a release build on the connected phone, step by step (android-x64 for an emulator; needs just dev)
```

- iOS builds only on macOS: the CI job `ios` (`mobile.yml`) builds it and runs `Mobile/tests/ios/` on a simulator. The CI job `release` makes the signed Android package once its secrets are set ([Docs/mobile.md](Docs/mobile.md#release-packages)).
- Run `just mobile-check` before `just mobile-appium`: it installs a package that starts on its own. The package of `just mobile-build` leaves the assemblies out and crashes after a plain `adb install`.
- The release build (`just mobile-release <server>`) runs with `-m:1`: the trimmer was OOM-killed (exit 137) beside other work.
- The generated clients in `Mobile/src/FormBuilder.Mobile.Core/Api/` are never edited by hand. A new endpoint for the app goes in the path list of `Mobile/scripts/api.sh`.

> **Repo layout**: the root `package.json` and `pnpm-workspace.yaml` delegate to the single `Frontend` package. `pnpm-workspace.yaml` also registers the `survey-angular-ui` patch.

---

## Architecture

Overview diagram (frontend, API routes, DB schema, event log flow): [Docs/architecture.svg](Docs/architecture.svg). The app shows the same file at `/architecture`. Update it when you add a route, endpoint, table or column. Patterns and packages compared with a larger .NET + Angular stack, and what to borrow: [Docs/design-patterns-and-packages.md](Docs/design-patterns-and-packages.md). This repo is public, so keep employer-internal names and links out of it.

| Concern | Tool | Key file |
|---------|------|----------|
| Routing | Angular Router, lazy `loadComponent` per page. `AppShell` (header, sidebar, footer) is a layout route (path `''` with a component, so URLs keep no prefix); `/` redirects before it, because a layout route would match it empty. `App` holds only `<router-outlet />` (issue #27) | `Frontend/forms/src/app/app.routes.ts`, `Frontend/forms/src/app/layouts/` |
| Two apps | Issue #28. The auth app (`Frontend/auth/`, project `auth`, `baseHref` `/auth/`, dev server :4201) holds `AuthLayout` and the four sign-in pages; the Forms app (`Frontend/forms/src/`, project `forms`) the rest. Both on one origin, so the cookies need nothing. Crossing is a page load: `FullPageNavigation.assign`. In Forms, `/login`, `/register`, `/forgot-password` and `/reset-password` run `leaveForAuthApp`, which loads `/auth` + the same path and query, so `authGuard`, `apiInterceptor`, Sign out and old links all reach the auth app. After sign-in the auth app loads `safeReturnUrl(returnUrl)` (a Forms path, never `/auth/...`). Shared code is `@shared/*` (`Frontend/shared/`). ESLint keeps the boundary: `auth/` and `shared/` never import `@/`, `forms/` never imports `auth/`. The Forms dev server proxies `/auth` to :4201 | `Frontend/auth/src/app/`, `Frontend/shared/lib/sign-in.ts`, `Frontend/forms/src/app/lib/auth-guard.ts`, `Frontend/forms/proxy.conf.json`, `Frontend/eslint.config.js` |
| Route params | Signal inputs via `withComponentInputBinding()` | `Frontend/forms/src/app/app.config.ts` |
| Reads | `rxResource` over a service | `Frontend/forms/src/app/pages/**` |
| Lists | `pagedList(fetch, sorts, typeParam?, filters?)`: one page at a time, with page, order, search and filters in the URL (`filters` adds the filters of one list, as on `/history`). `LIST_CONTROLS` (`app-list-controls`, `app-pager`, `app-no-matches`, `app-list-error`) draw them. API contract: [Backend/README.md](Backend/README.md#lists) | `Frontend/forms/src/app/lib/paged-list.ts`, `Frontend/forms/src/app/ui/list-controls.ts` |
| Writes | `mutation(fn)`, then `.reload()` | `Frontend/shared/lib/mutation.ts` |
| API writes | Issue #24. Every FormApi write is a command and a handler. The endpoint calls `CommandDispatcher.Send`, then maps the `CommandResult` into its own `Results<...>` union with `CommandHttp` (OpenAPI reads the union). An endpoint never writes (`EndpointWriteTests`), and reads stay in the endpoints. A handler needs no registration: `CommandModule` finds it by scanning. `CommandLogging` records `formbuilder.command.duration` ([commands.instructions.md](.github/instructions/commands.instructions.md), [Backend/README.md](Backend/README.md#write-commands)) | `Backend/src/FormBuilder.FormApi/Commands/`, `Backend/src/FormBuilder.FormApi/Api/CommandHttp.cs` |
| Dependency injection | Issue #30. Autofac in both APIs, installed by `UseAutofac` with the modules of the API (`CommandModule`, `DataModule`, `LiveModule`; `AuthModule`). Framework registrations and hosted services stay in `IServiceCollection`. In Development a scoped service resolved from the root scope throws ([dependency-injection.instructions.md](.github/instructions/dependency-injection.instructions.md), [Backend/README.md](Backend/README.md#dependency-injection)) | `Backend/src/FormBuilder.Common/Containers.cs` |
| Change history | Issue #26. The behaviour `CommandAudit` runs every audited command (`IAuditedCommand`: owner edits, and visitor creates and renames with `visitor_id`) in a transaction; `AuditInterceptor` collects its tracked changes, and on `Done` one `command_log` row per changed row is written before the commit. Values of small fields only: `formJson` as sizes, answers and metrics by name. Issue #31: every command writes a row (`CommandLogTests`); `AppendRespondentCommands` and `SubmitForm` (`ISelfLoggedCommand`) write theirs in their own SQL statement, the respondent rows with `seq` and the payload. `GET /api/command-log` (paged, filters `entity`, `entityId`, `userId`, `kind` = `owner` by default, `visitor` or `respondent`; never a payload or a raw visitor id), page `/history` (Who filter; respondent rows counted per send with a Replay link), with emails from `GET /api/auth/tenant` (`users: [{ id, email }]`). "History" in the builder and the battery type editor opens it for that row ([Backend/README.md](Backend/README.md#change-history)) | `Backend/src/FormBuilder.FormApi/Commands/Dispatch/CommandAudit.cs`, `Backend/src/FormBuilder.FormApi/Api/Controllers/CommandLogController.cs`, `Frontend/forms/src/app/pages/history/history.page.ts`, `Frontend/forms/src/app/lib/command-log.ts` |
| Forms | Signal Forms (`form()`, `[formRoot]`, `[formField]`) on pages; template references in the builder | `Frontend/forms/src/app/pages/**/new.page.ts` |
| HTTP | `HttpClient` + `apiInterceptor` (error mapping; a 401 `/problems/session-expired` renews the access token once and sends the request again; any other 401 while signed in goes to `/login`). The auth app uses `problemInterceptor` (error mapping only). Both map errors with `asError` | `Frontend/forms/src/app/api/http.ts`, `Frontend/shared/api/http.ts` |
| Styling | Tailwind CSS v4, CVA variants on attribute directives. The theme is `shared/styles/theme.css`; each app's `styles.css` imports Tailwind, then the theme (the auth app scans only its own and shared sources) | `Frontend/shared/styles/theme.css`, `Frontend/shared/ui/`, `Frontend/forms/src/app/ui/` |
| Types | Generated from the OpenAPI documents of the two APIs (`openapi-typescript`); `types/index.ts` holds aliases only | `Frontend/forms/src/app/api/schema.d.ts` (FormApi), `Frontend/shared/api/auth-schema.d.ts` (AuthApi), `Frontend/forms/src/app/types/index.ts` |
| Builder | `TypeEditor`: visual or raw JSON mode, live preview, theme, rename | `Frontend/forms/src/app/builder/` |
| JSON patch helpers | Pure functions | `Frontend/forms/src/app/lib/survey-patch.ts` |
| Survey renderer | `survey-angular-ui` (patched) | `Frontend/forms/src/app/survey/survey-renderer.ts` |
| Metrics | Pure functions over `calculatedValues` | `Frontend/forms/src/app/lib/metrics.ts` |
| Results | Metric cards | `Frontend/forms/src/app/pages/forms/results.page.ts` |
| PDF export | Server side | `GET /api/forms/:id/pdf` |
| Event log | `RecordedSurvey` records each interaction, shows the history panel and resumes; `fold` replays a log to answers | `Frontend/forms/src/app/survey/recorded-survey.ts`, `Frontend/forms/src/app/lib/respondent-commands.ts` |
| Live updates | The API signals an open form over SSE (across instances through RabbitMQ when `RABBITMQ_URL` is set; otherwise in memory) that its log changed; the page then loads `commands?after=`. Commit first, then `IFormSignals.Publish`; never put answers in a signal ([live-updates.instructions.md](.github/instructions/live-updates.instructions.md)). The page also loads every 30 s, and closes the stream while hidden ([Backend/README.md](Backend/README.md#live-updates)) | `Frontend/forms/src/app/lib/form-stream.ts`, `sync` in `Frontend/forms/src/app/survey/recorded-survey.ts`, `Backend/src/FormBuilder.FormApi/Live/`, `Backend/src/FormBuilder.FormApi/Api/Controllers/RespondentCommandsController.cs` |
| Owner email | With `RABBITMQ_URL`, a submit writes an `outbox_messages` row in its own SQL statement. `OutboxDispatcher` publishes it (woken for that tenant; a sweep over all tenants every 60 s finds the rest), and `OwnerEmailWorker` (auth side) emails every user of the tenant what the message says, a subject, a text and a link, once per message (`processed_messages`). Commit, then publish; never put answers in a message or an email ([messaging.instructions.md](.github/instructions/messaging.instructions.md), [Backend/README.md](Backend/README.md#owner-email)) | `Backend/src/FormBuilder.FormApi/Messaging/` |
| RabbitMQ page | `GET /api/broker` reads the management API of RabbitMQ on the server; the browser never gets the login. Access comes from the permission `broker.read` in the session, given by `Broker:Admins` (`*` in Development, nobody by default), not from `OwnedBy`. `brokerDiagram` places publishers, exchanges, queues and consumers; the tables below hold the same data ([Backend/README.md](Backend/README.md#rabbitmq-page)) | `Frontend/forms/src/app/pages/broker/`, `Frontend/forms/src/app/lib/broker-diagram.ts`, `Backend/src/FormBuilder.FormApi/Messaging/BrokerInfo.cs` |
| Replay | Read-only renderer driven by the folded log, with playback controls | `Frontend/forms/src/app/pages/forms/replay.page.ts` |
| Activity | Recent events grouped by form, newest form first (`GET /api/forms/activity?limit=`, last 10 events per form, ordered by server time). Each card is a horizontal timeline, oldest left; `flex-row-reverse` keeps the newest in view with no script. Gaps from `shortDuration`, event text from `describeCommand` (shared with the history panel) | `Frontend/forms/src/app/pages/activity/activity.page.ts`, `Backend/src/FormBuilder.FormApi/Api/Controllers/FormActivityController.cs` |
| Auth | ASP.NET Core Identity. Two HttpOnly cookies: `session` (path `/api/auth`, 14 days) and `access`, a 5-minute ES256 JWT that the form side checks with the public key (issue #23, [Access tokens](Backend/README.md#access-tokens)). `AuthService.user()` is the session, loaded with `POST /api/auth/token` before the first navigation and renewed a minute before expiry while the page is visible; `authGuard` on owner routes; owner rows scoped by `OwnedBy(user)` ([auth.instructions.md](.github/instructions/auth.instructions.md), [Backend/README.md](Backend/README.md#authentication)) | `Frontend/shared/api/auth.service.ts`, `Frontend/forms/src/app/lib/auth-guard.ts`, `Backend/src/FormBuilder.FormApi/Auth/`, `Backend/src/FormBuilder.FormApi/Api/AccessTokenAuth.cs`, `Backend/src/FormBuilder.FormApi/Api/Ownership.cs` |
| Public pages | Each tenant has one, under `/o/:tenant/` (API: `/api/tenants/{tenant}/`). The tenant in the URL says where to look and gives no rights. `CurrentTenant` holds the tenant of the request, set once by the middleware from the URL or else the session. Owner endpoints never have a tenant in the URL. Without a session, `/forms` and `/batteries` list the public rows of all tenants (`/api/public/*`, `EveryTenant` in `PublicListsController.cs`), each with its `tenantId`. Never return the name of a tenant from a public endpoint ([Backend/README.md](Backend/README.md#public-pages)) | `Backend/src/FormBuilder.FormApi/Data/CurrentTenant.cs`, `Backend/src/FormBuilder.FormApi/Api/TenantRoutes.cs`, `Frontend/forms/src/app/api/public.service.ts` |
| Tenants | A tenant (an "organisation" in the UI) has many users and owns the form types and battery types. Its users all have the same rights. "Owner" in code and docs means the tenant. The tenant id is a claim in the cookie (`user.TenantId()`); nothing belongs to one user. Name and users are on `/account` ([Backend/README.md](Backend/README.md#tenants)) | `Backend/src/FormBuilder.FormApi/Api/Ownership.cs`, `Backend/src/FormBuilder.FormApi/Auth/TenantClaims.cs`, `Frontend/forms/src/app/pages/account/organisation-section.ts` |
| AuthApi and FormApi | Two programs (issue #23). AuthApi: accounts, organisations, permissions, signing keys, emails; URLs under `/api/auth/`. FormApi: the rest; it has no Identity package and reads the public keys from `AUTH_URL`. A proxy sends `/api/auth` to AuthApi first, then `/api` to FormApi (`Frontend/forms/proxy.conf.json`). Shared code is in `FormBuilder.Common`. `BoundaryTests` checks the project references. A new endpoint about accounts or addresses goes to AuthApi, every other one to FormApi ([Backend/README.md](Backend/README.md#two-apis)) | `Backend/src/FormBuilder.AuthApi/`, `Backend/src/FormBuilder.FormApi/Api/AccessTokenAuth.cs`, `Backend/src/FormBuilder.Common/` |
| A database per tenant | Issue #22. The auth database (`form_builder_auth`, `AuthDbContext`) holds the users and the names of the tenants; the catalog (`form_builder_catalog`, `RegistryDbContext`) lists the tenant databases; `TenantDbContext` connects to `tenant_<id>` of `CurrentTenant`. The first signed-in request that needs the tenant database adds the tenant to the catalog (`TenantProvisioner.RegisterAsync`). Outside a request, use `scopes.CreateTenantScope(id)`, and `scope.GetBackgroundDb()` for work that visits many tenants. `TenantProvisioner` creates the database of a new tenant; until then, handlers that take a `TenantDbContext` answer 503 and `apiInterceptor` sends the request again. Never call `MigrateAsync` in a request ([Backend/README.md](Backend/README.md#a-database-per-tenant)) | `Backend/src/FormBuilder.FormApi/Data/TenantProvisioner.cs`, `Backend/src/FormBuilder.FormApi/Data/Database.cs`, `OrganisationSetup` in `Frontend/forms/src/app/api/http.ts` |
| Visitor access | `form_types.is_public` (default true; chosen on `/form-types/new`, switched in the builder or with the toggle in the form type list). Private: only the users of the tenant create or open its forms, also with a share token; everyone else gets 404. A battery is private when one of its form types is. Start every share-token endpoint from `ReachableIn(tenant.Id, user)`: a token works only under the URL of its own tenant. Public: anyone can open every form and change its answers until it is submitted; several visitors share one form. The public list returns the share token of each unsubmitted form, so a token is not a secret: an endpoint that takes one must not return submitted answers to anyone but the owner ([Backend/README.md](Backend/README.md#visitor-access)) | `Backend/src/FormBuilder.FormApi/Api/Controllers/FormsController.cs`, `FormDto.ForVisitor` in `Backend/src/FormBuilder.FormApi/Api/Dtos.cs` |
| Form and battery lists | One page component each, for the owner (`/forms`, `/batteries` with a session), for a visitor (the same URLs without one) and for the public page (`/o/:tenant/forms`, `/o/:tenant/batteries`). Both get the same layout (type list with counts, columns, controls); `visitor()` (a `tenant` input, or no session) decides the rows and the row actions. Give a new column or control to all. The public lists return `ForVisitor` rows to everyone, also to the tenant's own users: it blanks answers, metrics, questions and the share tokens of submitted forms and of batteries. Never return the full DTO there | `Frontend/forms/src/app/pages/forms/list.page.ts`, `Frontend/forms/src/app/pages/batteries/list.page.ts`, `Backend/src/FormBuilder.FormApi/Api/Dtos.cs` |
| Mobile app | Issue #29. MAUI 11 shell and XAML pages over `FormBuilder.Mobile.Core` (a plain `net11.0` library: view models, `CookieJar`, Kiota clients, `FormSignals`; the lists in `Lists/` follow the web's texts, statuses and orders), tested on Linux without a device. Share links (pasted on the Open link tab, or `formbuilder://` from the phone) are read by `ShareLinkText` and opened by `OpenLinkViewModel`. A battery opens only from its link (the public list has no tokens): `TakeBatteryPage` and `BatteryViewModel` show one form at a time in one web view, and `SurveyBridge.Open` moves to the next. `SurveyBridge.Prefetch` sends the page's first requests while the web view starts. Sign-in uses the browser's cookies in one `CookieContainer`, saved in `SecureStorage`; the API's ban on bearer tokens stays. `UserSession` and `SessionHandler` do what `AuthService` and `apiInterceptor` do on the web (renew once, send again, wait while an organisation is set up): change them together. Signed in, the lists show the own organisation's rows, private ones included, or those of all organisations. A form that is "not found" for a visitor offers to sign in and loads again after it ([Docs/mobile.md](Docs/mobile.md)). Surveys render in a `HybridWebView` from `Frontend/embed/`, the third Angular project, which reuses the Forms app's survey components and never holds a cookie: its requests, stream, beacon and page lifecycle go through `SurveyBridge` in .NET as raw messages (`BridgeBackend`, `SURVEY_TRANSPORT`), which passes only the share-token endpoints of the opened form ([Docs/mobile.md](Docs/mobile.md#the-survey-bridge)) | `Mobile/`, `Frontend/embed/`, [Docs/mobile.md](Docs/mobile.md) |
| Brand assets | SVG logo, wordmark and favicon ([brand guide](Docs/GUIDE_BRAND_DESIGN.md#logo)); the PDF embeds a copy of the mark | `Frontend/public/*.svg`, `Backend/src/FormBuilder.FormApi/Pdf/logo-mark.svg` |
| Visitor writes | On the public page anyone creates forms and batteries of the tenant's public types, and `PATCH .../by-token/:token` renames them. These rows are `created_by_visitor`, also when a user of the tenant made them there: renaming needs it, and their answers are never prior answers. `POST /api/forms` and `POST /api/batteries` are for the owner and take only own types. `CreatedInstances` keeps the share tokens in `localStorage`; the public lists show Rename, and for batteries Open, only for those rows. No delete, no type writes ([Backend/README.md](Backend/README.md#visitor-writes)) | `Frontend/forms/src/app/lib/created-instances.ts`, `Frontend/forms/src/app/pages/instances/` |

Services in `Frontend/forms/src/app/api/` (and `AuthService` in `Frontend/shared/api/`, used by both apps): `AuthService` (`/auth`: `token` through `load` and `renew`, `login`, `register`, `logout`, `config`, password reset, `manage/info`), `FormTypesService` (`/form-types`, `options` for a dropdown with every own type), `FormsService` (`/forms`, `counts` per type, the event log at `:id/events`, and `activity` for the activity page), `BatteryTypesService` (`/battery-types`, `options`), `BatteriesService` (`/batteries`; create takes `{ batteryTypeId, name }`), `PublicService` (`/tenants/:tenant`, or `/public` for the lists of all organisations: everything that works without an account. Lists, counts, options, create, and with a `ShareLink` `{ tenant, token }` the form or battery, rename, `prior-answers`, `submit` and the event log), `BrokerService` (`/broker`), `CommandLogService` (`/command-log`), `TenantService` (`/auth/tenant`: `get`, `rename`; its `users` are `{ id, email }`). A service method never mixes the two: owner calls need a session, public calls name the tenant. Every `list(query)` returns one `Paged<T>` of at most 100 rows; a dropdown that needs all types uses `options()`.

---

## Feature Overview

Each owner has an account (email and password) and belongs to one tenant. The users of a tenant share its form types, forms, battery types and batteries, and see no other tenant's. Two-level model: `FormType` (the SurveyJS definition) and `Form` (a deployed instance with a share token and answers). A `BatteryType` is an ordered list of form types; a `Battery` deploys one form per type.

```
1. Builder     /form-types/:id/json
               visual or JSON editing of formJson, PATCH on Save or Ctrl+S

   Visitor     /o/:tenant/forms -> Open -> /o/:tenant/take/:token
               no account; the link comes from the organisation (account page), or /forms lists those of every organisation
               any form of a public type until it is submitted, shared with other visitors
               /o/:tenant/forms/new, /o/:tenant/batteries/new: create from a public type,
               then Rename from the list (same browser, until submitted)

2. Respondent  /o/:tenant/take/:token, /o/:tenant/take-battery/:token   (public: the share token, no account)
               RecordedSurvey (history panel, jump back, resume) -> SurveyRenderer
               events batched to POST /tenants/:tenant/forms/by-token/:token/events 300 ms after a change
               -> evaluateMetrics -> PATCH .../by-token/:token/submit

3. Owner       /forms/:id/results
               metric cards from stored or live metrics, PDF from the backend
               /forms/:id/replay: step or play through the recorded events
```

### Event log

Every respondent interaction is a respondent command (`StartForm`, `ChangeAnswer`, `ChangePage`, `JumpTo`, `CompleteForm`, `OpenForm`, `CloseForm`), one row of `command_log` (issue #31 merged the old `form_events` table into it). `answers` stays the source of truth; the log is for history, resume and replay. Payloads and fold rules: [survey-json.instructions.md](.github/instructions/survey-json.instructions.md#form-event-log). Endpoints, limits and the submit check: [Backend/README.md](Backend/README.md#form-event-log).

- Read the respondent log through `db.RespondentLog` (the rows with a `seq`). The form's `CreateForm` and `SubmitForm` rows have no `seq` and are not part of it ([Backend/README.md](Backend/README.md#server-events)). The wire uses the same names (`{ seq, command, at, payload }`, `.../commands` routes, `RespondentCommandDto`). The old `.../events` routes answer 410, so a page loaded before issue #31 Phase 3 reloads.
- `fold` exists in TypeScript and C#. Both run `testdata/respondent-commands.json`. Change them together; [add-respondent-command.prompt.md](.github/prompts/add-respondent-command.prompt.md) lists every file.
- The invariant is `fold(log).at(-1).data == answers`. The submit sets `forms.events_match` and `forms.event_gaps`; `just events-report` prints the rates (target 0%).
- Every visitor and respondent row stores `visitor_id`, a random id per browser from the `visitor` cookie (`Backend/src/FormBuilder.FormApi/Data/VisitorIdentity.cs`). Every new visitor or respondent write to `command_log` must set it. It is a column, not payload, so the folds ignore it. The API never returns the raw id: the owner gets a short code in `visitor` (replay, activity and history pages), a respondent gets a different code per form, and `mine` marks the events of the own browser. It grants no access and does not identify a person ([Backend/README.md](Backend/README.md#visitor-signature)).
- A page where a visitor starts, creates or answers a form shows `app-recording-notice` (`ui/recording-notice.ts`). `RecordedSurvey` includes it.
- The log is append-only. A click on an older row only shows that point (`RecordedSurvey.viewing`, banner `history-viewing`) and logs nothing. The first answer change, or a complete, from there appends `JumpTo`, then the `derived` expression recomputes from the restore, then `ChangePage` if the respondent moved page while looking. The newest row or "Back to latest" returns without logging.
- A jump is animated: `RecordedSurvey.travelTo` restores each answer or page change on the graph path (`historyPath` in `lib/history-graph.ts`: back to where the branches meet, then forward) for up to 1 s, with banner `history-travel` and the survey `inert`. Then it lands as above. A click mid-way starts from the frame on screen. With reduced motion, or without `matchMedia` (jsdom), it lands at once, so unit specs stay synchronous; specs that test the frames stub `matchMedia` and use fake timers.
- `EditHistoryPanel` draws the log as a `git log --graph`, newest first (layout: `historyGraph` in `lib/history-graph.ts`). A `JumpTo` event's parent is its target. The current timeline (lane 0, the path to the latest answers) is the rightmost line, and each of its events is a `history-row` with text. What a jump left behind is a past timeline: dashed lines to the left with text-free `history-point` dots (`data-overwritten`, `title` and `sr-only` text name them). A past point sits one full row above its parent and may overlap later rows. A branch taller than the rows above its fork extends past the top of the current timeline (`padding-top` on the list, not a row margin, which would collapse and misalign the SVG), and branches that would overlap get separate lanes. `JumpTo` and `derived` events get no row or point. The one being shown is disabled. The banner names the viewed point.
- `CommandBuffer` (`lib/command-buffer.ts`) sends batches of at most 500, keeps a failed batch for the next flush, and beacons on page hide. The POST is idempotent on `(entity_id, seq)`. Several people can fill in one form at the same time: a 409 means someone else stored that `seq`. `mergeCommands` (`lib/merge-commands.ts`) then puts the new stored events (`GET .../commands?after=seq`) before the unsent ones, and they are sent again. `lib/history-users.ts` names the users in the history panel.

Respondent URLs come from `ShareLinks` (`lib/share-links.ts`): `form(token)` gives `<origin>/o/<tenant>/take/<token>`, `battery(token)` gives `.../take-battery/<token>`, and `publicPage()` gives `.../forms`, all for the tenant of the session.

---

## Route Structure

Every route except `forms`, `forms/new`, `batteries`, `batteries/new`, `o/:tenant/*`, `take/*`, `take-battery/*`, `login`, `register`, `forgot-password`, `reset-password` and Not Found has `canActivate: [authGuard]`: signed out goes to `/login?returnUrl=...`, which loads `/auth/login?returnUrl=...`. The sign-in pages are the auth app, under `/auth/` (`login`, `register`, `forgot-password`, `reset-password`; `/auth` and unknown paths go to `login`). It renders them in `AuthLayout`: logo, a Browse public forms link and the page card, no sidebar. Each page links to the next step and back, and passes `?returnUrl=` on. There, `login` and `register` have `guestGuard` (signed in loads `/form-types`). Every Forms page renders in `AppShell`. The page links are in its sidebar (`links` in `layouts/app-shell.ts`; a drawer below `lg`); the header holds only the logo, the email and Sign out. Signed out, the sidebar shows Forms, Batteries (on a public page, those of that organisation), Create account (when registration is on) and Sign in; take pages have no sidebar for a visitor. A full-bleed element must subtract `var(--sidebar-width, 0px)` from `100vw`. Sign out goes to `/login`.

The four list pages (`form-types`, `forms`, `battery-types`, `batteries`) take `?page=&sort=&search=`, plus `status=` on forms and batteries and `type=` on `forms`. The public lists take the same parameters. Invalid values read as the default.

```
''                              -> redirect to /form-types, or /forms signed out
browse/*, instances/*  -> redirect to /forms, /batteries, /forms/new or /batteries/new (old links; the query is kept)
login, register, forgot-password, reset-password   -> /auth/<same path and query> (a page load into the auth app)
/auth/login            auth app: sign in (?returnUrl=, a Forms path only); "Create one" only when registration is on
/auth/register         auth app: create an account, then sign in; says so when registration is off
/auth/forgot-password  auth app: email a reset code (public)
/auth/reset-password   auth app: ?email=, code and new password (public)
account                email, confirmation status (resend), organisation (name, rename, users), change password
form-types             list (Public/Private toggle, Edit, Share, Delete)
form-types/new         create from a template, then open the builder
                       "Feature Showcase" is Docs/SurveyJS/question-types-showcase.survey.json, imported
form-types/share       share URLs (known bug: built from the type id)
form-types/:id/json    builder
forms                  instances by type (Pending/In progress/Submitted, View opens the take link in a new tab until submitted, Copy Link, Results)
                       signed out: the public forms of every organisation, with the actions of o/:tenant/forms
forms/new              signed out: create a form of any public type. Signed in: deploy (?typeId= preselects; "Open to everyone" is on by default)
forms/:id              -> redirect to results
forms/:id/results      metric cards + Download PDF
forms/:id/view         read-only answers (snapshot after submit); the list links here only for submitted forms
forms/:id/replay       replay of the recorded events, linked from results
activity               recent respondent events grouped by form, newest first, as a horizontal timeline per form (Show more, Refresh; Replay and Results per form)
history                change history of owner edits (who, when, which fields); ?entity=&entityId=&userId=&search=&sort=at&page=
architecture           Docs/architecture.svg, fitted or full size, and in a new tab
broker                 RabbitMQ: message flow diagram, connections, channels, queues, exchanges, settings (linked when `canSeeBroker`)
forms/:id/:responseId  -> redirect to results
battery-types                   list (Edit, Deploy, Delete)
battery-types/new               create, then open the editor
battery-types/:id               ordered form types (add, move, remove)
batteries                       list (Pending/In progress/Complete, Copy Link)
                                signed out: the public batteries of every organisation
batteries/new                   signed out: create a battery of any public type. Signed in: deploy (?batteryTypeId= preselects)
batteries/:id                   share link and per-slot status
o/:tenant                       -> redirect to o/:tenant/forms
o/:tenant/forms                 public forms of one organisation with their status; Open until submitted; Rename on those created in this browser
o/:tenant/forms/new             create a form of a public type, then back to the list
o/:tenant/batteries             public batteries; Rename and Open on those created in this browser
o/:tenant/batteries/new         create a battery of a public type, then back to the list
o/:tenant/take/:token           public respondent view
o/:tenant/take-battery/:token   public: one slot at a time, then "All done!"
take/:token, take-battery/:token   old share links -> redirect to o/:tenant/... (`oldShareLink`)
**                              Not Found
```

---

## SurveyJS

| Package | Role | License |
|---------|------|---------|
| `survey-core` 2.5.22 | JSON model and logic engine | MIT |
| `survey-angular-ui` 2.5.22 | Renders surveys (patched for Angular 22) | MIT |

- Patterns: [surveyjs.instructions.md](.github/instructions/surveyjs.instructions.md). JSON format: [survey-json.instructions.md](.github/instructions/survey-json.instructions.md).
- Do not add `survey-creator-*`, `survey-analytics` or `survey-pdf` (commercial).
- A recipient page is the first page with `name: "recipient_page"`, and its element names start with `recipient__`.

---

## Key Conventions

Frontend conventions are in [angular.instructions.md](.github/instructions/angular.instructions.md) and [ui-primitives.instructions.md](.github/instructions/ui-primitives.instructions.md). The rules that cause most mistakes:

- `strict`, `strictTemplates`, `noUnusedLocals` and `noUnusedParameters` are on. Unused code fails the build.
- The builder is patch-based: the raw `formJson` is the single source of truth, and every edit goes through `patchSurveyJson` or `spliceJsonArray`. Unknown properties are never modified. `VisualEditor` edits `text`, `comment`, `radiogroup`, `checkbox`, `dropdown`, `tagbox`, `rating`, `boolean`, `html` and `expression` inline; other types show a "use JSON mode" badge.
- `colCount` on `radiogroup`/`checkbox`: `-1` = horizontal row, `0` = vertical, `2`/`3`/`4` = N-column grid.
- `Form` has `answers`, `metrics` (stored at submit), `surveyJsonSnapshot` (DB column `form_json_snapshot`, taken at submit), `startedAt` (set by the first stored event) and `submittedAt` (null until submitted). Status (Pending, In progress, Submitted) comes from `formStatus()` in `lib/form-status.ts`; `StatusBadge` takes `[status]`.
- Import alias `@/` maps to `Frontend/forms/src/app/`.
- Every endpoint needs a signed-in user unless it has `[AllowAnonymous]`, and every owner query goes through `OwnedBy(user)`. A new endpoint, owner query or route follows [auth.instructions.md](.github/instructions/auth.instructions.md).
- The app does not read `questionnaire_db`, the one database from before issue #22. To copy data from it: [Backend/README.md](Backend/README.md#data-from-before-issue-22).

---

## Testing

- **Counts**: 676 frontend unit tests: 643 in the Forms run (`shared/` included, 54 files) and 33 in the auth app (4 files); 578 backend tests; 61 Playwright tests plus the `setup` project; 193 mobile Core tests (the 6 `LiveApiTests` run only with `MOBILE_API_URL`), 24 survey bundle specs and 17 Appium tests on Android, and 8 on an iPhone simulator (CI only).
- **Unit**: Vitest through `ng test`, `*.spec.ts` next to the code, globals on. No `vi.mock` in the Angular builder: page specs use `renderPage` from `forms/src/app/testing/page.ts` (real services over `HttpTestingController`, stub `SurveyRenderer`). Service specs use `setupHttp`/`expectRequest` from `forms/src/app/api/testing.ts`.
  - The stub renderer never emits `ready`, and `RecordedSurvey` sends no events before it. See [surveyjs.instructions.md](.github/instructions/surveyjs.instructions.md#testing).
  - On an 8 GB machine a single `just test` run has been OOM-killed (exit 137). That is a hang, not a failure. Run it in two batches instead: `just test '--include=forms/src/app/pages/**/*.spec.ts'`, then `just test '--include=forms/src/app/{lib,api,ui,survey,builder,layouts}/**/*.spec.ts' '--include=forms/src/app/*.spec.ts' '--include=../../shared/**/*.spec.ts'`, then `just test-auth`. `ng test` resolves `--include` from the workspace root for a path under the project's own `src/`, and from that `src/` for any other, hence `../../shared`. A new top-level spec folder must be added to the second batch here and in the `coverage` recipe.
  - Coverage: `just coverage` runs the same two batches with `@vitest/coverage-v8`, keeps one Istanbul JSON report per batch in `Frontend/coverage/batches/`, and merges them with `Frontend/scripts/coverage.py`. The table counts TypeScript lines only. V8 does not map compiled templates back to inline `template:` lines, so they always read as missed; the script skips them.
- **VS Code Test Explorer**: `Frontend/vitest.config.ts` (Analog plugin, `.vscode/settings.json` points the Vitest extension at it) runs the same specs with plain `vitest`. `ng test` ignores it, and `just test` stays the source of truth. If a spec passes in one runner and fails in the other, fix the config. Keep its options in line with `ng test`. It aliases `survey-angular-ui` to the patched `fesm2015` build.
- **E2E**: `Frontend/e2e/`, run with `just test-e2e`. It needs both APIs (`just net-dev`: AuthApi on :8100, FormApi on :8000); Playwright starts the Angular dev server if none is running.
  - Use only URLs, roles, visible text and `data-testid`s.
  - Fill Signal Forms fields with `fill(locator, value)` from `e2e/helpers.ts`, not `locator.fill`. After an in-app navigation the first update pass can trail the visible page; a fill before it throws NG0950 and is overwritten.
  - `E2E_BASE_URL` targets a running frontend; `E2E_API_URL` targets something that routes like the proxy (both APIs behind one origin). Helpers are in `e2e/helpers.ts`. Both apps must be reachable on one origin: `/auth/*` from the auth app, the rest from Forms. Playwright starts both dev servers or reuses running ones. To test a backend change while a stale `just dev` holds :8000, :8100 and :4200, run your own APIs (AuthApi with `ASPNETCORE_URLS=http://localhost:8110`, FormApi with `ASPNETCORE_URLS=http://localhost:8010 AUTH_URL=http://localhost:8110`) and `ng serve --port 4210 --proxy-config <file pointing /api/auth at :8110, then /api at :8010>`, then `E2E_BASE_URL=http://localhost:4210 just test-e2e`. When memory is short, a second `ng serve` makes the suite slow enough to time out (5 minutes, 3 false failures); serving the `just build` output (`dist/auth/browser` under `/auth`, `dist/forms/browser` for the rest, each with its own `index.html` fallback) with `/api` proxied runs it in about 3 minutes.
  - `just dev` hot reloads both APIs through `dotnet watch` and restarts it when an edit needs that. A change to a route's metadata, such as `[AllowAnonymous]`, is hot reloaded but has no effect until you restart `just dev`. It applies migrations only at startup, so run `just net-migrate` after adding one. `just net-dev` does not reload. If a new endpoint answers 401 signed in or fails in e2e, compare `curl localhost:8000/openapi/v1.json` (AuthApi: `:8100`) with the committed document: the running API may be older than the code.
  - The `setup` project (`e2e/auth.setup.ts`) registers or reuses `e2e-owner@example.com` and saves its session to `test-results/.auth/owner.json`; every spec starts signed in. With registration off, create that account once with `just net-create-user`. Signed-out specs and accounts: [auth.instructions.md](.github/instructions/auth.instructions.md#e2e).
  - `access-token.spec.ts`: an owner whose access token is refused keeps working (one renewal); with the session gone, an owner page goes to login and a public page loads as a visitor's.
  - The access token in `owner.json` expires after 5 minutes. `post`, `get` and `Cleanup` in `e2e/helpers.ts` renew it for `request` (`renewToken`); a direct `request.*` call must follow one of them.
  - `auth.spec.ts` (signed-out browser): guard redirect to `/auth/login` and return, old `/login`, `/register`, `/forgot-password` and `/reset-password` links land on their `/auth/` page with the query, wrong password, register validation and taken email, sign out, take link without an account (also an old `/take/:token` one; its lookup is answered by `answerOldLink`, because only forms from before issue #22 have one), user B cannot open user A's results, forgot and reset through the dev mailbox (from a guarded page: the `returnUrl` survives forgot, reset and sign-in, and no step shows the sidebar), change password on the account page.
  - Specs seed through the API with `uniqueName()` and delete what they create (`Cleanup`), because they run against the dev database.
  - `form-history.spec.ts`: history panel, looking back (one `JumpTo` in the stored log), Back to latest, the overwritten branch, a long past timeline at full height (with the rewind frames on a paused `page.clock`), resume after reload, owner replay with the `fold(log) == answers` check, battery slot logs.
  - `live-sync.spec.ts`: prints and limits the time from one browser to another (p95 under 500 ms) and the requests of an idle and a hidden page; a browser that was offline catches up. It takes 1.5 minutes.
  - `owner-email.spec.ts`: a visitor submits, and the link in the owner's email opens the results. It is skipped when the API runs without `RABBITMQ_URL` (`just net-dev`). The mailbox is in the memory of one API, so run one instance only.
  - `broker.spec.ts`: the RabbitMQ page shows the connections, channels and queues of the running API and refreshes by itself. Skipped without `RABBITMQ_URL`.
  - To wait for a stored answer, use `answerStored(page, value)`. The first batch of a page holds only `StartForm`.
  - `tenant.spec.ts`: a colleague edits a form type and a battery type of the owner, and a rename of the organisation reaches both. It needs the `e2e-colleague` account, made once ([auth.instructions.md](.github/instructions/auth.instructions.md#e2e)).
  - `public-page.spec.ts`: the owner copies the link on the account page, a visitor opens the lists, finds the same form at `/` without the link, and reads no email address, an unknown organisation.
  - `private-forms.spec.ts`: a private type from create to list, the access toggle there, its take link and list for a visitor and another organisation, switched to public; another organisation creates and completes a form of a public type; a visitor who has the form open when the type becomes private; a battery with a private form type.
  - `visitor-signature.spec.ts`: the recording notice, one `visitor` cookie until the submit and none from reading the list, two people who fill in one form at the same time, two browsers on one take link told apart in the owner's replay and activity pages.
  - `history.spec.ts`: a rename in the builder, then its History link shows the row's history (Show all), and `/history` finds the change by search with the owner's email, the old and new title and a link back; a visitor's rename and a respondent's counted steps (no answers) under Who, with a Replay link; screenshots of `/history`, `history-visitors` and `history-respondents`.
  - `large-files.spec.ts`: a log the server refuses (message, and the submit still works); a 5 MB file stored at once and there after a reload, the messages for a larger file and for too many files, and later answers stored after them; the activity page names the file.
  - `backend-flows.spec.ts`: respondent take, battery take, results, list pages, form status (Pending, In progress after the take link opens, Submitted) and where View points. `owner-flows.spec.ts`: create from template, visual and JSON editing (unknown properties survive), rename, theme, deploy, copy link, battery type build and reorder, battery deploy, redirects. `home.spec.ts`: root redirect. `showcase.spec.ts`: the Feature Showcase template from create to metric cards, a screenshot of all 15 pages, and the `fold(log) == answers` check with a signature. `shared-forms.spec.ts`: deploy without an access choice, two visitors fill in one form one after the other and only the owner reads the submitted answers, a visitor sees every form and battery with its status and opens only unsubmitted forms, a visitor creates, renames and completes a form (another visitor can open but not rename it), a visitor creates a battery and fills in its first form. `lists.spec.ts`: search, order, pages, reload and Back, filters, no matches, deleting the last row of the last page, visitor lists, and pickers that hold more than one page of types. `activity.spec.ts`: sidebar link, cards newest form first, timeline steps and gaps, Replay link; a 13-event form at 390 px opens at the newest step, and the oldest end links "3 more in the replay" (direct `page.screenshot`, because `shoot()` resizes and moves the scroll).
  - Screenshots at 1280 px and 390 px go to `Frontend/test-results/screenshots/`.
- **PDF text**: `QuestionResolver.Format` prints answers for people (Yes/No, lists joined with `, `, objects as `key: value`). `Key` matches answers to choice values by text, so `2` matches `"2"`.
- **Backend tests**: `Backend/tests/FormBuilder.Tests/`. The file map and harness are in [Backend/README.md](Backend/README.md#tests).
  - API tests derive from `ApiTest`, which truncates every table before each test. Seed rows with `Seed(...)` and never rely on rows from another test.
  - Put a test for one resource's normal behaviour in that resource's file. Put cross-resource contract edge cases in `ContractTests.cs`, and tests that need no database in `UnitTests.cs`.
  - Errors are RFC 9457 problems (`ApiResults`, `TypedResults.ValidationProblem`). Assert the exact `detail` or `errors` message with `AssertProblem` / `Errors`, not only the status code, because the frontend displays it (`problemMessage` in `api/http.ts`).

### Frontend spec files

Paths are under `Frontend/forms/src/app/`; `shared/...` and `auth/...` are under `Frontend/`.

| File | Covers |
|------|--------|
| `api/http.spec.ts` | interceptor: problem `detail` and validation `errors` mapping, `isNotFound`, 401 while signed in goes to login, also on the account page; an expired access token: ten parallel 401s renew once and are sent again, an ended session goes to login from an owner page and on as a visitor on a public page, the auth side down keeps the session, one renewal per request; sends again while an organisation is set up (30 s at most), and no other 503 |
| `api/services.spec.ts` | every service call: method, URL, body (`FormsService.activity` sends `?limit=`, `CommandLogService.list` its filters); `AuthService` session, login messages, reset, account; token renewal a minute before expiry, not while hidden, on show, shared by parallel calls, ended by a 401, again in 30 s when the auth side fails |
| `lib/survey-patch.spec.ts` | `patchSurveyJson`, `spliceJsonArray`, `getNestedValue` |
| `lib/metrics.spec.ts` | `evaluateMetrics`, `metricsFromStored`, `formatLabel` on the real Model |
| `shared/lib/utils.spec.ts` | `cn()` |
| `lib/share-links.spec.ts` | `ShareLinks`: form, battery and public page URLs of the own tenant on the current origin |
| `lib/element-props.spec.ts` | choices text conversion, other-property helpers |
| `lib/respondent-commands.spec.ts` | `fold` on the shared fixtures, `browserCodes`, `isEmpty`, `nextCommand`, `diffAnswers`, `formHash`, `formatValue`, `describeCommand` |
| `lib/form-stream.spec.ts` | `FormStream`: signals, pings, opening again after the browser gave up, no `EventSource` |
| `lib/command-buffer.spec.ts` | `CommandBuffer`: order, batches of 500 and of 8 MB, keep and resend after failure, in-flight pushes, beacon |
| `lib/merge-commands.spec.ts` | `mergeCommands`: stored events before unsent ones, renumbered jump targets, own events after a lost response, a second start |
| `lib/history-users.spec.ts` | user numbers and colours in the history, events without a browser |
| `lib/history-graph.spec.ts` | `historyGraph`: lanes, overwritten branches, lane reuse, a jump back onto an overwritten point, hidden events, bad jump targets; `historyPath` rewind and fast-forward paths |
| `lib/broker-diagram.spec.ts` | `brokerDiagram`: columns, routing keys, active lines, dead-letter queue below its source, no overlapping boxes, several exchanges, empty broker |
| `lib/form-status.spec.ts` | `formStatus`, `batteryStatus` |
| `lib/format.spec.ts` | `relativeTime`, `shortDuration`, `formatBytes` |
| `lib/created-instances.spec.ts` | `CreatedInstances`: kept across visits and tabs, blocked or broken storage |
| `lib/auth-guard.spec.ts` | `authGuard`, `leaveForAuthApp` (same path and query under `/auth`) |
| `shared/lib/sign-in.spec.ts` | `safeReturnUrl` (no other sites, nothing under `/auth`), `FullPageNavigation` |
| `lib/paged-list.spec.ts` | `readListState` (invalid URL values, list filters), `pagedList`: rows kept while loading, one request per change, URL written and followed, back to page 1, a page that no longer exists, list filters sent, counted and cleared |
| `lib/command-log.spec.ts` | change history text: `describeEntry` (also Submitted and Renamed), `respondentBatches` (one per send, counts in a fixed order), `entityLink` (none once deleted), `changeLines` (values, Public/Private, form type counts, sizes, fields kept by name only, no ids on a created row) |
| `shared/lib/mutation.spec.ts` | `mutation()`: pending, success, error, empty 204 response, `reset()` |
| `survey/edit-history-panel.spec.ts` | `EditHistoryPanel`: text rows for the current timeline, text-free past points and their tooltips, lane positions and line paths, room above the newest row for long branches, separate lanes for overlapping branches, highlight of hidden current events, one ring that moves to the point shown, clicks, read-only, hint |
| `ui/ui.spec.ts` | `CopyButton` (Clipboard API, `execCommand` fallback, 2 s reset), `ConfirmDialog` |
| `ui/not-found-hint.spec.ts` | `NotFoundHint`: sign-in link back to the share link, only when signed out |
| `ui/list-controls.spec.ts` | `ListControls` (debounced search, status, order), `Pager` |
| `survey/survey-renderer.spec.ts` | the real patched `survey-angular-ui`: render, complete, `prior_*` variables, embedded `themeJson`, change events, `restore`, `reveal`, read-only, SurveyJS event order findings |
| `survey/shared-survey.spec.ts` | two browsers on one form: merged answers, user names, pages, submit by someone else, expressions logged before `CompleteForm`, randomized runs that lose no event, also with signals only |
| `survey/live-survey.spec.ts` | `RecordedSurvey` timing on fake timers and `FakeEventSource`: send delay, retry, signals (own, old, during a load, the 30 s load or a jump, failed load, submit), 30 s fallback, hidden page, back/forward cache |
| `survey/recorded-survey.spec.ts` | `RecordedSurvey`: recording notice, live panel, looking back logs nothing until an edit or complete (pages, rebuild, Back to latest, nothing sent), jump back, derived recomputes, resume (also after the owner changed an expression), flush before complete, resend, beacon, stream, beacon and page lifecycle through an injected `SURVEY_TRANSPORT`, randomized `fold == data` runs, rewind and fast-forward frames |
| `builder/visual-editor.spec.ts` | `VisualEditor` and `ElementEditor`: add, move and delete questions and pages, flat surveys, every field editor, cleared fields drop their key; survey settings (title, question numbers, progress bar) |
| `app.routes.spec.ts` | redirects, literal routes win over `:id`, the builder and the battery type and battery pages open, Not Found, guards (signed out to `/auth/login` with `returnUrl`, public pages, `/activity` and `/history` guarded), the four sign-in paths load the auth app with their query, signed in or not, `/` by session, old `browse/*`, `instances/*` and `take/*` links, `AppShell` around every page, and every route without `authGuard` is on an explicit public list |
| `auth/src/app/auth-layout.spec.ts` | no sidebar or Sign out, logo link home, Browse public forms (plain links into Forms) |
| `auth/src/app/app.routes.spec.ts` | the four pages open, `/` and unknown paths go to login, `guestGuard` loads `/form-types` for a signed-in user, the reset pages open signed in |
| `layouts/app-shell.spec.ts` | sidebar: owner links, visitor links (Forms and Batteries, on a public page those of its organisation; Create account only when registration is on), none on take pages, drawer open and close; header: email and Sign out only when signed in; organisation name once it differs from the email; sign out; RabbitMQ link only with `canSeeBroker`; the message while an organisation is set up |
| `auth/src/app/pages/auth.spec.ts` | login (return URL loaded as a page in Forms, validation, failure message, register link only when on), register (12 characters, server message, off), `returnUrl` on the links between the sign-in pages |
| `auth/src/app/pages/password.spec.ts` | forgot password, reset (email from the link, bad code, `returnUrl` on the links before and after) |
| `pages/account/account.spec.ts` | account (confirmed or resend, change password, wrong current password, load error) |
| `pages/account/organisation-section.spec.ts` | name and users, link to the public page, rename (also in the session), validation, failed rename, load error |
| `pages/form-types/*.spec.ts` | list (access toggle: one save at a time, no refetch, old state after a failure), templates (each is valid SurveyJS JSON; the showcase uses every question type, its logic and its metric values), new (templates, validation), share, builder (History link, unknown properties survive a visual edit, failed save, broken JSON never sent, preview theme remembered or storage blocked, rename, cancel and a failed rename, access switched at once without losing an edit) |
| `pages/instances/instances.spec.ts` | the public form and battery lists: no owner actions, the same for a signed-in user, organisation id, unknown organisation, every status, a link to every form that is not submitted, submitted count, loading, empty, error and retry; Rename (and Open for a battery) only on rows created in this browser and not submitted; rename dialog; new page (form and battery); without an organisation: rows link to their own, a form is created in the organisation of its type |
| `pages/activity/activity.page.spec.ts` | loading, error, empty, cards (status, count, browser code or count, hidden jumps, links), timeline (event types, gaps, link to older events in the replay), Show more, Refresh |
| `pages/architecture/architecture.page.spec.ts` | diagram and its link, fitted and full size, load error |
| `pages/history/history.page.spec.ts` | rows with user email, field changes and link; a former user and a deleted row; users loading or failed; kind and user filters; visitor rows with the browser code and no user filter; respondent batches with a Replay link; an invalid `kind`; one row from a link and Show all; empty, no matches, error |
| `pages/broker/broker.page.spec.ts` | loading, diagram and tables, empty tables, alarms, refused access, last state kept while RabbitMQ does not answer, refresh every 5 s only while visible |
| `pages/forms/*.spec.ts` | list (filter, Pending/In progress/Submitted badges, View target, delete), view (live or snapshot, read-only, links), new (deploy, the notes on who can see and change a form, private types), results (snapshot and stored metrics, Replay link), replay (snapshot vs live JSON, form changed warning, browser of each event, step, seek, play speeds) |
| `pages/take/take.page.spec.ts` | respondent view, `StartForm` and `CompleteForm` flushed before submit, submit with metrics, thank-you after refetch, link to the form list, not found or private |
| `pages/battery-types/battery-types.spec.ts` | list, new, edit (add, reorder, remove, save, private form types, History link) |
| `pages/batteries/batteries.spec.ts` | list and detail status badges (Pending, In progress, Complete), new (`batteryTypeId`, private types), Private badge |
| `pages/take-battery/take-battery.page.spec.ts` | progress, slot order, metrics of a slot, next slot after submit, "All done!" |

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
- **Keep `applyTo` tight.** Use specific globs (e.g. `Frontend/forms/src/app/ui/**`, `Frontend/forms/src/app/pages/take/**`). Avoid `**` unless the instruction genuinely applies everywhere.
- **Prompts include a verification step.** Every `.prompt.md` that scaffolds code must end with a step that runs `just test`, `just lint` and `just build` and fixes any errors.

### Existing customization files

| File | Covers |
|------|--------|
| [`AGENTS.md`](AGENTS.md) | Project-wide conventions, architecture, commands |
| [`.github/instructions/angular.instructions.md`](.github/instructions/angular.instructions.md) | Angular toolchain, folder structure, resource and mutation patterns, spec helpers |
| [`.github/instructions/surveyjs.instructions.md`](.github/instructions/surveyjs.instructions.md) | SurveyJS packages, the patch, `SurveyRenderer`, respondent pages |
| [`.github/instructions/live-updates.instructions.md`](.github/instructions/live-updates.instructions.md) | Live updates: signal rules, page timing, how to test streams |
| [`.github/instructions/messaging.instructions.md`](.github/instructions/messaging.instructions.md) | RabbitMQ and the outbox: when a message needs the outbox, adding a message type, a queue or a consumer, tests |
| [`.github/instructions/survey-json.instructions.md`](.github/instructions/survey-json.instructions.md) | Survey definition JSON, response data shapes, calculated values, conditional logic, DB column mapping |
| [`.github/instructions/ui-primitives.instructions.md`](.github/instructions/ui-primitives.instructions.md) | Attribute-directive primitives, CVA, `cn()`, Tailwind v4 theming |
| [`.github/instructions/openapi-types.instructions.md`](.github/instructions/openapi-types.instructions.md) | Generated API types: `just api-types`, drift checks, backend rules that keep the document accurate |
| [`.github/instructions/execute-and-analyze-tests.instructions.md`](.github/instructions/execute-and-analyze-tests.instructions.md) | Running tests and reporting coverage |
| [`.github/instructions/planning.instructions.md`](.github/instructions/planning.instructions.md) | Plans as GitHub `plan` issues: structure, phases, per-phase checks and comments |
| [`.github/instructions/commands.instructions.md`](.github/instructions/commands.instructions.md) | FormApi writes: commands, handlers, `CommandResult` mapping, side-effect order, `IAuditedCommand` for the change history |
| [`.github/instructions/dependency-injection.instructions.md`](.github/instructions/dependency-injection.instructions.md) | Autofac modules: what goes in a module, lifetimes, services that tests replace |
| [`.github/instructions/auth.instructions.md`](.github/instructions/auth.instructions.md) | New endpoints (public list), owner queries (`OwnedBy`), guarded routes, tests and e2e with a session |
| [`.github/instructions/maui.instructions.md`](.github/instructions/maui.instructions.md) | The mobile app: SDK selection, Core versus app code, cookies, generated clients, the survey bundle, tests |
| [`.github/instructions/git-safety.instructions.md`](.github/instructions/git-safety.instructions.md) | No git write operations |
| [`.github/prompts/add-route.prompt.md`](.github/prompts/add-route.prompt.md) | Scaffold a lazy page route and its spec |
| [`.github/prompts/add-api-service.prompt.md`](.github/prompts/add-api-service.prompt.md) | Add an `HttpClient` service, types and spec |
| [`.github/prompts/add-endpoint.prompt.md`](.github/prompts/add-endpoint.prompt.md) | Add an API endpoint as a controller action: route, operation id, auth, tenant scope, tests |
| [`.github/prompts/add-mobile-page.prompt.md`](.github/prompts/add-mobile-page.prompt.md) | Add a screen to the mobile app: view model, page, navigation, tests on both platforms |
| [`.github/prompts/add-command.prompt.md`](.github/prompts/add-command.prompt.md) | Add a FormApi write: command, handler (audited when an owner makes it), endpoint and tests |
