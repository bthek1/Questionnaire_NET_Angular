# Form Builder API (.NET)

ASP.NET Core 10 Minimal API with EF Core 10 on PostgreSQL. It replaced the original Django backend. Issue #11 renamed "questionnaire" to "form" in the routes (`/api/form-types`, `/api/forms`) and the JSON fields (`formJson`, `formTypeIds`). Issue #12 removed the Django compatibility layer (DRF error bodies, DRF field parsing, Python date and PDF formatting, Django table names).

## API conventions

| Concern | How | Where |
|---|---|---|
| Errors | RFC 9457 `application/problem+json` for every error: `detail` for 404, 409 and the PDF 400, an `errors` map (camelCase keys) for validation | `Api/ApiResults.cs`, `AddProblemDetails` in `Program.cs` |
| Request bodies | Records validated by `AddValidation()` (`[Required]`, `[MaxLength]`, `[NotBlank]`). On PATCH, null or missing means unchanged. Checks that need the database return `ApiResults.Invalid` | `Api/Requests.cs` |
| Responses | `TypedResults` with `Results<...>` return types, `WithName`, and `ProducesProblem` for problem statuses | `Api/*Endpoints.cs` |
| OpenAPI | Document at `/openapi/v1.json` in Development. `just api-types` also writes it to `Backend/openapi/FormBuilder.Api.json` at build time (`Microsoft.Extensions.ApiDescription.Server`); the frontend types are generated from that file ([openapi-types.instructions.md](../.github/instructions/openapi-types.instructions.md)) | `MapOpenApi()` in `Program.cs`, `ApiJson.DescribeJsonElement` |
| Dates | `DateTime` with `Kind = Utc`, ISO 8601 with `Z`. Clock is the injected `TimeProvider`, truncated to microseconds | `Data/TimeProviderExtensions.cs` |
| Names | Snake case tables and columns from `UseSnakeCaseNamingConvention`. Identity's own table and index names are renamed by hand (`asp_net_users`, ...) | `OnConfiguring` and `Configure` in `CatalogDbContext` and `TenantDbContext` |
| Auth | See [Authentication](#authentication) | `Auth/` |

The Angular app is the only client. A contract change updates the backend, the Angular service and its spec, and the e2e seeds (`Frontend/e2e/`) together.

## Lists

`GET /api/forms`, `/api/form-types`, `/api/battery-types` and `/api/batteries` answer one page (issue #18):

```
GET /api/forms?page=2&sort=-submittedAt&search=intake&status=submitted
{ "items": [...], "total": 61, "page": 2, "pageSize": 25 }
```

| Parameter | Lists | Values |
|---|---|---|
| `page`, `pageSize` | all | from 1; 25 by default, at most 100. A page past the end is empty, with the real `total` |
| `sort` | all | one field, `-` in front for descending. Default `-createdAt`. All have `createdAt` and `updatedAt`; types add `title`; forms and batteries add `name` and `typeTitle`; forms add `submittedAt` (not submitted comes last both ways) |
| `search` | all | text in the name or type title, ignoring case. `%` and `_` are plain characters. Never the answers: a visitor could guess them |
| `status` | forms, batteries | `pending`, `in_progress`, `submitted`, the rules of `Frontend/src/app/lib/form-status.ts`. Change both together |
| `formTypeId` | forms | |
| `batteryTypeId` | batteries | |

A bad value is a 400 validation problem. `GET /api/forms/counts` gives the number of forms per type. The [public lists](#visitor-access) take the same parameters. The `/options` routes are not paged: a dropdown needs every type.

To add a list: a query class in `Api/ListQueries.cs` (properties, not record parameters: the OpenAPI generator throws on those), `Filter` and `Sort` next to it, then `OwnedBy` (or `PublicIn` on a public page) first, `.Filter(query).Sort(query).ToPageAsync(query, Dto.From)`. Every `Sort` ends with `CreatedAt` and `Id`, or rows with equal keys repeat across pages.

`just list-bench` times the lists on 10,000 forms in a throwaway database. Last run, with a database per tenant: worst p95 31 ms (`/forms?pageSize=100`), target 50 ms, with no index beyond the keys.

## Commands

Run from the repo root.

| Command | What it does |
|---|---|
| `just dev` | Start Postgres and RabbitMQ, apply migrations, then run the API on :8000 and Angular on :4200 |
| `just net-dev` | Start the API on `http://0.0.0.0:8000`, without RabbitMQ |
| `just net-dev-second` | Start a second API on :8001 next to `just dev`, with RabbitMQ between them |
| `just mq-up`, `just mq-down` | Start and stop RabbitMQ. Management page: http://localhost:15672 (`form_builder` / `form_builder_pass`). To open it from other machines, set `RABBITMQ_UI_BIND=0.0.0.0` in `Backend/.env`, then run `just mq-up` |
| `just mq-report` | Messages and consumers per queue, dead letters, and the outbox rows of each tenant that are not published yet. Target: 0 dead and 0 unpublished |
| `just sync-bench` | Time a change until another client has loaded it, on one API and across two |
| `just net-migrate` | Apply EF migrations: the catalog, then [every tenant](#a-database-per-tenant). With `Tenancy__SplitDatabases=false` it migrates the one database and warns when types have no owner |
| `just net-test` | Run all tests (starts a throwaway Postgres and RabbitMQ with Testcontainers; needs Docker) |
| `just net-test-single` | The same tests on one database for all tenants. `just net-test` uses a database per tenant |
| `just net-coverage` | Run all tests with line coverage and print a per-file table (`scripts/coverage.py`) |
| `just net-secret KEY value` | Keep a setting of this machine, such as `SMTP_URL`, in .NET user secrets: outside the repo, loaded in Development only. Restart the API after a change |
| `just net-migration context Name` | Add an EF migration. The context is `catalog`, `tenant` or `app` (see [Migrations](#migrations)) |
| `just net-split-tenants` | Copy `questionnaire_db` to the catalog and the tenant databases, and compare every table ([how](#from-one-database-to-a-database-per-tenant)) |
| `just net-tenant-backup <tenant>`, `just net-tenant-restore <tenant> <file>` | [Back up and restore one tenant](#back-up-and-restore-one-tenant) |
| `just net-tenant-backup-check` | Check both on three throwaway tenants, with an API running |
| `just connection-bench [tenants]` | Count the database connections of two API instances with every tenant in use. Throwaway databases |
| `just register-bench` | Time from a registration to the first form type, with a database per tenant. Throwaway databases |
| `just net-create-user email [colleague]` | Create a user with a confirmed email (asks for the password without echoing it). With the email of a colleague, the user joins their [tenant](#tenants); without, they get their own. In the one database (`Tenancy__SplitDatabases=false`) the tenant also gets every form type and battery type that has no owner. Use it to add a colleague, when registration is off, and once on a database from before accounts |
| `just events-report` | Event log reliability of each tenant and in total: mismatch and gap rates over submitted forms with a log, then the latest 10 problem forms, then events without a visitor signature |
| `docker compose -f Backend/docker-compose.yml --profile api up -d --build` | Run Postgres and the API image (`Dockerfile`) in Docker instead of `dotnet run` |

## Configuration

Environment variables:

| Variable | Default |
|---|---|
| `DB_HOST`, `DB_PORT`, `DB_NAME`, `DB_USER`, `DB_PASSWORD` | the local docker-compose database |
| `CORS_ALLOWED_ORIGINS` | `http://localhost:4200` (comma separated) |
| `ConnectionStrings__Default` | overrides all `DB_*` values |
| `Tenancy__SplitDatabases` | `true`, set in `appsettings.json`: [a database per tenant](#a-database-per-tenant). `DB_NAME` is the catalog, by default `form_builder_catalog`. `false`: one database for everything, until Phase 6 of issue #22 |
| `RABBITMQ_URL` | unset: signals stay in the memory of one API instance, and owners get no email about a submit. Set it on every instance when you run more than one |
| `FRONTEND_URL` | `http://localhost:4200`. Start of the link in the [owner email](#owner-email) |
| `SMTP_URL` | unset: emails go only to the log and the dev mailbox. For example `smtp://localhost:1025` for [Mailpit](https://mailpit.axllent.org). Plain SMTP, without a login or TLS |
| `EMAIL_FROM` | `form-builder@localhost` |
| `Email__RetryDelaySeconds` | `10` (see [Owner email](#owner-email)). It is an argument of the queue, so delete `owner-email` once after a change |
| `Outbox__SweepSeconds` | `60`. Time between two sweeps of the [outbox](#owner-email) over all tenants |
| `Live__StreamsPerForm`, `Live__HeartbeatSeconds` | `100`, `15` (see [Live updates](#live-updates)) |
| `Broker__Admins` | Unset: nobody. Emails, separated by commas, that may see the [RabbitMQ page](#rabbitmq-page). `*` (in `appsettings.Development.json`) means every signed-in user |
| `RABBITMQ_MANAGEMENT_URL` | The host and login of `RABBITMQ_URL`, on port 15672 (15671 for `amqps`) |
| `Auth__AllowRegistration` | `false` (`true` in `appsettings.Development.json`) |
| `Auth__RateLimitPerMinute` | `10` requests per IP per minute to login, register and forgotPassword (`120` in `appsettings.Development.json`, because the e2e suite signs in more often than that from one address) |
| `Auth__VisitorWritesPerMinute` | `10` forms and batteries created per IP per minute on a public page without a session (120 in Development) |
| `Auth__DevMailbox` | `false` (`true` in `appsettings.Development.json`). Development only: maps `GET /api/dev/mailbox/{email}` (the latest email to an address, in the memory of one instance) and `GET /api/dev/broker` (whether `RABBITMQ_URL` is set) |

The default database name and credentials stay `questionnaire_db` / `questionnaire_user` / `questionnaire_pass`. Postgres creates them only when the Docker volume is first initialised, so renaming them would orphan the existing dev data.

## Authentication

ASP.NET Core Identity (`AddIdentityApiEndpoints<AppUser>`, `MapIdentityApi`) under `/api/auth`, with a cookie session. History: issue #16.

| Endpoint | Notes |
|---|---|
| `POST /api/auth/register` | `{ email, password }`. 403 when `Auth:AllowRegistration` is off |
| `POST /api/auth/login?useCookies=true` | Sets the `HttpOnly`, `SameSite=Strict` cookie (`Secure` outside Development), 14 days sliding. Without `useCookies` or `useSessionCookies` it answers 400: bearer tokens are off. 401 `detail` is `Failed` or `LockedOut` |
| `GET /api/auth/me` | `{ id, email }`, or 401 |
| `GET /api/auth/config` | `{ allowRegistration }`, public. The login page uses it to offer registration |
| `POST /api/auth/logout` | 204 |
| `forgotPassword`, `resetPassword`, `manage/info`, `confirmEmail`, `resendConfirmationEmail`, `refresh`, `manage/2fa` | Identity's own. The app uses all but `refresh` and `manage/2fa` |

- Passwords: at least 12 characters, no composition rules (NIST SP 800-63B). 5 failed logins lock the account for 15 minutes.
- Sign-in keys (ASP.NET Core Data Protection) are stored in `data_protection_keys`, so a restart does not sign anyone out.
- With `SMTP_URL` set, `SmtpEmailSender` sends the emails. A failed confirmation or reset email is logged and the request still succeeds; the user can ask again. Without it, `LoggingEmailSender` logs confirmation links and reset codes in Development only. Identity sends a reset code only to a confirmed email; `create-user` confirms it, and a self-registered user confirms through the link (the account page resends it).
- `GET /api/dev/mailbox/{email}` returns the latest message for an address (`{ kind, secret }`), so the e2e suite can follow a reset. It exists only when the environment is Development and `Auth:DevMailbox` is true, is anonymous, and is left out of the OpenAPI document.
- The rate limiter partitions by the connection IP. Behind a reverse proxy that is the proxy's IP until forwarded headers are configured.
- `AuthEndpoints.IdentityNames` names Identity's endpoints for the OpenAPI document. A new Identity endpoint fails at startup until it has a name there.

### Who can call what

- **Secure by default.** A fallback policy requires a signed-in user on every endpoint, including URLs that match no endpoint (401 signed out, 404 signed in). An endpoint is public only with `.AllowAnonymous()`.
- **Public**: health, the OpenAPI document, `GET /api/auth/config`, Identity's signed-out endpoints (a `Finally` convention in `AuthEndpoints` marks them), everything under `/api/tenants/{tenant}/` ([public pages](#public-pages), 17 endpoints, 9 of them with a share token), and `GET /api/share-links/{token}`. Respondents have no account; the token is their key.
- **Owner endpoints have no tenant in the URL.** They take it from the session, and answer 401 signed out.
- `EndpointAuthTests` reads the live route table. A new public endpoint must be added to its list, and every other endpoint must answer 401 signed out.

### Tenants

A tenant is an organisation (issue #21). The UI says "organisation". In the rest of this file, "the owner" of a row is its tenant, so any of the tenant's users.

- A user belongs to exactly one tenant (`asp_net_users.tenant_id`). All users of a tenant have the same rights: they create, edit and delete its form types and battery types, and read every answer. There are no roles.
- A new user without a tenant gets one, named after their email (`CatalogDbContext.StampTimes`, because Identity's register endpoint creates the user itself). Only `just net-create-user email colleague` adds a user to an existing tenant.
- The tenant id is a claim in the session cookie (`Auth/TenantClaims.cs`), so an ownership check needs no query. A session without the claim, from before tenants, is refused with 401 (`AuthSetup`). If a user can ever change tenant, update their security stamp, or the old cookie keeps the old tenant.
- `GET /api/tenant` returns `{ name, users }`, with the email addresses. `PATCH /api/tenant` takes `{ name }` (required, at most 256 characters). Neither takes a tenant id. `GET /api/auth/me` holds `tenantName` for the header and `tenantId` for the share links.
- The last save wins when two users edit one type at the same time. Nothing warns them.
- The migration `AddTenants` made one tenant per existing user, with the id of that user. `owner_id` was renamed to `tenant_id` with its values unchanged.

### Ownership

- `form_types.tenant_id` and `battery_types.tenant_id` reference `tenants`. Deleting a user keeps the types, and a tenant with users or types cannot be deleted. A form belongs to the tenant of its type, a battery to the tenant of its battery type.
- Every owner query goes through `OwnedBy(user)` in `Api/Ownership.cs`. Another tenant's row answers 404, exactly like a missing one. It is not a global query filter, because the share-token endpoints serve respondents.
- Create sets the tenant from the session. Moving a form to another type and listing form types in a battery type accept only types of the caller's tenant; another tenant's type reads as "does not exist". `POST /api/forms` and `POST /api/batteries` accept only own types too. To create from a type of another tenant, use its [public page](#public-pages).
- `tenant_id` is nullable on types only for rows made before accounts existed. Nobody sees them until `just net-create-user` claims them, and `just net-migrate` reports how many there are. It stays nullable so that migrating an old database never fails.

### Public pages

Each tenant has its own public page, `/o/<tenant id>/forms` in the app (issue #22). The account page shows the link. Its endpoints are under `/api/tenants/{tenant}/`.

- The tenant in the URL says where to look. It gives no rights: `Ownership.cs` decides, as before. A share token works only under the URL of its own tenant; elsewhere it is a 404.
- `Data/CurrentTenant.cs` holds the tenant of the request. The middleware `UseCurrentTenant` sets it once, from the URL or else from the session, and a second `Set` throws. An unknown tenant is a 404 before the handler runs.
- Map a public endpoint with `app.MapTenantGroup("/path")` (`Api/PublicTenantEndpoints.cs`).
- Nothing lists the tenants. `GET /api/tenants/{tenant}` returns `{ id, name }`, and leaves out a name with an `@`: a new tenant is named after the email of its first user.
- Share links from before issue #22 (`/take/<token>`) do not name the tenant. `GET /api/share-links/{token}` finds it, and the app redirects. It answers 404 for an unknown token and for a private form alike.

## Visitor access

A form type is public or private (`form_types.is_public`). This table says who may create forms of a type, and open, rename and submit them:

| Form type | Users of its tenant | Visitors, and users of other tenants |
|---|---|---|
| Public (default) | Yes | Yes |
| Private | Yes | No. The type and its forms look missing, also with a share token |

- The switch is on the type, not on a form, and is read at each request: it applies at once to the forms that exist already. `POST` and `PATCH /api/form-types` take `isPublic`. The migration `AddFormTypeIsPublic` made every existing type public, because they were open to everyone before.
- Someone who has the form open when its type becomes private stores nothing more: the next write is a 404. What they sent before stays with the owner. An open live stream is not closed, but it only carries seq numbers, never answers.
- A battery type or a battery is private as soon as one of its form types is. `isPublic` on batteries and on the type options is computed from this, not stored.
- A respondent without an account cannot fill in a private form. To collect answers through a link, the type must be public.
- Every rule is in `Api/Ownership.cs`: `PublicIn(tenant)` for what a public page lists and offers to create from, `ReachableIn(tenant, user)` for every endpoint that takes a share token. `PrivateFormTypeTests` checks them for a visitor and for another tenant, and `TenantUrlTests` for a token under the URL of another tenant.

The rest of this section is about public types. Anyone with the link to the public page, without an account, can open any of its forms, and read and change its answers until it is submitted. Several visitors fill in the same form together. The submitted answers are only for the owner. Issue #17 first had a switch per form (`is_public`) and a separate copy for each visitor; the migration `RemovePublicForms` removed both. The switch on the type came later.

| Endpoint | Owner | Anyone else |
|---|---|---|
| `GET /api/forms`, `GET /api/batteries` | Own rows | 401 signed out. Signed in: the rows of their own tenant |
| `GET /api/tenants/{tenant}/forms` | The same as anyone else | The forms of the public types of that tenant, battery slots too, as `FormDto.ForVisitor` |
| `GET /api/tenants/{tenant}/batteries` | The same as anyone else | Its batteries without a private form, as `BatteryDto.ForVisitor` |
| `GET /api/forms/{id}` | Everything | 401 signed out, 404 signed in |
| `GET .../forms/by-token/{token}` | Everything | 404 for a private type. Everything until the submit, then `FormDto.ForVisitor` |
| `GET .../forms/by-token/{token}/prior-answers` | The latest submitted answers of the same type | `{}` |

- `FormDto.ForVisitor` keeps the shape of the DTO and blanks what a visitor must not see. `answers`, `metrics`, `surveyJsonSnapshot` and `formType.formJson` are `{}`. `shareToken` is the real token until the submit, then the empty GUID. A new secret field on these DTOs must be blanked there too.
- **The share token of an open form is not a secret.** Everyone can read it in the list, and keep it. So an endpoint that takes a token must return no answers of a submitted form, or of another form, to anyone but the owner.
- `prior-answers` fills `prior_*` variables in the survey. If a survey uses one as a default and the owner opens the form before the submit, that old answer becomes part of the open form, and everyone can read it.
- `BatteryDto.ForVisitor` blanks every token. The slots of a battery are open through the list of forms.
- The **name and status of every public form and battery are visible to everyone with the link to the public page**. The deploy pages tell owners this, and not to enter a person's name. Rows whose type has no owner are on no page.

## Visitor writes

On the public page of a tenant anyone creates forms and batteries of its public types, and renames and fills in the ones they created. They cannot delete anything, and they cannot create, change or delete a form type or battery type. A user of the tenant who uses the public page is treated like everyone else there.

The paths below start with `/api/tenants/{tenant}`.

| Endpoint | Answer |
|---|---|
| `GET /form-types/options`, `GET /battery-types/options` | `{ id, title, isPublic }` of every public type, by title. Battery types without forms are left out. The owner's dropdowns use `/api/form-types/options` and `/api/battery-types/options`, which hold all own types |
| `POST /forms`, `POST /batteries` | 201 with the share token. Any type from the options |
| `PATCH /forms/by-token/{token}`, `PATCH /batteries/by-token/{token}` | Renames it. 404 unless it was created on the public page, 409 once it is submitted or complete |

- The frontend keeps the share tokens from the 201 in `localStorage`. They mark the rows it offers to rename. For a battery this token is also the only way back, because the list of batteries blanks it.
- Forms and battery slots made this way are marked `created_by_visitor`. The flag allows the rename by token, and it keeps their answers out of `prior-answers`.
- Creates have a limit per IP (`Auth:VisitorWritesPerMinute`), separate from login, so a visitor who reaches it can still sign in. Signed-in users have no limit.

## Form event log

Issue #15 records what a respondent does while they fill in a form, so the owner can replay it later. The design is event sourcing for one feature: `forms.answers_json` stays the source of truth, and the log sits next to it.

| Piece | What it is | Where |
|---|---|---|
| Table `form_events` | `id`, `form_id` (cascade delete), `seq` (0 or more, null on a [server event](#server-events)), `type` (max 32), `payload_json` (`jsonb`), `client_at`, `server_at`, `visitor_id` (null allowed, see [Visitor signature](#visitor-signature)). Unique `(form_id, seq)` | `Data/Entities.cs`, `TenantDbContext` |
| `GET .../forms/by-token/{token}/events` | The log in `seq` order, for a respondent to resume. `?after=seq` returns only later events. After the submit, only the owner gets the whole log; anyone else gets just `completed` | `Api/FormEventEndpoints.cs` |
| `GET /api/forms/{id}/events` | The same log, for the owner's replay page | `Api/FormEventEndpoints.cs` |
| `POST .../forms/by-token/{token}/events` | Appends `{ events: [{ seq, type, at, payload }] }`, then 204. 404 for an unknown token, 409 after submit or when a `seq` already holds a different event | `Api/FormEventEndpoints.cs` |
| `GET /api/forms/activity?limit=20` | The owner's forms with events, newest `server_at` first (`limit` 1 to 100), each with `eventCount`, `lastAt` and its newest 10 events, newest first. Forms without events are left out | `Api/FormActivityEndpoints.cs` |
| Fold | Replays a log to the answers after each event. A copy of `fold` in `Frontend/src/app/lib/form-events.ts`; both run the cases in `testdata/form-events.json` | `Data/FormEventFold.cs` |
| Submit check | Folds the stored log at submit and sets `forms.events_match` and `forms.event_gaps`. A mismatch logs a warning. It never blocks the submit | `FormEventCheck.RecordAsync` |

Several people can fill in one form at the same time. Their browsers number events alike, so the server keeps the first event for a `seq` and answers 409 to a different one. The browser then loads the events after its last stored `seq`, moves its own behind them and sends them again (`Frontend/src/app/lib/merge-events.ts`). The answer sent last wins.

The POST is idempotent. The client resends a failed batch with the same `seq` values, and `ON CONFLICT (form_id, seq) DO NOTHING` skips the rows already stored. The insert selects from `forms ... WHERE submitted_at IS NULL`, so a submit that lands between the 409 check and the insert still blocks it. The same statement sets `forms.started_at` when it stores the first event; an empty batch, a resend or a rejected batch leaves it unchanged. The migration `AddFormStartedAt` backfilled it from the earliest `server_at`.

### Live updates

An open form hears about other people's changes through Server-Sent Events (issue #20).

`GET /api/tenants/{tenant}/forms/by-token/{token}/events/stream` sends `changed` with `{ seq, submitted }`. The browser then loads the events with `?after=`, so a message never holds an answer and the [visitor access](#visitor-access) rules stay in one endpoint.

| Message | When |
|---|---|
| `changed`, the latest stored `seq` (-1 for none) | On connect, so a browser that reconnects learns what it missed |
| `changed`, a new `seq` | After an append commits. Not for a resend or a refused batch |
| `changed`, `seq: null`, `submitted: true` | After a submit. The stream then ends |
| `ping` | After 15 s of silence, so proxies keep the stream open |

- Commit first, then call `IFormSignals.Publish`. A browser that loads before the commit finds nothing.
- 404 for an unknown token. 204 for a submitted form, which tells `EventSource` to stop. 503 above 100 streams on one form (`Live:StreamsPerForm`).
- `Live/FormStreams.cs` holds the open streams of this API instance. Signals that wait for a slow browser are merged into one. A stream holds no database connection.
- A lost signal costs time, not data: an open page also loads every 30 s.
- Anyone with a share token can hold streams open. The limit is per form, so a public deployment also needs a connection limit per client at the proxy.
- The proxy must not buffer this route (the API sends `X-Accel-Buffering: no` for nginx) and should serve HTTP/2. Over HTTP/1.1 a browser opens only about 6 connections to one site, shared by its tabs.

#### Between API instances

With `RABBITMQ_URL` set, `Live/RabbitMqFormSignals.cs` carries each signal to every instance. Diagram: [realtime-sync.svg](../Docs/realtime-sync.svg).

| Part | Setting | Why |
|---|---|---|
| Exchange `form-events` | topic, durable | Copies each message to every queue with a matching binding |
| Routing keys | `form.changed`, `form.submitted` | A queue can bind to one, or to both with `form.*` |
| Queue `owner-email` | durable, bound to `form.submitted` | See [Owner email](#owner-email) |
| Queue `live.<host>.<id>` | exclusive, auto-delete, no acks | Each instance holds different streams, so each needs its own copy. The queue goes away with the instance |
| Message | `{ "tenantId", "formId", "seq", "submitted" }` | No answers |

- Requests never wait for the broker. A background service publishes from a buffer of 1000 signals; a full buffer drops the oldest and logs it.
- While the broker is down, writes succeed and browsers on the same instance still get their signals. Browsers on other instances catch up on their 30 s load, or at once when the broker is back: each instance then tells all its open pages to look.
- `form.submitted` comes from the outbox, not from that buffer, because the owner email needs it too.
- `Messaging/RabbitMqService.cs` is the base of every service that uses the broker. Each has its own connection, and reconnects every 2 s by its own loop. The client's automatic recovery does not cover a broker that is down when the API starts.

To watch a message move: run `just dev` and `just net-dev-second`, open http://localhost:15672, then Queues. There is one `live.*` queue per API. Change an answer in an open form and see the message rate of both queues.

Last `just sync-bench`: p95 8.7 ms on one instance, 16.3 ms across two through RabbitMQ (target 500 ms). `Frontend/e2e/live-sync.spec.ts` times it from one browser to another.

### Owner email

Every user of the tenant that owns a form gets an email with a link to the results when it is submitted. It is one message with several recipients, so a retry never reaches only some of them. If the mail server refuses some of the addresses, that is logged and not tried again, because the others have the email. Nothing repairs a lost email, unlike a lost signal. So the message goes through an outbox: a table that stores it in the same SQL statement as the submit. This needs `RABBITMQ_URL`; without it no row is written and no email goes out.

| Step | Where |
|---|---|
| 1. The submit writes a `form.submitted` row to `outbox_messages` | `SubmitForm` in `Api/FormEndpoints.cs` |
| 2. The submit wakes the dispatcher for its tenant. It publishes the row, waits for the broker's confirm, then sets `published_at` | `Messaging/OutboxDispatcher.cs` |
| 3. The exchange copies it to `owner-email` and to the live queues | `Messaging/Topology.cs` |
| 4. A worker sends the email, commits its `processed_messages` row, then acks | `Messaging/OwnerEmailWorker.cs` |

Every API instance runs a dispatcher and a worker. `FOR UPDATE SKIP LOCKED` gives each dispatcher other rows, and the workers share one queue.

| When this fails | What happens |
|---|---|
| The broker is down | Submits succeed. Their rows wait in the outbox and go out when it is back |
| An API stops before it published | The sweep of another instance finds the row within 60 s (`Outbox:SweepSeconds`) |
| A tenant database is down or does not answer | The next sweep tries it again. The other tenants go on |
| A crash after the confirm, before `published_at` | The message is published again. `processed_messages` stops a second email |
| A worker stops before its ack | The broker gives the message to another worker |
| Sending fails | The broker waits 10, 20, 30, then 40 s between attempts. After 5 failures the message moves to `owner-email.dead` |
| A message cannot be read, or does not name its tenant | It moves to `owner-email.dead` at once |
| The form was deleted, or its type has no owner | No email. The message is acked |

- A sweep visits every tenant, one after another, at the start, after a lost broker connection and every 60 s. A new submit goes first. Once an hour the sweep also deletes the old rows.
- Background work on a tenant uses `scope.GetBackgroundDb()`: a connection without a pool and with limits of 5 s. A sweep through the pools would keep a connection open in every tenant database all the time. A database that does not answer holds up the others for at most these 5 s per step, because one dispatcher visits them in turn.
- One gap is left: a crash between the email and the commit of its `processed_messages` row sends that email twice. A mail server cannot take part in a database transaction.
- The email holds a link and never an answer.
- The worker rejects a failed message, it does not nack it. Since RabbitMQ 4.3 a nack does not count towards `x-delivery-limit`, so the message would come back forever.
- The broker refuses a queue that exists with other arguments. After a change in `Topology.DeclareOwnerEmailAsync`, delete the queue once, when it is empty.
- Nothing sends dead letters again by itself. Fix the cause, then move them back to `owner-email` (the management page can do that with the `rabbitmq_shovel_management` plugin).
- Published and processed rows are deleted after 7 days.
- The email also goes to an address that is not confirmed. Mailpit keeps every email, so that is harmless there. Decide about it before `SMTP_URL` points at a server that delivers, because anyone can register with another person's address when registration is on.

`OwnerEmailTests.A_hundred_submits_through_a_crash_give_a_hundred_emails` stops the broker, a worker and an API instance during 100 submits and expects exactly 100 emails.

### RabbitMQ page

`GET /api/broker` returns the state of RabbitMQ at one moment: nodes, connections, channels, queues with their arguments, exchanges with their bindings, and settings. The page `/broker` draws it as a diagram with tables below, and asks again every 5 s while it is visible.

- `Messaging/BrokerInfo.cs` reads the management API of RabbitMQ. The browser never gets its address or login, and the answer holds no password.
- The state belongs to no owner, so `OwnedBy` does not apply. `Broker:Admins` lists who may see it. A listed email counts only once it is confirmed, because anyone can register with another person's address.
- `canSeeBroker` in `GET /api/auth/me` decides whether the sidebar shows the link.
- 403 for anyone else, 404 without `RABBITMQ_URL`, 503 when RabbitMQ does not answer or refuses the login. Its user needs the `monitoring` tag.
- RabbitMQ collects statistics every 5 s, so a new connection can lack its name for a moment.
- RabbitMQ does not report which exchange a channel publishes to. The diagram draws that line only when the app has one exchange.

### Server events

The API writes two events itself, at most one of each per form. A partial unique index on `(form_id, type)` enforces that.

| Type | Written when | Where |
|---|---|---|
| `created` | A form row is inserted: by an owner, a visitor or a battery | `TenantDbContext.StampTimes`, so a new way to create a form needs no extra code |
| `submitted` | The submit succeeds, with or without a browser log | The same SQL statement as the update in `SubmitForm` |

- They have no `seq`, because the browser numbers its own events from 0. `ck_form_events_server_type` ties the two: `seq` is null exactly for these types.
- Read the respondent log through `TenantDbContext.RespondentEvents`, never `FormEvents`. The fold, the replay, the resume, the activity page, the event limit and `started_at` use respondent events only.
- `completed` means the respondent pressed Complete. `submitted` means the server stored the answers. A `completed` without a `submitted` points to a failed submit.
- A browser cannot send these types (400). The payload is `{}`, and `client_at` equals `server_at`.
- The migration `AddServerFormEvents` backfilled both from `created_at` and `submitted_at`.

### Visitor signature

Every event, from a respondent or the server, stores `visitor_id`: a random id for the browser that caused it (issue #19). It shows the owner whether one browser or several worked on a form.

| Piece | What it does | Where |
|---|---|---|
| Cookie `visitor` | A random UUID. Set by the first write that records an event, never by a read. `HttpOnly`, `SameSite=Strict`, `Secure` outside Development, 180 days without renewal | `Data/VisitorIdentity.cs` |
| Column `form_events.visitor_id` | The UUID from the cookie. Null on events from before the migration `AddFormEventVisitor`, and on rows written outside a web request | `TenantDbContext.StampTimes`, and the SQL in `AppendFormEvents` and `SubmitForm` |
| Field `visitor` in the API | 8 hex characters of SHA-256 over a scope and the visitor id. The scope is the tenant id for the owner (`/forms/{id}/events` and `/forms/activity`) and the form id for a respondent (the share-token log), so codes from the two cannot be matched | `VisitorIdentity.Code`, `FormEventDto` |
| Field `mine` in the API | True when this browser caused the event. The history panel names the users "You", "User 2" from it (`Frontend/src/app/lib/history-users.ts`) | `FormEventDto` |

- A new place that writes to `form_events` must set `visitor_id` from `VisitorIdentity.GetOrCreate()`. `just events-report` counts the events without one; the target is 0.
- Never return the raw id. The code differs per tenant, so two tenants cannot match their visitors.
- It is not the session and grants no access. Anyone can delete the cookie for a new id, so do not use it for limits or "one response per person".
- It identifies a browser, not a person. A shared computer gives one code to several people. A private window or a second device gives one person a second code. A browser that blocks cookies gets a new code on every request.
- Signed-in users get the same kind of signature. The account is not stored on the event.
- Pages where a visitor starts, creates or answers a form show `app-recording-notice`.

### Limits

`FormEventLimits` in `Api/Requests.cs`:

| Limit | Value | Error |
|---|---|---|
| Events per batch | 500 | 400 validation problem on `events` |
| Events per form | 5000 | 400 problem |
| Payload size | 64 KB | 400 validation problem on `events[i].payload` |
| Event types | `started`, `value_changed`, `page_changed`, `jumped`, `completed`, `opened`, `closed` | 400 validation problem on `events[i].type` |

Payload shapes are in [survey-json.instructions.md](../.github/instructions/survey-json.instructions.md#form-event-log). To add an event type, follow [add-form-event-type.prompt.md](../.github/prompts/add-form-event-type.prompt.md).

`events_match` is null when the form has no log (it started before issue #15). `event_gaps` counts missing `seq` values, which means a lost batch. `just events-report` prints both as rates; the target is 0% for each. It also prints the events without a [visitor signature](#visitor-signature) and the forms with events from more than one browser.

## Database contexts

Issue #22 gives each tenant its own database. The setting `Tenancy:SplitDatabases` is on by default since Phase 5. Phase 6 removes it, together with the one database. While it is off, every context connects to the one database.

| Context | Tables | Used by |
|---|---|---|
| `CatalogDbContext` | `tenants`, `asp_net_*`, `data_protection_keys`, `processed_messages`, and `old_share_links` only when split | Identity, `/api/tenant`, `me`, `OwnerEmailWorker`, `TenantProvisioner` |
| `TenantDbContext` | `form_types`, `forms`, `form_events`, `battery_types`, `batteries`, `outbox_messages` | every other endpoint, `OutboxDispatcher` |
| `AppDbContext` | all of them, without `old_share_links` | the one database only: its migrations, and rows without a tenant. Phase 6 removes it |

- Never join the two, and do not expect one transaction to cover both. PostgreSQL cannot do either across databases. Query one, then the other, as `OwnerEmailWorker` does.
- Add a table to one of the two (`Configure`) and to `AppDbContext` (the `DbSet`, which gives it its name). `SchemaTests.The_catalog_and_tenant_models_split_the_schema` fails if you forget one.
- `tenant_id` is required in `TenantDbContext`, so `x.TenantId == null` is always false there. Only `AppDbContext` can find the old rows without a tenant.

### A database per tenant

The catalog is `form_builder_catalog` (or `DB_NAME`), and each tenant has `tenant_<id>` on the same server. The database user needs the `CREATEDB` right.

| Part | What it does | Where |
|---|---|---|
| Connection | `TenantDbContext` connects to the database of `CurrentTenant`, at most 5 connections per pool, closed after 10 s idle. The name comes only from the id | `Database.TenantConnectionString`, `Program.cs` |
| Work outside a request | `scopes.CreateTenantScope(id)` makes a scope for one tenant. `TenantDbContext` throws in a scope without a tenant | `Data/CurrentTenant.cs` |
| New tenants | `TenantProvisioner` creates and migrates the database of each tenant with a null `tenants.provisioned_at`, right after a registration and every 5 s. After a failure it tries again. An advisory lock in the catalog makes a second API instance wait | `Data/TenantProvisioner.cs` |
| Until it is ready | Every endpoint whose handler takes a `TenantDbContext` answers 503 with the type `/problems/setting-up`. The session, the account and health work. The app shows "Setting up your organisation" and asks again each second, for 30 s | `UseCurrentTenant`, `api/http.ts` |
| `just net-create-user` | Creates the database before it returns | `Auth/UserCli.cs` |
| `just net-migrate` | One line per database. A tenant that fails does not stop the others, and the command then exits with 1. A ready tenant whose database is gone is a failure: an empty new one would hide the loss | `Database.MigrateSplitAsync` |

- Never call `MigrateAsync` in a request: it creates a missing database.
- Take `TenantDbContext` as a handler parameter, not through another service. The 503 check looks at the parameters.
- `just events-report` and `just mq-report` read every tenant and print a total. They use the catalog when `form_builder_catalog` exists, else `questionnaire_db`. `Tenancy__SplitDatabases` and `DB_NAME` override that. They exit with 1 when a database cannot be read.
- The benchmarks run with a database per tenant. `Tenancy__SplitDatabases=false just list-bench` measures the one database.
- A tenant database has no default for `form_types.is_public`. Raw SQL must name that column; the app always does.
- `old_share_links` holds the forms and batteries from before the copy, and nothing adds to it. So `/take/<token>` without a tenant works only for those. Every newer link names its tenant.
- `just register-bench` (2026-12-13, 4 cores): p95 1.1 s from registration to the first form type, and 2.5 s with 20 registrations at once. About 1 s of each is the wait before the app asks again.
- Connections: the server allows 100, and each tenant in use needs at least one on each API instance. `just connection-bench` (2026-12-13, two instances): 6 tenants use at most 16 at a normal pace and 49 under full load. 40 tenants that each send a request every 30 s use at most 50. 40 tenants that are all busy within the same 10 s use 85. Before there are more than that, add PgBouncer or raise `max_connections`.

### From one database to a database per tenant

`just net-split-tenants` copies `questionnaire_db`. It only reads that database, so it stays as the way back.

1. Wait until `just mq-report` shows 0 unpublished rows and empty queues.
2. Stop the API and every other client of the database, such as a database extension in the editor. The command refuses to start while one is connected.
3. Back up: `(umask 077; mkdir -p Backend/backups; docker exec backend-db-1 pg_dump -Fc -U questionnaire_user questionnaire_db > Backend/backups/questionnaire_db.dump)`.
4. Run `just net-split-tenants`. It must end with `0 differences.`
5. Start the API. `Tenancy:SplitDatabases` is on in `appsettings.json`. Never change it while the API runs: the API reads that file again at once.

- It copies and compares each database in one transaction: the row count and a checksum over all rows of each table. A difference is never committed.
- The catalog goes last. Until then no tenant can be used, so a failure halfway cannot show half of the data. Fix the cause and run it again.
- It compares a target that has data and never writes to it. After the switch, new data therefore shows as a difference and is safe.
- It copies nothing while types have no tenant, outbox rows are not published, or a form is in a battery of another tenant. It says how to fix each.
- `outbox_messages` is not copied. A published row has no reader any more.
- `just net-migrate` stops while the catalog is empty and `questionnaire_db` still has tenants. Otherwise `just dev` would start without any user.
- To go back, turn the setting off. What was written to the new databases is then lost.

### Back up and restore one tenant

`<tenant>` is its id, its name or the email of one of its users. A backup is a `pg_dump` file in `Backend/backups/`. It holds answers, so only you can read it, and git ignores the folder.

- A restore fills a new database and then swaps the names. The old database stays as `tenant_<id>_<time>`. The command prints that name. Drop it when the restore is right.
- It refuses the backup of another tenant. A broken file changes nothing.
- The API can stay up. Each connection that it has open to the old database fails once with a 500, at most 5 per instance.
- Users and the name of the tenant are in the catalog, so a backup does not hold them and a restore does not change them. Back up the catalog with `pg_dump` as well.

## Migrations

| Context | Folder | Database |
|---|---|---|
| `app` | `Data/Migrations` | the one database, until Phase 6 of issue #22 |
| `catalog` | `Data/CatalogMigrations` | the catalog |
| `tenant` | `Data/TenantMigrations` | each tenant |

Until Phase 6, a schema change needs two migrations: one for `app`, and one for `catalog` or `tenant`. `SchemaTests` fails if a model has a change without a migration. Tenants migrate one after another, so for a time some have the new schema and others do not: add columns first, and remove old ones in a later release.

The rest of this section is about `app`.

The first migrations come from the Django era. `Initial` created the Django table names, `NormalizeDjangoSchema` and `DropDjangoLeftovers` cleaned up a database that Django had built, `RenameQuestionnaireToForm` moved every name to `forms_*`, and `RenameTablesToDotNetNames` moved them to the snake case convention names. Every existing database has these applied, so they stay. `FormTypeIdsToUuidArray` changed `battery_types.form_type_ids` from a Django-style `jsonb` list to `uuid[]` (`List<Guid>` in the model) and dropped any non-UUID items. The code that adopted a Django-built database was removed in issue #12. `AddFormEvents` and `AddFormEventChecks` (issue #15) add the `form_events` table and the `events_match` and `event_gaps` columns on `forms`. `AddPublicForms` (issue #17) adds `is_public` and `is_public_response`, both false for existing rows. `RemovePublicForms` drops `is_public` and renames `is_public_response` to `created_by_visitor`; its undo makes every form private. `AddFormEventVisitor` (issue #19) adds `form_events.visitor_id`, null for existing rows. `AddOutbox` (issue #20) adds `outbox_messages` and `processed_messages`. `AddFormTypeIsPublic` adds `form_types.is_public`, true for existing rows. `AddTenantProvisionedAt` (issue #22) adds `tenants.provisioned_at`, which stays null in the one database. `Database.MigrateAsync` renames the history table columns (`MigrationId` to `migration_id`) once on databases migrated before the naming convention, because the convention applies to that table too.

Table, column, key and index names come from `UseSnakeCaseNamingConvention` (`EFCore.NamingConventions`), set in `OnConfiguring` of every context: tables `form_types`, `forms`, `battery_types`, `batteries`, `form_events`, and names such as `pk_forms`, `ak_forms_share_token`, `fk_forms_form_types_form_type_id`, `ix_forms_form_type_id`. Rename migrations use raw SQL so no key is dropped and rebuilt; `SchemaTests.Migrated_constraint_and_index_names_match_the_model` checks that the database names still match the model.

## Tests

`tests/FormBuilder.Api.Tests/` is one xUnit project. `just net-test` runs it, and `just net-coverage` adds a per-file line coverage table.

How the harness works (`Infrastructure.cs`):

- `PostgresFixture` starts one `postgres:16-alpine` container through Testcontainers and runs the `migrate` command. The suite runs with a database per tenant; `TEST_SPLIT_DATABASES=false` (`just net-test-single`) runs it on one. `[SingleDatabaseFact]` marks the 4 tests that only the one database can pass, and `[SplitDatabasesFact]` the 3 that need separate databases. CI and `just net-coverage` run both. Every class in the `db` collection shares it, so those classes run one after another.
- `ApiTest` is the base class for API tests. `PostgresFixture` also creates one tenant with one owner (`TenantId` and `OwnerId`, fixed) and logs in once. `ApiTest.Client` is signed in as that owner and `Anonymous` has no session; `Fx.OwnerClient(host)` adds the owner's cookie on a derived host. Before each test it truncates the app tables and deletes every user but the owner, so the cookie stays valid. It provides `Register`, `LogIn`, `SignedInClient`, `Seed` (form types and battery types get the fixture owner), `Body`, `Patch`, `PostJson`, `NewType`, `JsonEquals`, `AddStray` (rows that nobody may see), and the problem assertions `Errors`, `AssertProblem` and `AssertUnreadableBody`. `FixedTime` is a `TimeProvider` for tests.
- `Db(tenant)` is the database of a tenant, by default the fixture tenant. `SignedInClient` waits until the database of the new tenant is ready. A test that registers by hand must call `Fx.ProvisionAsync(tenant)` or expect a 503.
- Pure unit test classes take no base class and need no database.

| File | Classes | Covers |
|---|---|---|
| `AuthTests.cs` | `AuthTests` | register, login cookie flags, `me`, logout, wrong password, lockout, bearer login refused, password rules, registration off, `config`, rate limit, keys in the database, `create-user`, reset code only to confirmed emails, confirm then reset through the dev mailbox, the mailbox only in Development and not in OpenAPI, `LoggingEmailSender` never logs secrets outside Development |
| `EndpointAuthTests.cs` | `EndpointAuthTests` | the anonymous endpoints equal an explicit list, all 28 owner endpoints answer 401 signed out, all 9 share-token endpoints reach their handler, every public endpoint about forms names its tenant, 401 is a problem, unknown routes |
| `OwnershipTests.cs` | `OwnershipTests` | a user of another tenant gets 404 on each owner row and endpoint, lists show only own rows, no linking another tenant's types, tenant set from the session, ownerless rows hidden and claimed by `create-user`, `migrate` report, `Cli.RunAsync` |
| `FormStreamTests.cs` | `FormStreamTests` | live stream: first seq, signals per form after an append and a submit, many writers at once, none for a resend or a 409, 204, 404, 503, pings, API shutdown, merged signals |
| `RabbitMqTests.cs` | `RabbitMqTests` | two API instances on one broker: signals cross, also for two tenants and never into the stream of the other, the broker stops and comes back, no broker at start, full buffer, unreadable message |
| `OwnerEmailTests.cs` | `OwnerEmailTests` | the email about a submit: outbox row only for a successful submit and only with a broker, repeated message, retry, 5 failures and unreadable messages to the dead-letter queue, a worker that stops before its ack, two workers, 100 submits through a crash, two tenants on two instances, the sweep, a submit wakes its own tenant only, a tenant database that is down or does not answer, cleanup of every tenant after 7 days, dev mailbox |
| `BrokerTests.cs` | `BrokerTests` | `GET /api/broker` on a real broker: connections, channels, queues, bindings and settings, who may see it, no broker, broker down, wrong login, the management address |
| `TenantTests.cs` | `TenantTests` | two users of one tenant: edit and delete each other's types, same answers everywhere, `create-user` with a colleague, tenant name and users, rename and its messages |
| `SmtpEmailTests.cs` | `SmtpEmailTests` | emails through a Mailpit container: confirmation link that works, reset code and link, owner email to several users, one refused address, mail server down |
| `TenantDatabaseTests.cs` | `TenantDatabaseTests` | a database per tenant, each test with its own catalog: two new tenants in two databases, 503 until ready on every endpoint that reads tenant data, trying again after a failure, two instances at once, `migrate` with a tenant that fails, `create-user` |
| `TenantSplitTests.cs` | `TenantSplitTests` | `split-tenants` on a filled database with three tenants: all rows, sessions and old links work after it, a second run, new data is never overwritten, a row that changes on the way, a tenant that fails, every reason to refuse, the `migrate` guard |
| `TenantUrlTests.cs` | `TenantUrlTests` | the 9 share-token endpoints answer 404 under the URL of another tenant, an unknown tenant, the public name is never an email address, old links find their tenant |
| `SharedFormTests.cs` | `SharedFormTests` | a visitor opens and submits any form from the list, the token leaves the list at the submit, a known token shows submitted answers only to the owner, only the owner opens a form by id, only the owner receives prior answers |
| `PrivateFormTypeTests.cs` | `PrivateFormTypeTests` | public and private types, for a visitor and a user of another tenant: the 9 share-token endpoints, creating, options, lists, batteries with a private form, switching a type with existing, open and submitted forms, moving a form to a private type, bad values, the migration; colleagues fill in private forms |
| `VisitorWriteTests.cs` | `VisitorWriteTests` | visitors create, rename and complete forms and batteries; owner of the result, no prior answers, type options, no delete, no type writes, owner rows cannot be renamed by token, the shared limit that does not block login |
| `PublicInstanceTests.cs` | `PublicInstanceTests` | the public lists of one tenant: all statuses, no rows of other tenants, slot order, blank answers, only the tokens of open forms, the same for its own users, ownerless rows hidden |
| `FormTypeTests.cs` | `FormTypeTests` | `/api/form-types` CRUD, field order, validation problems, no-op PATCH keeps `updatedAt`, CORS |
| `FormTests.cs` | `FormTests` | `/api/forms` CRUD, by-token, submit (snapshot, 409 on resubmit, concurrent submits), prior answers, ISO 8601 datetime output |
| `FormListTests.cs`, `BatteryListTests.cs`, `TypeListTests.cs` | the same names | paging, every sort in both directions, the tie-break, filters, special characters in `search`, bad values, rows of other owners never counted, visitors get no answers |
| `BatteryTests.cs` | `BatteryTypeTests`, `BatteryTests` | battery types, battery create with ordered slots, `isComplete`, by-token, delete behaviour, two SQL queries per list |
| `ContractTests.cs` | `ContractTests` | contract edge cases: 404 problems on every resource, malformed JSON, OpenAPI document (typed schemas, matches the committed file), non-GUID ids, PATCH type swap, name trim and length, submit without answers, frozen snapshot, battery slot type validation, newest-first lists, CORS rejection |
| `FormEventTests.cs` | `FormEventTests` | the three event endpoints (order, 404, 409, idempotent resend, validation problems, limits, cascade delete), `started_at` (set by the first stored event, not by empty or rejected batches) and the submit check (match, mismatch, gaps, no log) |
| `FormServerEventTests.cs` | `FormServerEventTests` | the `created` and `submitted` events: every way to create a form, one per submit, kept out of the log and the activity, refused from a browser, the migration backfill and its undo |
| `FormEventVisitorTests.cs` | `FormEventVisitorTests` | the visitor signature: every event type and way to create a form, one per browser, kept by a resend and a sign-in, cookie flags, invalid cookies, the owner's codes, raw id never returned |
| `FormActivityTests.cs` | `FormActivityTests` | `GET /api/forms/activity`: grouping and order, exact fields, the 10-event cap, forms without events, `limit` and its validation message, owner scoping |
| `PdfTests.cs` | `QuestionResolverTests`, `PdfEndpointTests` | answer formatting (Yes/No, lists, objects), choice matching, date format, file name, the PDF endpoint |
| `SchemaTests.cs` | `SchemaTests` | fresh schema (tables, cascade rules), database names match the models of all three contexts, the catalog and tenant contexts split the schema, old history columns renamed, idempotent migrate, `form_type_ids` jsonb to `uuid[]` conversion, `RemovePublicForms` keeps who created a form, `TimeProvider` timestamps, constraints |
| `UnitTests.cs` | `RequestTests`, `ApiJsonTests`, `BatteryDtoTests`, `FormEventFoldTests` | `[NotBlank]` and `RequestText`, datetime output, JSON round trip, `GetUtcNowMicros`, `BatteryDto` slot order, `FormEventFold` against the shared fixtures |
