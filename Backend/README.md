# Form Builder API (.NET)

ASP.NET Core 10 controllers with EF Core 10 on PostgreSQL: AuthApi and FormApi, two programs since issue #23 (see [Two APIs](#two-apis)). They replaced the original Django backend. Issue #11 renamed "questionnaire" to "form" in the routes (`/api/form-types`, `/api/forms`) and the JSON fields (`formJson`, `formTypeIds`). Issue #12 removed the Django compatibility layer (DRF error bodies, DRF field parsing, Python date and PDF formatting, Django table names).

## API conventions

Paths in this file are under `src/FormBuilder.FormApi/` unless they start with another project.

| Concern | How | Where |
|---|---|---|
| Errors | RFC 9457 `application/problem+json` for every error: `detail` for 404, 409 and the PDF 400, an `errors` map (camelCase keys) for validation | `FormBuilder.Common/ApiResults.cs`, `AddApiDefaults` in `FormBuilder.Common/ApiDefaults.cs` |
| Endpoints | MVC controller actions since issue #25: `[ApiController]` classes in `Api/Controllers/` (FormApi) and `*Controller.cs` (AuthApi). Owner and public routes are separate controllers (`FormsController`, `PublicFormsController`). Services are action parameters, never constructor ones (see [A database per tenant](#a-database-per-tenant)). Only the OpenAPI document, health and the Identity API stay Minimal APIs; `EndpointAuthTests.Only_infrastructure_routes_are_Minimal_APIs` fails on any other | `Api/Controllers/`, `FormBuilder.Common/ApiControllers.cs` |
| Request bodies | Records validated by `[ApiController]` before the action runs (`[Required]`, `[MaxLength]`, `[NotBlank]`). A body or query value that cannot be read (broken JSON, a wrong type, `page=abc`) is a plain 400 problem without `errors`, as under Minimal APIs (`InvalidModelStateResponseFactory` in `ApiControllers`). Any JSON content type (`application/json`, `*+json`) is read, anything else is a 415 problem; the OpenAPI document lists only `application/json`. On PATCH, null or missing means unchanged. Checks that need the database are in the [command handler](#write-commands), which returns `CommandResult.Invalid` | `Api/Requests.cs` |
| Responses | `TypedResults` with `Results<...>` return types, `[EndpointName]` for the operation id, and `[ProducesProblem(status)]` or `[ProducesValidationProblem]` for statuses the return type cannot show. `ApiJson.SortDocument` sorts paths, tags and responses, so moving an action does not reorder the generated types | `Api/Controllers/`, `FormBuilder.Common/ApiControllers.cs` |
| Writes | Every write is a command: the action sends it through the `CommandDispatcher` and maps the `CommandResult` to its `Results<...>`. See [Write commands](#write-commands) | `Commands/`, `Api/CommandHttp.cs` |
| OpenAPI | Each API serves its document at `/openapi/v1.json` in Development. `just api-types` also writes them to `Backend/openapi/FormBuilder.FormApi.json` and `FormBuilder.AuthApi.json` at build time (`Microsoft.Extensions.ApiDescription.Server`); the frontend types are generated from those files ([openapi-types.instructions.md](../.github/instructions/openapi-types.instructions.md)) | `MapOpenApi()` in each `Program.cs`, `ApiJson.DescribeJsonElement` |
| Dates | `DateTime` with `Kind = Utc`, ISO 8601 with `Z`. Clock is the injected `TimeProvider`, truncated to microseconds | `FormBuilder.Common/TimeProviderExtensions.cs` |
| Names | Snake case tables and columns from `UseSnakeCaseNamingConvention`. Identity's own table and index names are renamed by hand (`asp_net_users`, ...) | `OnConfiguring` and `Configure` in each `DbContext` |
| Auth | See [Authentication](#authentication) and [Two APIs](#two-apis) | `src/FormBuilder.AuthApi/` |

### Two APIs

Issue #23 split the API into two programs. The browser sees one origin: a proxy sends `/api/auth/*` to AuthApi and the rest of `/api` to FormApi.

| Project | Port | Holds | Database | Health |
|---|---|---|---|---|
| `src/FormBuilder.AuthApi` | 8100 | Sign-in, accounts, organisations and their users, permissions, the signing keys, every email | `form_builder_auth` | `GET /api/auth/health` |
| `src/FormBuilder.FormApi` | 8000 | Forms, batteries, tenant databases, live updates, the outbox, `/api/broker`, the PDF, the public pages | the catalog and the tenant databases | `GET /api/health` |
| `src/FormBuilder.Common` | | What both need: problems, `ApiDefaults`, JSON settings, claim names, the access token names, the RabbitMQ base class, the message contract. Never an entity, a `DbContext` or an endpoint | | |

- **A new endpoint** goes to AuthApi when it is about accounts, organisations, permissions or email addresses, and its URL starts with `/api/auth/`. Everything else goes to FormApi, and its URL must not start with `/api/auth/`.
- FormApi knows a user only by the claims of the [access token](#access-tokens) (`AppClaims`): the user id, the tenant id and the permissions. It never receives the session cookie, has no Identity package and no email address. It asks AuthApi for an email with a message (`TenantNotice`).
- FormApi reads the public keys from AuthApi over HTTP at `AUTH_URL` (default `http://localhost:8100`), not through the proxy, and keeps them. So FormApi needs AuthApi only to load the keys once, and every 30 minutes after that.
- `BoundaryTests` fails when FormApi references AuthApi or an Identity package (in its compiled references or its deps file), when AuthApi references FormApi, or when Common references either. The compiler stops the rest.
- **The proxy rule.** The first match wins, so `/api/auth` comes first. The Angular dev server does this with `Frontend/forms/proxy.conf.json`. A production proxy needs the same two rules, for example in nginx:

  ```nginx
  location /api/auth/ { proxy_pass http://auth-api:8100; }
  location /api/      { proxy_pass http://form-api:8000; proxy_buffering off; }  # live updates are SSE
  ```

- While AuthApi is stopped: visitors open, fill in and submit forms; an owner keeps working until the access token expires, then gets 401 and the app keeps the session and shows the error; the email of a submit waits in the queue. A FormApi that started without AuthApi answers 503 ("Sign-in cannot be checked right now") to requests with a token until it has the keys. `AuthStoppedTests` covers each.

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
| `status` | forms, batteries | `pending`, `in_progress`, `submitted`, the rules of `Frontend/forms/src/app/lib/form-status.ts`. Change both together |
| `formTypeId` | forms | |
| `batteryTypeId` | batteries | |

`GET /api/command-log` ([change history](#change-history)) is paged the same way, with its own sort and filters. A bad value is a 400 validation problem. `GET /api/forms/counts` gives the number of forms per type. The [public lists](#visitor-access) take the same parameters. The `/options` routes are not paged: a dropdown needs every type.

To add a list: a query class in `Api/ListQueries.cs` (properties, not record parameters: the OpenAPI generator throws on those), `Filter` and `Sort` next to it, then `OwnedBy` (or `PublicIn` on a public page) first, `.Filter(query).Sort(query).ToPageAsync(query, Dto.From)`. Every `Sort` ends with `CreatedAt` and `Id`, or rows with equal keys repeat across pages.

`just list-bench` times the lists on 10,000 forms in a throwaway database. Last run, with a database per tenant: worst p95 31 ms (`/forms?pageSize=100`), target 50 ms, with no index beyond the keys. The manifest for phones (`/public/offline`, about 6,700 open forms, 1.8 MB) has p95 48 ms, target 300 ms.

## Dependency injection

Issue #30. Autofac is the container of both APIs. `builder.Host.UseAutofac(...)` (`FormBuilder.Common/Containers.cs`) installs it with the modules of the API.

| Module | Registers |
|---|---|
| `CommandModule` (FormApi) | the dispatcher, the behaviours, the audit services, and every command handler by scanning |
| `DataModule` (FormApi) | `CurrentTenant`, `VisitorIdentity`, `EveryTenant` |
| `LiveModule` (FormApi) | `FormStreams`, `Outbox`, `IFormSignals` |
| `AuthModule` (AuthApi) | `SigningKeys`, `DevMailbox`, the email senders |

What a framework extension method registers stays in `IServiceCollection`: DbContexts, HTTP clients, Identity, authentication, rate limits, controllers, OpenAPI and hosted services.

Autofac lacks two checks of the built-in container, so the project adds them:

- **Scopes**: `ValidateScopes` makes a scoped service throw when it comes from the root scope, for example because a singleton holds it. A `CurrentTenant` shared that way would mix the data of two tenants. It runs in Development, and so in the tests.
- **Missing dependencies**: Autofac finds one only when a request needs the service. `ContainerTests` resolves every service of the project.

The rules for a new service are in [dependency-injection.instructions.md](../.github/instructions/dependency-injection.instructions.md).

## Write commands

Issue #24. Every write of FormApi is a command with a handler. Reads stay in the endpoints, as `IQueryable` extensions ([Lists](#lists), `Api/Ownership.cs`).

| Piece | What it does | Where |
|---|---|---|
| Command | A record with what the write needs, the caller included: the `ClaimsPrincipal` for an owner write, the tenant id and user for a share-token write, or a `Creator` (`Owner(user)` or `Visitor(tenantId)`) where the owner and the public page create the same row | `Commands/<Model>/` |
| Handler | Loads, checks and writes, then returns a `CommandResult<T>`: `Done` (also implicit from `T`), `NotFound(resource)`, `Invalid(field, messages)`, `Conflict(detail)` or `BadRequest(detail)`. It knows nothing of HTTP, but its texts are the ones the frontend shows | the same file as its command |
| `CommandDispatcher` | Scoped. Finds the handler of a command and runs it inside every `ICommandBehavior`, the first registered outermost. A command without a handler throws | `Commands/Dispatch/` |
| `CommandLogging` | The outer behaviour. It records the histogram `formbuilder.command.duration` (ms, tags `command` and `outcome`) on the meter `FormBuilder.FormApi.Commands`, and logs a Debug line. Watch it with `dotnet-counters monitor -n FormBuilder.FormApi --counters FormBuilder.FormApi.Commands` | `Commands/Dispatch/CommandLogging.cs` |
| `CommandAudit` | The inner behaviour: the [change history](#change-history) of owner edits. It runs an `IAuditedCommand` in a transaction and writes its `command_log` rows before the commit | `Commands/Dispatch/CommandAudit.cs` |
| `CommandHttp` | `ToHttp`, `ToHttpOrProblem`, `ToHttpOrInvalid` and `OrThrow` put a result into the endpoint's own `Results<...>` union. Each endpoint keeps its union, because the OpenAPI document is built from it. An outcome the union has no room for throws | `Api/CommandHttp.cs` |

- A handler needs no registration: `CommandModule` finds every `ICommandHandler<,>` of FormApi by scanning ([Dependency injection](#dependency-injection)). `CommandTests.Every_command_of_FormApi_has_exactly_one_handler` fails without one, or with two.
- An endpoint never writes. `EndpointWriteTests` reads the compiled code of `Api/` and fails on any EF Core write (`SaveChanges`, `Add`, `ExecuteDelete`, `ExecuteSql`, `BeginTransaction`, ...).
- A handler that needs a transaction or a row lock opens it itself. The one exception is an audited command, which runs inside the transaction of `CommandAudit`: a handler that opens its own must join an open one (`db.Database.CurrentTransaction`), as `CreateBattery` does. A handler commits, then publishes signals ([live updates](#live-updates)). No audited command publishes a signal.
- An action that takes the `CommandDispatcher` counts as using the tenant database (`UsesTenantDatabase` in `Api/TenantRoutes.cs`), so it answers 503 while a new tenant is set up.
- Actions send without a cancellation token, as the writes did before: a write that has started finishes when the browser goes away.
- Rate limits (`[EnableRateLimiting]`) and `[AllowAnonymous]` stay on the action or its controller.

### Change history

Issue #26. Every successful owner edit writes one row per changed row into `command_log` in the tenant database: who (`user_id`, the `sub` of the access token; for a visitor or a respondent `visitor_id` instead, issue #31), when, which command, the kind of row (`form_type`, `battery_type`, `form`, `battery`), its id, `created`, `updated` or `deleted`, its title or name at that time (`label`), and the changed fields (`changes_json`). `GET /api/command-log` reads it, and the page `/history` shows it with the emails from `GET /api/auth/tenant` (FormApi never sees an email).

| Piece | What it does |
|---|---|
| `IAuditedCommand` | Marks a command for the log. `Editor` is the user, or null for a visitor write (a create or rename on the public page, logged with `visitor_id` and no `user_id`). `Entity` is the kind of row it changes; changes to other kinds in the same command (the slot forms of a battery) are not logged. `DeletedId` names the row of a set-based delete, which the change tracker never sees |
| `AuditInterceptor` | A `SaveChangesInterceptor` that, while an audited command runs, reads the `Added`, `Modified` and `Deleted` entries into the scoped `AuditCollector` |
| `CommandAudit` | Opens a transaction, reads the title of a row about to be deleted, runs the handler, and on `Done` inserts the rows and commits. Any other outcome, or an exception, rolls back. So an edit without its row, or a row without its edit, cannot happen |
| `ISelfLoggedCommand` | Marks `AppendRespondentCommands` and `SubmitForm`, which write their rows in the SQL statement of their change: the append runs every few hundred ms, and a submit must win once under concurrency |
| `AuditFields` | What a row keeps. Values of `title`, `name`, `description`, `isPublic`, `formTypeId`, `formTypeIds` and `batteryTypeId`, as text. Only the sizes in bytes of `formJson`. Only the name of `answers`, `metrics` and any field not on these lists, so a new column never puts its content in the log. Bookkeeping fields (`updatedAt`, `shareToken`, ...) are left out. JSON is compared by value: `jsonb` reads back reformatted, and a save that changes nothing writes no row |

- Every command writes a row (issue #31). Audited: the 11 owner commands, and the two share-token renames, which visitors make. Self-logged: `SubmitForm` and `AppendRespondentCommands`. `CommandLogTests.Every_command_writes_a_row` makes a new command choose.
- Issue #31 merged the respondent log into `command_log`. `AppendRespondentCommands` writes each event as a respondent command row (`StartForm`, `ChangeAnswer`, `ChangePage`, `JumpTo`, `CompleteForm`, `OpenForm`, `CloseForm`; `RespondentCommands` maps the event types) with `seq`, `client_at`, `payload_json` and `visitor_id`, in one SQL statement. A partial unique index on `(entity_id, seq)` keeps a resend idempotent. `SubmitForm` writes a `SubmitForm` row, with `visitor_id` and no `user_id`. Read the respondent log through `db.RespondentLog` (the rows with a `seq`). The trigger `tr_forms_delete_respondent_log` deletes the respondent rows of a deleted form, because they hold answers; the owner's rows stay. The migration `RespondentCommands` copied the old table `form_events`, and `DropFormEvents` dropped it (its `Down` refills the table from `command_log`).
- Cost: one more `INSERT` in the same transaction (`PATCH /api/form-types/{id}`: SELECT, UPDATE, INSERT). A delete adds one `SELECT` for the title.
- `GET /api/command-log` takes `page`, `pageSize`, `sort` (`at` or `-at`, newest first by default), `search` (in the label), `entity`, `entityId`, `userId` and `kind`: `owner` (the default, rows with a `user_id`), `visitor` (no `user_id` and no `seq`) or `respondent` (a `seq`). A visitor or respondent row has `visitor`, the short code of [Visitor signature](#visitor-signature), never the raw id, and never its `payload_json`, which holds the answers. `/history` counts respondent rows per send (one browser, form and time) and links to the replay. `exists` says whether the row is still there (one SQL query with an `EXISTS` per kind).
- No retention yet. `just audit-report` prints rows and bytes per tenant and per command, and the largest rows. Last run on the dev database: 597 rows, about 200 bytes each, 508 KB with the indexes, mostly from e2e runs.

## Commands

Run from the repo root.

| Command | What it does |
|---|---|
| `just dev` | Start Postgres and RabbitMQ, apply migrations, then run AuthApi on :8100, FormApi on :8000 (both with `dotnet watch`) and the Angular dev servers (Forms on :4200, the auth app on :4201 behind it) |
| `just net-dev` | Start AuthApi on :8100 and FormApi on `http://0.0.0.0:8000`, without RabbitMQ |
| `just net-dev-second` | Start a second FormApi on :8001 next to `just dev`, with RabbitMQ between them |
| `just mq-up`, `just mq-down` | Start and stop RabbitMQ. Management page: http://localhost:15672 (`form_builder` / `form_builder_pass`). To open it from other machines, set `RABBITMQ_UI_BIND=0.0.0.0` in `Backend/.env`, then run `just mq-up` |
| `just mq-report` | Messages and consumers per queue, dead letters, and the outbox rows of each tenant that are not published yet. Target: 0 dead and 0 unpublished |
| `just sync-bench` | Time a change until another client has loaded it, on one API and across two |
| `just net-migrate` | Apply EF migrations: the auth database (AuthApi `migrate`), then the catalog and [every tenant](#a-database-per-tenant) (FormApi `migrate`). Stops while the users are [only in the catalog](#users-from-before-the-auth-database) |
| `just net-test` | Run all tests (starts a throwaway Postgres and RabbitMQ with Testcontainers; needs Docker) |
| `just net-coverage` | Run all tests with line coverage and print a per-file table (`scripts/coverage.py`) |
| `just net-secret KEY value` | Keep a setting of this machine, such as `SMTP_URL`, in .NET user secrets: outside the repo, loaded in Development only. Both APIs have the same `UserSecretsId`, so one call reaches both. Restart them after a change |
| `just net-migration context Name` | Add an EF migration. The context is `auth`, `registry` or `tenant` (see [Migrations](#migrations)) |
| `just net-tenant-backup <tenant>`, `just net-tenant-restore <tenant> <file>` | [Back up and restore one tenant](#back-up-and-restore-one-tenant) |
| `just net-tenant-backup-check` | Check both on three throwaway tenants, with an API running |
| `just connection-bench [tenants]` | Count the database connections of AuthApi and two FormApi instances with every tenant in use. Throwaway databases |
| `just register-bench` | Time from a registration to the first form type, with a database per tenant. Throwaway databases |
| `just net-create-user email [colleague]` | Create a user with a confirmed email (asks for the password without echoing it). With the email of a colleague, the user joins their [tenant](#tenants); without, they get their own. Use it to add a colleague, and when registration is off |
| `just audit-report` | Rows and bytes of the [change history](#change-history) per tenant and per command, and the largest rows |
| `just events-report` | Event log reliability of each tenant and in total: mismatch and gap rates over submitted forms with a log, then the latest 10 problem forms, then events without a visitor signature |
| `docker compose -f Backend/docker-compose.yml --profile api up -d --build` | Run Postgres and the two API images in Docker instead of `dotnet run`: `Dockerfile` has the targets `auth` (service `auth-api`, :8100) and `form` (service `api`, :8000). Each runs its own `migrate` before it starts |

## Configuration

Environment variables:

| Variable | Default |
|---|---|
| `DB_HOST`, `DB_PORT`, `DB_USER`, `DB_PASSWORD` | the local docker-compose server |
| `DB_NAME` | `form_builder_catalog`, the [catalog](#a-database-per-tenant). The names of the tenant databases come from their ids |
| `AUTH_DB_NAME` | `form_builder_auth`, the [auth database](#database-contexts): users, organisation names and keys |
| `AUTH_URL` | `http://localhost:8100`. FormApi only: where it reads the public keys of AuthApi, without the proxy |
| `CORS_ALLOWED_ORIGINS` | `http://localhost:4200` (comma separated) |
| `ConnectionStrings__Default` | overrides all `DB_*` values. Its database is the catalog |
| `ConnectionStrings__Auth` | overrides all `DB_*` values and `AUTH_DB_NAME` for the auth database |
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
| `Auth__DevMailbox` | `false` (`true` in `appsettings.Development.json`). Development only: maps `GET /api/auth/dev/mailbox/{email}` (the latest email to an address, in the memory of one instance). `GET /api/dev/broker` (whether `RABBITMQ_URL` is set) exists in every Development run |

The local credentials stay `questionnaire_user` / `questionnaire_pass`. Postgres creates the user only when the Docker volume is first initialised, so a new name would not work with the existing dev data.

## Authentication

ASP.NET Core Identity (`AddIdentityApiEndpoints<AppUser>`, `MapIdentityApi`) under `/api/auth`, with a cookie session. The rest of the API reads a short [access token](#access-tokens) instead. History: issues #16 and #23.

| Endpoint | Notes |
|---|---|
| `POST /api/auth/register` | `{ email, password }`. 403 when `Auth:AllowRegistration` is off |
| `POST /api/auth/login?useCookies=true` | Sets the cookie `session`: path `/api/auth`, `HttpOnly`, `SameSite=Strict` (`Secure` outside Development), 14 days sliding. The app then calls `token`. Without `useCookies` or `useSessionCookies` it answers 400: bearer tokens are off. 401 `detail` is `Failed` or `LockedOut` |
| `POST /api/auth/token` | Sets the cookie `access` and returns `{ user, expiresAt }`. 401 when the session has ended, and then it removes `access`. See [Access tokens](#access-tokens) |
| `GET /api/auth/me` | `{ id, email }`, or 401 |
| `GET /api/auth/config` | `{ allowRegistration }`, public. The login page uses it to offer registration |
| `POST /api/auth/logout` | 204. Removes both cookies, also without a session |
| `forgotPassword`, `resetPassword`, `manage/info`, `confirmEmail`, `resendConfirmationEmail`, `refresh`, `manage/2fa` | Identity's own. The app uses all but `refresh` and `manage/2fa` |

- Passwords: at least 12 characters, no composition rules (NIST SP 800-63B). 5 failed logins lock the account for 15 minutes.
- Sign-in keys (ASP.NET Core Data Protection) are stored in `data_protection_keys`, so a restart does not sign anyone out.
- With `SMTP_URL` set, `SmtpEmailSender` sends the emails. A failed confirmation or reset email is logged and the request still succeeds; the user can ask again. Without it, `LoggingEmailSender` logs confirmation links and reset codes in Development only. Identity sends a reset code only to a confirmed email; `create-user` confirms it, and a self-registered user confirms through the link (the account page resends it).
- `GET /api/auth/dev/mailbox/{email}` returns the latest message for an address (`{ kind, secret }`), so the e2e suite can follow a reset. It exists only when the environment is Development and `Auth:DevMailbox` is true (`Without<DevMailboxController>` in `Program.cs`), is anonymous, and is left out of the OpenAPI document.
- Every `token` call checks the security stamp. So a changed password ends the other sessions, and a confirmed email or a new permission reaches them, within one token lifetime (5 minutes). A password change keeps the session that made it (`RestrictIdentityApi` refreshes its cookie). The session itself is also checked every 5 minutes (`SecurityStampValidatorOptions` in `AuthSetup`).
- The rate limiter partitions by the connection IP. Behind a reverse proxy that is the proxy's IP until forwarded headers are configured.
- The Identity API stays a Minimal API group in `AuthEndpoints.cs`: Identity has no controller version. `AuthEndpoints.IdentityNames` names its endpoints for the OpenAPI document. A new Identity endpoint fails at startup until it has a name there.

### Access tokens

Issue #23, Phase 3. The auth side signs a JWT (JSON Web Token) with ES256, and the form side checks it with the public key. So the form side can check a user without the auth database, and cannot make a session. Diagram: [formapi-auth.svg](../Docs/formapi-auth.svg).

| Cookie | Path | Holds | Lifetime |
|---|---|---|---|
| `session` | `/api/auth` | The Identity session. The form side never receives it | 14 days, sliding |
| `access` | `/api` | The JWT: `sub` (user id), `tenant_id`, `permission`. No email, no name | The token 5 minutes, the cookie 14 days |

- **The cookie outlives its token on purpose.** An expired token still arrives, and the form side answers 401 with the type `/problems/session-expired` on every endpoint, public ones included (`UseAccessTokenCheck`). Read as a visitor instead, an owner would get 404 for their own private forms. No `access` cookie at all is a visitor.
- **Which scheme reads a request:** AuthApi has only Identity. FormApi has only `AccessToken` (`Api/AccessTokenAuth.cs`), which reads the `access` cookie. So no form endpoint accepts the session cookie, and none accepts a token in a header.
- **Checks:** issuer `form-builder-auth`, audience `form-builder-forms`, algorithm ES256 only, signature, and the lifetime with no clock skew, on `TimeProvider`.
- **Keys** (`FormBuilder.AuthApi/SigningKeys.cs`, table `signing_keys`): P-256, the private key encrypted with Data Protection. A key is made on demand, at the first token or key request that needs one. Every 30 days a new key is published 1 hour before it signs; validators reload the keys every 30 minutes. The old key stays published until its last token has expired, and is deleted a day later.
- **Published** at `/api/auth/.well-known/openid-configuration` and `/api/auth/.well-known/jwks`. FormApi reads them from `AUTH_URL` with the standard `ConfigurationManager`. Until the keys have loaded once, a request with a token gets 503, not 401: the token cannot be checked yet (`KeyDocuments.Loaded`).
- **The app** (`AuthService`) calls `token` at startup and a minute before expiry while the page is visible, because a beacon and an event stream cannot send a refused request again. `apiInterceptor` renews once on `/problems/session-expired`, shared by every request that failed at the same time, then sends them again. If `token` answers 401, an owner page goes to login and a public page goes on as a visitor. If the auth side does not answer, the session stays and the error shows.
- A copied token works until it expires. Logout removes the cookie but cannot recall a token.

### Who can call what

- **Secure by default.** A fallback policy requires a signed-in user on every endpoint, including URLs that match no endpoint (401 signed out, 404 signed in). An endpoint is public only with `[AllowAnonymous]` (or `.AllowAnonymous()` on the Minimal API routes that are left).
- **Public**: health, the OpenAPI document, `GET /api/auth/config`, `token`, `logout`, the two key documents, Identity's signed-out endpoints (a `Finally` convention in `AuthEndpoints` marks them), the five lists under `/api/public/`, everything under `/api/tenants/{tenant}/` ([public pages](#public-pages), 16 endpoints, 9 of them with a share token), and `GET /api/share-links/{token}`. Respondents have no account; the token is their key.
- **Owner endpoints have no tenant in the URL.** They take it from the access token, and answer 401 signed out.
- `EndpointAuthTests` reads the live route tables of both APIs. A new public endpoint must be added to its list, and every other endpoint must answer 401 signed out.

### Tenants

A tenant is an organisation (issue #21). The UI says "organisation". In the rest of this file, "the owner" of a row is its tenant, so any of the tenant's users.

- A user belongs to exactly one tenant (`asp_net_users.tenant_id`). All users of a tenant have the same rights: they create, edit and delete its form types and battery types, and read every answer. There are no roles.
- A new user without a tenant gets one, named after their email (`AuthDbContext.StampTimes`, because Identity's register endpoint creates the user itself). Only `just net-create-user email colleague` adds a user to an existing tenant.
- The tenant id is a claim in the session cookie (`FormBuilder.AuthApi/TenantClaims.cs`), so an ownership check needs no query. A session without the claim, from before tenants, is refused with 401 (`AuthSetup`). If a user can ever change tenant, update their security stamp, or the old cookie keeps the old tenant.
- `GET /api/auth/tenant` returns `{ name, users }`, each user as `{ id, email }`. The id is the `sub` of the access token, so the [change history](#change-history) can name who made an edit. `PATCH /api/auth/tenant` takes `{ name }` (required, at most 256 characters). Neither takes a tenant id. `GET /api/auth/me` holds `tenantName` for the header and `tenantId` for the share links.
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
- A public endpoint is an action of a `Public...Controller` with `[Route("api/tenants/{tenant:guid}/...")]`. `TenantRoutes.DescribeTenant` documents the `tenant` route value first.
- No public endpoint returns the name of a tenant: only its own users see it. A row holds its `tenantId`, because the links to open or rename it need it.
- **Without a link**, a visitor sees the public rows of all tenants in one list: `/forms` and `/batteries` in the app, `/api/public/` in the API (`forms`, `forms/counts`, `batteries`, `form-types/options`, `battery-types/options`; `Api/Controllers/PublicListsController.cs`). The query string and the rows are those of the list of one tenant. Creating and opening use the endpoints of the tenant of the row.
- `EveryTenant` reads one tenant database after the other, without a connection pool, and leaves out a tenant whose database does not answer. The time grows with the number of tenants, by about 15 ms each on a laptop. At most 4 of these requests run at once, 50 wait, and the next ones get a 429.
- A page reads the first `page * pageSize` rows of each tenant and merges them. The merge keeps the order of each database. Sorting again in .NET could repeat or lose a row between two pages, because it orders some text differently. A new sort field goes in `ListQueries.Sort` and in `PublicListsController.Order`.
- Share links from before issue #22 (`/take/<token>`) do not name the tenant. `GET /api/share-links/{token}` finds it, and the app redirects. It answers 404 for an unknown token and for a private form alike.

### Forms for phones without a connection

The mobile app keeps every open public form (issue #32, [Docs/mobile.md](../Docs/mobile.md#forms-without-a-connection)). `Api/Controllers/OfflineController.cs` has two endpoints for it. Both only read, need no account, and return what `GET .../by-token/{token}` and `.../commands` give to anyone: no answers column, no private or submitted form, no name of a tenant, no raw visitor id.

- `GET /api/public/offline` is the manifest, always complete, with an `ETag`. A form that is missing was submitted, deleted or made private. `unreadTenants` names the tenants whose database did not answer, so that a phone keeps their forms.
- `POST /api/public/offline/content` takes at most 100 types and 100 forms, each with the last `seq` that the phone has. An answer holds about 4 MB, small logs first. `later` names what did not fit, and `complete: false` marks a log that goes on. The first item always fits, so a phone never asks in a circle.
- A bug in a query looks like a database that does not answer: `EveryTenant` catches it, logs a warning and names the tenant in `unreadTenants`.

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
| Respondent rows of `command_log` | `entity_id` (the form), `seq` (0 or more), `command` (the event type as a command, `RespondentCommands`), `payload_json` (`jsonb`), `client_at`, `at` (server time), `visitor_id` (see [Visitor signature](#visitor-signature)). Unique `(entity_id, seq)` where `seq` is set; deleted with the form by a trigger. `db.RespondentLog` reads them (issue #31) | `Data/Entities.cs`, `TenantDbContext` |
| `GET .../forms/by-token/{token}/commands` | The log in `seq` order, for a respondent to resume. `?after=seq` returns only later events. After the submit, only the owner gets the whole log; anyone else gets just `CompleteForm` | `Api/Controllers/RespondentCommandsController.cs` |
| `GET /api/forms/{id}/commands` | The same log, for the owner's replay page | `Api/Controllers/RespondentCommandsController.cs` |
| `POST .../forms/by-token/{token}/commands` | Appends `{ commands: [{ seq, command, at, payload }] }`, then 204. The routes before issue #31 Phase 3 (`.../events`) answer 410 with "This page is out of date. Reload it to go on." (`OldFormEventsController`, outside the OpenAPI document). 404 for an unknown token, 409 after submit or when a `seq` already holds a different event | `Commands/Respondents/AppendRespondentCommands.cs` |
| `GET /api/forms/activity?limit=20` | The owner's forms with events, newest `server_at` first (`limit` 1 to 100), each with `commandCount`, `lastAt` and its newest 10 events, newest first. Forms without events are left out | `Api/Controllers/FormActivityController.cs` |
| Fold | Replays a log to the answers after each event. A copy of `fold` in `Frontend/forms/src/app/lib/respondent-commands.ts`; both run the cases in `testdata/respondent-commands.json` | `Data/FormEventFold.cs` |
| Submit check | Folds the stored log at submit and sets `forms.events_match` and `forms.event_gaps`. A mismatch logs a warning. It never blocks the submit | `FormEventCheck.RecordAsync` |

Several people can fill in one form at the same time. Their browsers number events alike, so the server keeps the first event for a `seq` and answers 409 to a different one. The browser then loads the events after its last stored `seq`, moves its own behind them and sends them again (`Frontend/forms/src/app/lib/merge-commands.ts`). The answer sent last wins.

The POST is idempotent. The client resends a failed batch with the same `seq` values, and `ON CONFLICT (entity_id, seq) DO NOTHING` skips the rows already stored. The insert selects from `forms ... WHERE submitted_at IS NULL`, so a submit that lands between the 409 check and the insert still blocks it. The same statement sets `forms.started_at` when it stores the first event; an empty batch, a resend or a rejected batch leaves it unchanged. The migration `AddFormStartedAt` backfilled it from the earliest `server_at`.

### Live updates

An open form hears about other people's changes through Server-Sent Events (issue #20).

`GET /api/tenants/{tenant}/forms/by-token/{token}/commands/stream` sends `changed` with `{ seq, submitted }`. The browser then loads the events with `?after=`, so a message never holds an answer and the [visitor access](#visitor-access) rules stay in one endpoint.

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
| Routing keys | `form.changed`, `tenant.notify` | Live signals, and emails to the users of a tenant. The live queues bind to `form.*`, so they get no `tenant.notify` |
| Queue `owner-email` | durable, bound to `tenant.notify` | See [Owner email](#owner-email) |
| Queue `live.<host>.<id>` | exclusive, auto-delete, no acks | Each instance holds different streams, so each needs its own copy. The queue goes away with the instance |
| Message | `{ "tenantId", "formId", "seq", "submitted" }` | No answers |

- Requests never wait for the broker. A background service publishes from a buffer of 1000 signals; a full buffer drops the oldest and logs it.
- While the broker is down, writes succeed and browsers on the same instance still get their signals. Browsers on other instances catch up on their 30 s load, or at once when the broker is back: each instance then tells all its open pages to look.
- A submit sends two messages: a signal (`form.changed` with `submitted: true`) from that buffer, and a `tenant.notify` from the outbox for the [owner email](#owner-email). A lost signal costs at most 30 s, a lost email is never repaired.
- `FormBuilder.Common/RabbitMqService.cs` is the base of every service that uses the broker. Each has its own connection, and reconnects every 2 s by its own loop. The client's automatic recovery does not cover a broker that is down when the API starts.

To watch a message move: run `just dev` and `just net-dev-second`, open http://localhost:15672, then Queues. There is one `live.*` queue per API. Change an answer in an open form and see the message rate of both queues.

Last `just sync-bench`: p95 8.7 ms on one instance, 16.3 ms across two through RabbitMQ (target 500 ms). `Frontend/e2e/live-sync.spec.ts` times it from one browser to another.

### Owner email

Every user of the tenant that owns a form gets an email with a link to the results when it is submitted. It is one message with several recipients, so a retry never reaches only some of them. If the mail server refuses some of the addresses, that is logged and not tried again, because the others have the email. Nothing repairs a lost email, unlike a lost signal. So the message goes through an outbox: a table that stores it in the same SQL statement as the submit. This needs `RABBITMQ_URL`; without it no row is written and no email goes out.

| Step | Where |
|---|---|
| 1. The submit writes a `tenant.notify` row to `outbox_messages`: `{ tenantId, subject, text, link }` | `Commands/Forms/SubmitForm.cs` |
| 2. The submit wakes the dispatcher for its tenant. It publishes the row, waits for the broker's confirm, then sets `published_at` | `Messaging/OutboxDispatcher.cs` |
| 3. The exchange sends it to `owner-email` | `FormBuilder.Common/Topology.cs` |
| 4. A worker in AuthApi looks up the users of the tenant, sends the email, commits its `processed_messages` row, then acks. It knows nothing about forms | `FormBuilder.AuthApi/OwnerEmailWorker.cs` |

Every FormApi instance runs a dispatcher, and every AuthApi instance a worker. `FOR UPDATE SKIP LOCKED` gives each dispatcher other rows, and the workers share one queue.

| When this fails | What happens |
|---|---|
| The broker is down | Submits succeed. Their rows wait in the outbox and go out when it is back |
| An API stops before it published | The sweep of another instance finds the row within 60 s (`Outbox:SweepSeconds`) |
| A tenant database is down or does not answer | The next sweep tries it again. The other tenants go on |
| A crash after the confirm, before `published_at` | The message is published again. `processed_messages` stops a second email |
| A worker stops before its ack | The broker gives the message to another worker |
| Sending fails | The broker waits 10, 20, 30, then 40 s between attempts. After 5 failures the message moves to `owner-email.dead` |
| A message cannot be read, or does not name its tenant | It moves to `owner-email.dead` at once |
| The tenant has no users | No email. The message is acked |
| The form was deleted after the submit | The email still goes out, and its link shows "not found" |

- A sweep visits every tenant, one after another, at the start, after a lost broker connection and every 60 s. A new submit goes first. Once an hour the sweep also deletes the old outbox rows, and each worker the old `processed_messages` rows.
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
- The state belongs to no owner, so `OwnedBy` does not apply. It needs the permission `broker.read`, which the auth side puts in the session of everyone in `Broker:Admins`. A listed email counts only once it is confirmed, because anyone can register with another person's address. A change reaches an open session within 5 minutes.
- `canSeeBroker` in `GET /api/auth/me` decides whether the sidebar shows the link.
- 403 for anyone else, 404 without `RABBITMQ_URL`, 503 when RabbitMQ does not answer or refuses the login. Its user needs the `monitoring` tag.
- RabbitMQ collects statistics every 5 s, so a new connection can lack its name for a moment.
- RabbitMQ does not report which exchange a channel publishes to. The diagram draws that line only when the app has one exchange.

### Server events

Since issue #31 the server's own events are the command rows of the form, without a `seq`.

| Row | Written when | Where |
|---|---|---|
| `CreateForm` | An owner or a visitor creates a form. The slot forms of a battery have none: the battery's `CreateBattery` row covers them | `CommandAudit` |
| `SubmitForm` | The submit succeeds, with or without a browser log. At most one per form: the submit is one conditional `UPDATE` | The same SQL statement as the update in `SubmitForm` |

- They have no `seq`, because the browser numbers its own events from 0, so `db.RespondentLog` leaves them out. The fold, the replay, the resume, the activity page, the event limit and `started_at` use respondent rows only.
- `CompleteForm` means the respondent pressed Complete. A `SubmitForm` row means the server stored the answers. A `CompleteForm` without a `SubmitForm` points to a failed submit.
- A browser cannot send `created` or `submitted` (400).

### Visitor signature

Every visitor and respondent row of `command_log` stores `visitor_id`: a random id for the browser that caused it (issue #19). It shows the owner whether one browser or several worked on a form.

| Piece | What it does | Where |
|---|---|---|
| Cookie `visitor` | A random UUID. Set by the first write that records an event, never by a read. `HttpOnly`, `SameSite=Strict`, `Secure` outside Development, 180 days without renewal | `Data/VisitorIdentity.cs` |
| Column `command_log.visitor_id` | The UUID from the cookie. Null on owner rows and on events from before the migration `AddFormEventVisitor` | `CommandAudit`, and the SQL in `AppendRespondentCommands` and `SubmitForm` |
| Field `visitor` in the API | 8 hex characters of SHA-256 over a scope and the visitor id. The scope is the tenant id for the owner (`/forms/{id}/commands`, `/forms/activity` and `/command-log`) and the form id for a respondent (the share-token log), so codes from the two cannot be matched | `VisitorIdentity.Code`, `RespondentCommandDto` |
| Field `mine` in the API | True when this browser caused the event. The history panel names the users "You", "User 2" from it (`Frontend/forms/src/app/lib/history-users.ts`) | `RespondentCommandDto` |

- A new visitor or respondent write to `command_log` must set `visitor_id` from `VisitorIdentity.GetOrCreate()` (`CommandAudit` does it for an audited command). `just events-report` counts the rows without one; the target is 0.
- Never return the raw id. The code differs per tenant, so two tenants cannot match their visitors.
- It is not the session and grants no access. Anyone can delete the cookie for a new id, so do not use it for limits or "one response per person".
- It identifies a browser, not a person. A shared computer gives one code to several people. A private window or a second device gives one person a second code. A browser that blocks cookies gets a new code on every request.
- Signed-in users get the same kind of signature. The account is not stored on the event.
- Pages where a visitor starts, creates or answers a form show `app-recording-notice`.

### Limits

`RespondentLimits` in `Api/Requests.cs`:

| Limit | Value | Error |
|---|---|---|
| Commands per batch | 500 | 400 validation problem on `commands` |
| Commands per form | 5000 | 400 problem |
| Payload size | 7 MB: a file of 5 MB as base64 text | 400 validation problem on `commands[i].payload` |
| Payloads of one form together | 50 MB, checked only when a payload over 64 KB arrives | 400 problem |
| Submit body | 60 MB (`SubmitBytes`) | 413 |
| Commands | `StartForm`, `ChangeAnswer`, `ChangePage`, `JumpTo`, `CompleteForm`, `OpenForm`, `CloseForm` | 400 validation problem on `commands[i].command` |

The browser keeps to the limits before it sends (`lib/answer-limits.ts`, `BATCH_CHARS` in `lib/command-buffer.ts`): see [survey-json.instructions.md](../.github/instructions/survey-json.instructions.md#large-answers). `GET /api/forms/activity` leaves the content of a payload over 8 KB in the database and returns the file names.

Payload shapes are in [survey-json.instructions.md](../.github/instructions/survey-json.instructions.md#form-event-log). To add a respondent command, follow [add-respondent-command.prompt.md](../.github/prompts/add-respondent-command.prompt.md).

`events_match` is null when the form has no log (it started before issue #15). `event_gaps` counts missing `seq` values, which means a lost batch. `just events-report` prints both as rates; the target is 0% for each. It also prints the events without a [visitor signature](#visitor-signature) and the forms with events from more than one browser.

## Database contexts

Each tenant has its own database (issue #22). The auth database holds the users and the names of the tenants, and the catalog lists the tenant databases (issue #23).

| Context | Tables | Used by |
|---|---|---|
| `AuthDbContext` (auth database) | `tenants` (names), `asp_net_*`, `data_protection_keys`, `processed_messages`, `signing_keys` | Identity, `/api/auth/tenant`, `me`, `token`, `OwnerEmailWorker` |
| `RegistryDbContext` (catalog) | `tenants` (ids and `provisioned_at`), `old_share_links` | `UseCurrentTenant`, `TenantProvisioner`, the public lists, old share links |
| `TenantDbContext` | `form_types`, `forms`, `battery_types`, `batteries`, `command_log`, `outbox_messages` | every other endpoint, `OutboxDispatcher` |

- `AuthDbContext` is on `form_builder_auth` (or `AUTH_DB_NAME`), with at most 10 connections per pool. `RegistryDbContext` also holds the migrations of the catalog. Its old auth tables are gone since issue #23 phase 5 (`DropAuthTables`).
- Both have a `tenants` table with the same ids. The auth side adds a row at a registration. The form side adds one at the first signed-in request that needs the tenant database (`TenantProvisioner.RegisterAsync`, `ON CONFLICT DO NOTHING`): the session proves that the auth side made it. So the public page of a new organisation answers 404 until one of its users opens the app.
- Never join two contexts, and do not expect one transaction to cover both. PostgreSQL cannot do either across databases. Query one, then the other, as `OwnerEmailWorker` does.
- Add a table to one context (a `DbSet`, which gives it its name), then to the list in `SchemaTests`.
- Every type in a tenant database has the same `tenant_id`. Filter on it all the same (`OwnedBy`, `PublicIn`, `ReachableIn`): if a request ever gets the wrong connection, the filter answers 404 instead of another tenant's data.

### A database per tenant

The catalog is `form_builder_catalog` (or `DB_NAME`), and each tenant has `tenant_<id>` on the same server. The database user needs the `CREATEDB` right.

| Part | What it does | Where |
|---|---|---|
| Connection | `TenantDbContext` connects to the database of `CurrentTenant`, at most 5 connections per pool, closed after 10 s idle. The name comes only from the id | `Database.TenantConnectionString`, `Program.cs` |
| Work outside a request | `scopes.CreateTenantScope(id)` makes a scope for one tenant. `TenantDbContext` throws in a scope without a tenant | `Data/CurrentTenant.cs` |
| New tenants | The first signed-in request that needs the database adds the tenant to the catalog. `TenantProvisioner` creates and migrates the database of each tenant with a null `tenants.provisioned_at`, at the first request that needs it and every 5 s. After a failure it tries again. An advisory lock in the catalog makes a second API instance wait | `Data/TenantProvisioner.cs` |
| Until it is ready | Every action that takes a `TenantDbContext` or the `CommandDispatcher` answers 503 with the type `/problems/setting-up`. The session, the account and health work. The app shows "Setting up your organisation" and asks again each second, for 30 s | `UseCurrentTenant`, `api/http.ts` |
| `just net-migrate` | One line per database. A tenant that fails does not stop the others, and the command then exits with 1. A ready tenant whose database is gone is a failure: an empty new one would hide the loss | `Database.MigrateAsync` |

- Never call `MigrateAsync` in a request: it creates a missing database.
- Take `TenantDbContext` as an action parameter, never in a controller's constructor or through another service. The 503 check looks at the action's parameters (`EndpointAuthTests.Controllers_take_their_services_as_action_parameters`).
- `just events-report` and `just mq-report` read every tenant and print a total. They exit with 1 when a database cannot be read.
- A tenant database has no default for `form_types.is_public`. Raw SQL must name that column; the app always does.
- `old_share_links` holds the forms and batteries from before issue #22, and nothing adds to it. So `/take/<token>` without a tenant works only for those. Every newer link names its tenant.
- `just register-bench` (2026-12-15, 4 cores, with the auth database): p95 1.1 s from registration to the first form type, and 2.5 s with 20 registrations at once. About 1 s of each is the wait before the app asks again.
- Connections: the server allows 100, and each tenant in use needs at least one on each API instance. `just connection-bench` (2026-12-13, two instances): 6 tenants use at most 16 at a normal pace and 49 under full load. 40 tenants that each send a request every 30 s use at most 50. 40 tenants that are all busy within the same 10 s use 85, and 92 with the auth database (2026-12-15; the target is at most 95). Before there are more than that, add PgBouncer or raise `max_connections`.

### Data from before issue #22

Before issue #22, every tenant was in `questionnaire_db`. The app no longer reads that database, and the command that copied it is gone. On a machine that still has data there, `just dev` starts with an empty catalog. To copy the data:

1. Go to commit `1420559`, the last one with the command.
2. Follow "From one database to a database per tenant" in this file, as it is in that commit. `just net-split-tenants` must end with `0 differences.`
3. Come back to the latest commit and run `just net-migrate`.

### Users from before the auth database

Before issue #23 phase 2, the users, the names of the tenants and the keys were in the catalog. Phase 5 drops them there (migration `DropAuthTables`: the `asp_net_*` tables, `data_protection_keys`, `processed_messages`, and `name` and `updated_at` of `tenants`). Down brings back only empty tables.

AuthApi's `migrate` stops with "The users are still only in the catalog" while the catalog has users and the auth database none (`OldCatalogUsers`). `just net-migrate` and `just dev` run it before FormApi's `migrate`, so the drop never runs before the copy. The Docker form image migrates without waiting for AuthApi: start it on such a catalog only after the copy.

On a machine where the users were copied (phase 2):

1. Stop both APIs. If they ran with RabbitMQ, first wait until `just mq-report` shows 0 unpublished.
2. Back up the catalog: `docker compose -f Backend/docker-compose.yml exec -T db pg_dump -Fc -U questionnaire_user form_builder_catalog > Backend/backups/catalog.dump`.
3. `just net-migrate`. The catalog line says `1 migration applied`.

On a machine where they were never copied, the copy command is gone:

1. Go to commit `a6b5328`, the last one with it.
2. Stop the API, back up the catalog as above, and run `just net-split-auth`. It must end with `0 differences.`
3. Come back to the latest commit and follow the steps above.

### Back up and restore one tenant

`<tenant>` is its id, its name or the email of one of its users. A backup is a `pg_dump` file in `Backend/backups/`. It holds answers, so only you can read it, and git ignores the folder.

- A restore fills a new database and then swaps the names. The old database stays as `tenant_<id>_<time>`. The command prints that name. Drop it when the restore is right.
- It refuses the backup of another tenant. A broken file changes nothing.
- The API can stay up. Each connection that it has open to the old database fails once with a 500, at most 5 per instance.
- Users and the name of the tenant are in the auth database, so a backup does not hold them and a restore does not change them. Back up the auth database and the catalog with `pg_dump` as well.

## Migrations

| Context | Folder | Database |
|---|---|---|
| `auth` | `FormBuilder.AuthApi/Migrations` | the auth database |
| `registry` | `Data/CatalogMigrations` (`RegistryDbContext`) | the catalog: `tenants` and `old_share_links` |
| `tenant` | `Data/TenantMigrations` | each tenant |

`SchemaTests` fails if a model has a change without a migration. Tenants migrate one after another, so for a time some have the new schema and others do not: add columns first, and remove old ones in a later release.

Table, column, key and index names come from `UseSnakeCaseNamingConvention` (`EFCore.NamingConventions`), set in `OnConfiguring` of every context: tables `form_types`, `forms`, `battery_types`, `batteries`, `command_log`, and names such as `pk_forms`, `ak_forms_share_token`, `fk_forms_form_types_form_type_id`, `ix_forms_form_type_id`. Write a rename migration as raw SQL, because EF would drop and rebuild the keys. `SchemaTests` checks that the names in a new catalog and a new tenant database match the models.

## Tests

`tests/FormBuilder.Tests/` is one xUnit project. `just net-test` runs it, and `just net-coverage` adds a per-file line coverage table.

How the harness works (`Infrastructure.cs`):

- `PostgresFixture` starts one `postgres:16-alpine` container through Testcontainers and runs the `migrate` command of each API.
- `ApiHosts` runs AuthApi and FormApi in memory. Its clients send `/api/auth/*` to AuthApi and the rest to FormApi with one cookie jar, as the proxy does, and FormApi reads the keys from that AuthApi. `WithWebHostBuilder` derives both hosts with more settings (each reads its own); `WithForm` derives another FormApi next to the same AuthApi. `AuthStopped` makes AuthApi answer nothing, to clients and to FormApi. Every class in the `db` collection shares it, so those classes run one after another.
- `ApiTest` is the base class for API tests. `PostgresFixture` also creates one tenant with one owner (`TenantId` and `OwnerId`, fixed) and logs in once. `ApiTest.Client` is signed in as that owner and `Anonymous` has no session; `Fx.OwnerClient(hosts)` does the same on derived hosts. These clients send the session cookie to every URL and an access token that they renew through the same host every 4 minutes (`PostgresFixture.SessionClient`), as the app does. `LogIn` also asks for a token after a successful login. Before each test it truncates the app tables and deletes every user but the owner, so the cookie stays valid. It provides `Register`, `LogIn`, `SignedInClient`, `Seed` (form types and battery types get the fixture owner), `Body`, `Patch`, `PostJson`, `NewType`, `JsonEquals`, `AddStray` (types of another tenant in the same database, which the tenant filter must hide), and the problem assertions `Errors`, `AssertProblem` and `AssertUnreadableBody`. `FixedTime` and `MovableTime` are `TimeProvider`s for tests.
- `Db(tenant)` is the database of a tenant, by default the fixture tenant. `SignedInClient` waits until the database of the new tenant is ready. A test that registers by hand must call `Fx.ProvisionAsync(tenant)` or expect a 503.
- Pure unit test classes take no base class and need no database.

| File | Classes | Covers |
|---|---|---|
| `AccessTokenTests.cs` | `AccessTokenTests` | access tokens: a valid one signs in; expired, not yet valid, wrong key, wrong audience or issuer, `alg: none`, HMAC and garbage are 401 `session-expired` on owner and public endpoints; an owner with an expired token gets 401, not 404, for a private form; the session cookie and a bearer header are refused on the form side; cookie flags and token claims (no email); `token` without a session; logout removes both cookies; a changed password ends another session within one token lifetime; a standard validator reads the published keys; key rotation; the private key is encrypted |
| `AuthTests.cs` | `AuthTests` | register, login cookie flags, `me`, logout, wrong password, lockout, bearer login refused, password rules, registration off, `config`, rate limit, keys in the database, `create-user`, reset code only to confirmed emails, confirm then reset through the dev mailbox, the mailbox only in Development and not in OpenAPI, `LoggingEmailSender` never logs secrets outside Development |
| `EndpointAuthTests.cs` | `EndpointAuthTests` | the anonymous endpoints of both APIs equal an explicit list, all 27 endpoints about forms and every signed-in auth endpoint answer 401 signed out, all 9 share-token endpoints reach their handler, every public endpoint about forms names its tenant, 401 is a problem, unknown routes, only infrastructure routes are Minimal APIs, controllers take no constructor services, `/api/dev/broker` does not exist in Production |
| `BoundaryTests.cs` | `BoundaryTests`, `EndpointWriteTests` | FormApi references neither AuthApi nor Identity, AuthApi does not reference FormApi, Common references neither; no endpoint calls an EF Core write (read from the IL), and the same scan finds the writes of the handlers |
| `ContainerTests.cs` | `ScopeValidationTests`, `ContainerTests` | a singleton that holds a scoped service and a scoped service from the root scope throw, registered in the collection or in a module; both APIs run on Autofac with that check; every service of the project resolves, with and without `RABBITMQ_URL` and `SMTP_URL` |
| `AuthStoppedTests.cs` | `AuthStoppedTests` | with AuthApi stopped: a visitor opens, fills in and submits a form; an owner works until the token expires and then gets 401, not visitor answers; a FormApi started without AuthApi serves visitors and answers 503 to owners until it has the keys |
| `OwnershipTests.cs` | `OwnershipTests` | a user of another tenant gets 404 on each owner row and endpoint, lists show only own rows, no linking another tenant's types, tenant set from the session, rows of another tenant in the same database hidden, `Cli.RunAsync` |
| `FormStreamTests.cs` | `FormStreamTests` | live stream: first seq, signals per form after an append and a submit, many writers at once, none for a resend, a 409 or a refused submit, 204, 404, 503, pings, API shutdown, merged signals |
| `RabbitMqTests.cs` | `RabbitMqTests` | two API instances on one broker: signals cross, also for two tenants and never into the stream of the other, the broker stops and comes back, no broker at start, full buffer, unreadable message |
| `OwnerEmailTests.cs` | `OwnerEmailTests` | the email about a submit: outbox row only for a successful submit and only with a broker, repeated message, retry, 5 failures and unreadable messages to the dead-letter queue, a worker that stops before its ack, two workers, 100 submits through a crash, two tenants on two instances, a submit while AuthApi is stopped emailed when it is back, the sweep, a submit wakes its own tenant only, a tenant database that is down or does not answer, cleanup of every tenant after 7 days, dev mailbox |
| `BrokerTests.cs` | `BrokerTests` | `GET /api/broker` on a real broker: connections, channels, queues, bindings and settings, who may see it, a permission that reaches an open session, no broker, broker down, wrong login, the management address |
| `TenantTests.cs` | `TenantTests` | two users of one tenant: edit and delete each other's types, same answers everywhere, `create-user` with a colleague, tenant name and users (id and email), rename and its messages |
| `CommandLogTests.cs` | `CommandLogTests` | the change history: a row per create, update and delete of every kind with the exact changes, `formJson` as sizes, answers and metrics by name only, no row for a 404, 400 or a save that changes nothing, rollback when the log row cannot be written, one more SQL statement per PATCH, each user named, another tenant sees nothing, filters, order, search, paging, validation; every command writes a row; the kind filter (owner, visitor, respondent) with browser codes and no answers or raw ids; visitor renames |
| `SmtpEmailTests.cs` | `SmtpEmailTests` | emails through a Mailpit container: confirmation link that works, reset code and link, owner email to several users, one refused address, mail server down |
| `TenantDatabaseTests.cs` | `TenantDatabaseTests` | a database per tenant, each test with its own catalog: two new tenants in two databases, two first requests of a new tenant at once on two instances (one row, one database, no public page before), 503 until ready on each of the 41 endpoints that read tenant data, on a command endpoint and on a controller action, trying again after a failure, two instances at once, `migrate` with a tenant that fails, the first request of a user from `create-user` |
| `TenantUrlTests.cs` | `TenantUrlTests` | the 9 share-token endpoints answer 404 under the URL of another tenant, an unknown tenant, the public name is never an email address, old links find their tenant |
| `OfflineEndpointTests.cs` | `OfflineEndpointTests` | the manifest and the content for phones: only open public forms, `ETag` and 304, a tenant that does not answer, the same definition and log as the endpoints of one form, sizes and parts, request checks |
| `SharedFormTests.cs` | `SharedFormTests` | a visitor opens and submits any form from the list, the token leaves the list at the submit, a known token shows submitted answers only to the owner, only the owner opens a form by id, only the owner receives prior answers |
| `PrivateFormTypeTests.cs` | `PrivateFormTypeTests` | public and private types, for a visitor and a user of another tenant: the 9 share-token endpoints, creating, options, lists, batteries with a private form, switching a type with existing, open and submitted forms, moving a form to a private type, bad values; colleagues fill in private forms |
| `VisitorWriteTests.cs` | `VisitorWriteTests` | visitors create, rename and complete forms and batteries; owner of the result, no prior answers, type options, no delete, no type writes, owner rows cannot be renamed by token, the shared limit that does not block login |
| `PublicInstanceTests.cs` | `PublicInstanceTests` | the public lists of one tenant: all statuses, no rows of other tenants, slot order, blank answers, only the tokens of open forms, the same for its own users, rows of another tenant in the same database hidden |
| `FormTypeTests.cs` | `FormTypeTests` | `/api/form-types` CRUD, field order, validation problems, no-op PATCH keeps `updatedAt`, CORS |
| `FormTests.cs` | `FormTests` | `/api/forms` CRUD, by-token, submit (snapshot, 409 on resubmit, concurrent submits), prior answers, ISO 8601 datetime output |
| `FormListTests.cs`, `BatteryListTests.cs`, `TypeListTests.cs` | the same names | paging, every sort in both directions, the tie-break, filters, special characters in `search`, bad values, rows of other owners never counted, visitors get no answers |
| `BatteryTests.cs` | `BatteryTypeTests`, `BatteryTests` | battery types, battery create with ordered slots, `isComplete`, by-token, delete behaviour, two SQL queries per list |
| `ContractTests.cs` | `ContractTests` | contract edge cases: 404 problems on every resource, malformed JSON, a body or query that cannot be read is a plain 400 (also on AuthApi), a body is read by its JSON content type and anything else is 415, OpenAPI documents of both APIs (typed schemas, match the committed files, naming each operation that differs), non-GUID ids, PATCH type swap, name trim and length, submit without answers, frozen snapshot, battery slot type validation, newest-first lists, CORS rejection |
| `FormEventTests.cs` | `FormEventTests` | the three event endpoints (order, 404, 409, idempotent resend, validation problems, limits, cascade delete), `started_at` (set by the first stored event, not by empty or rejected batches) and the submit check (match, mismatch, gaps, no log) |
| `FormServerEventTests.cs` | `FormServerEventTests` | the `CreateForm` and `SubmitForm` rows of a form: one per submit, also under concurrency, kept out of the respondent log and the activity, `created` and `submitted` refused from a browser |
| `RespondentCommandTests.cs` | `RespondentCommandTests` | issue #31: a batch is one row per event, resends and taken `seq`s, the submit and visitor create rows, a deleted form takes its answers with it, the copy migration and the refill on rolling back `DropFormEvents`, the old `.../events` routes answer 410 |
| `FormEventVisitorTests.cs` | `FormEventVisitorTests` | the visitor signature: every respondent command and visitor create, one per browser, kept by a resend and a sign-in, cookie flags, invalid cookies, the owner's codes, raw id never returned |
| `FormActivityTests.cs` | `FormActivityTests` | `GET /api/forms/activity`: grouping and order, exact fields, the 10-event cap, forms without events, `limit` and its validation message, owner scoping |
| `PdfTests.cs` | `QuestionResolverTests`, `PdfEndpointTests` | answer formatting (Yes/No, lists, objects), choice matching, date format, file name, the PDF endpoint |
| `OldCatalogUsersTests.cs` | `OldCatalogUsersTests` | `DropAuthTables` on a catalog from before the auth database keeps its tenants and old links; AuthApi's `migrate` stops while the users are only in the catalog; a migrated catalog, or none, passes |
| `SchemaTests.cs` | `SchemaTests` | a new auth database, catalog and tenant database have exactly the tables and names of their models, the name and pool of the auth database, cascade rules, a tenant with users cannot be deleted, `TimeProvider` timestamps, constraints |
| `UnitTests.cs` | `RequestTests`, `ApiJsonTests`, `BatteryDtoTests`, `FormEventFoldTests`, `CommandTests` | `[NotBlank]` and `RequestText`, datetime output, JSON round trip, `GetUtcNowMicros`, `BatteryDto` slot order, `FormEventFold` against the shared fixtures; the dispatcher (behaviour order, missing handler), exactly one handler for every command, logging outside the audit, the duration metric, `CommandHttp` mapping to the same problems |
