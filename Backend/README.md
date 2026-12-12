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
| Names | Snake case tables and columns from `UseSnakeCaseNamingConvention`. Identity's own table and index names are renamed by hand (`asp_net_users`, ...) | `AppDbContext.OnConfiguring`, `AppDbContext.OnModelCreating` |
| Auth | See [Authentication](#authentication) | `Auth/` |

The Angular app is the only client. A contract change updates the backend, the Angular service and its spec, and the e2e seeds (`Frontend/e2e/`) together.

## Commands

Run from the repo root.

| Command | What it does |
|---|---|
| `just dev` | Start Postgres, apply migrations, then run the API on :8000 and Angular on :4200 |
| `just net-dev` | Start the API on `http://0.0.0.0:8000` |
| `just net-migrate` | Apply EF migrations. Prints a warning when form types or battery types have no owner |
| `just net-test` | Run all tests (starts a throwaway Postgres with Testcontainers; needs Docker) |
| `just net-coverage` | Run all tests with line coverage and print a per-file table (`scripts/coverage.py`) |
| `just net-migration Name` | Add an EF migration |
| `just net-create-user email` | Create a user with a confirmed email (asks for the password without echoing it), and give them every form type and battery type that has no owner. Use it when registration is off, and once on a database from before accounts |
| `just events-report` | Event log reliability on the dev database: mismatch and gap rates over submitted forms with a log, then the latest 10 problem forms |
| `docker compose -f Backend/docker-compose.yml --profile api up -d --build` | Run Postgres and the API image (`Dockerfile`) in Docker instead of `dotnet run` |

## Configuration

Environment variables:

| Variable | Default |
|---|---|
| `DB_HOST`, `DB_PORT`, `DB_NAME`, `DB_USER`, `DB_PASSWORD` | the local docker-compose database |
| `CORS_ALLOWED_ORIGINS` | `http://localhost:4200` (comma separated) |
| `ConnectionStrings__Default` | overrides all `DB_*` values |
| `Auth__AllowRegistration` | `false` (`true` in `appsettings.Development.json`) |
| `Auth__RateLimitPerMinute` | `10` requests per IP per minute to login, register and forgotPassword (`120` in `appsettings.Development.json`, because the e2e suite signs in more often than that from one address) |
| `Auth__PublicStartsPerMinute` | `10` public forms started per IP per minute |
| `Auth__DevMailbox` | `false` (`true` in `appsettings.Development.json`). Development only: maps `GET /api/dev/mailbox/{email}` |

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
- No mail provider yet. `LoggingEmailSender` logs confirmation links and reset codes in Development only. Identity sends a reset code only to a confirmed email; `create-user` confirms it, and a self-registered user confirms through the link (the account page resends it).
- `GET /api/dev/mailbox/{email}` returns the latest message for an address (`{ kind, secret }`), so the e2e suite can follow a reset. It exists only when the environment is Development and `Auth:DevMailbox` is true, is anonymous, and is left out of the OpenAPI document.
- The rate limiter partitions by the connection IP. Behind a reverse proxy that is the proxy's IP until forwarded headers are configured.
- `AuthEndpoints.IdentityNames` names Identity's endpoints for the OpenAPI document. A new Identity endpoint fails at startup until it has a name there.

### Who can call what

- **Secure by default.** A fallback policy requires a signed-in user on every endpoint, including URLs that match no endpoint (401 signed out, 404 signed in). An endpoint is public only with `.AllowAnonymous()`.
- **Public**: health, the OpenAPI document, `GET /api/auth/config`, Identity's signed-out endpoints (a `Finally` convention in `AuthEndpoints` marks them), the 4 [visitor](#public-forms) endpoints (`GET /api/forms`, `GET /api/forms/{id}`, `POST /api/forms/{id}/responses`, `GET /api/batteries`), and the 6 share-token endpoints (`forms/by-token/*`, `batteries/by-token/*`). Respondents have no account; the token is their key.
- `EndpointAuthTests` reads the live route table. A new public endpoint must be added to its list, and every other endpoint must answer 401 signed out.

### Ownership

- `form_types.owner_id` and `battery_types.owner_id` reference `asp_net_users` (cascade on delete). A form belongs to the owner of its type, a battery to the owner of its battery type.
- Every owner query goes through `OwnedBy(user)` in `Api/Ownership.cs`. Another owner's row answers 404, exactly like a missing one. It is not a global query filter, because the share-token endpoints serve respondents.
- Create sets the owner from the session. Deploying a form, moving a form to another type, listing form types in a battery type, and deploying a battery accept only the caller's own types; another owner's type reads as "does not exist".
- `owner_id` is nullable only for rows made before accounts existed. Nobody sees them until `just net-create-user` claims them, and `just net-migrate` reports how many there are. It stays nullable so that migrating an old database never fails.

## Public forms

Issue #17 lets visitors without an account browse, preview and complete forms. The owner chooses which ones: `forms.is_public` is false by default, and `isPublic` on `POST` or `PATCH /api/forms` changes it.

| Endpoint | Returns |
|---|---|
| `GET /api/forms` | Signed in: own forms. Signed out: the forms of every owner, private ones, battery slots and public responses too, as `FormDto.ForVisitor` |
| `GET /api/batteries` | The same rule, as `BatteryDto.ForVisitor` |
| `GET /api/forms/{id}` | The owner gets everything. Anyone else gets `FormDto.ForVisitor` of a public form. A private form looks like a missing one: 401 signed out (an owner whose session ended goes to login), 404 signed in |
| `POST /api/forms/{id}/responses` | 201 `{ shareToken }` of a new form with the same type and name as the public form, marked `is_public_response`. 404 for a private form |

- `ForVisitor` keeps the shape of the DTO and blanks what a visitor must not see: every `shareToken` (battery slots too) is the empty GUID, and `answers`, `metrics` and `surveyJsonSnapshot` are `{}`. `formType.formJson` is `{}` unless the form is public. The share token reads and writes the answers, so a new secret field on these DTOs must be blanked there too.
- The **name and status of every form and battery are public**. `is_public` decides only who can open and start a form. The deploy pages tell owners not to enter a person's name. Forms and batteries whose type has no owner are left out.
- A form holds one response, so each visitor gets a separate copy with a token only they receive. After that they use the ordinary share-token endpoints.
- A public response gets no prior answers, and its answers never pre-fill another form.
- Battery slots and public responses cannot be public (`Form.CanBePublic`, sent as `canBePublic`).
- Making a form private stops new starts. A response already started can still be submitted.
- Starts have their own limit per IP (`Auth:PublicStartsPerMinute`), so a visitor who reaches it can still sign in.

## Form event log

Issue #15 records what a respondent does while they fill in a form, so the owner can replay it later. The design is event sourcing for one feature: `forms.answers_json` stays the source of truth, and the log sits next to it.

| Piece | What it is | Where |
|---|---|---|
| Table `form_events` | `id`, `form_id` (cascade delete), `seq` (0 or more), `type` (max 32), `payload_json` (`jsonb`), `client_at`, `server_at`. Unique `(form_id, seq)` | `Data/Entities.cs`, `AppDbContext` |
| `GET /api/forms/by-token/{token}/events` | The log in `seq` order, for the respondent to resume | `Api/FormEventEndpoints.cs` |
| `GET /api/forms/{id}/events` | The same log, for the owner's replay page | `Api/FormEventEndpoints.cs` |
| `POST /api/forms/by-token/{token}/events` | Appends `{ events: [{ seq, type, at, payload }] }`, then 204. 404 for an unknown token, 409 after submit | `Api/FormEventEndpoints.cs` |
| `GET /api/forms/activity?limit=20` | The owner's forms with events, newest `server_at` first (`limit` 1 to 100), each with `eventCount`, `lastAt` and its newest 10 events, newest first. Forms without events are left out | `Api/FormActivityEndpoints.cs` |
| Fold | Replays a log to the answers after each event. A copy of `fold` in `Frontend/src/app/lib/form-events.ts`; both run the cases in `testdata/form-events.json` | `Data/FormEventFold.cs` |
| Submit check | Folds the stored log at submit and sets `forms.events_match` and `forms.event_gaps`. A mismatch logs a warning. It never blocks the submit | `FormEventCheck.RecordAsync` |

The POST is idempotent. The client resends a failed batch with the same `seq` values, and `ON CONFLICT (form_id, seq) DO NOTHING` skips the rows already stored. The insert selects from `forms ... WHERE submitted_at IS NULL`, so a submit that lands between the 409 check and the insert still blocks it. The same statement sets `forms.started_at` when it stores the first event; an empty batch, a resend or a rejected batch leaves it unchanged. The migration `AddFormStartedAt` backfilled it from the earliest `server_at`.

Limits (`FormEventLimits` in `Api/Requests.cs`):

| Limit | Value | Error |
|---|---|---|
| Events per batch | 500 | 400 validation problem on `events` |
| Events per form | 5000 | 400 problem |
| Payload size | 64 KB | 400 validation problem on `events[i].payload` |
| Event types | `started`, `value_changed`, `page_changed`, `jumped`, `completed`, `opened`, `closed` | 400 validation problem on `events[i].type` |

Payload shapes are in [survey-json.instructions.md](../.github/instructions/survey-json.instructions.md#form-event-log). To add an event type, follow [add-form-event-type.prompt.md](../.github/prompts/add-form-event-type.prompt.md).

`events_match` is null when the form has no log (it started before issue #15). `event_gaps` counts missing `seq` values, which means a lost batch. `just events-report` prints both as rates; the target is 0% for each.

## Migrations

The first migrations come from the Django era. `Initial` created the Django table names, `NormalizeDjangoSchema` and `DropDjangoLeftovers` cleaned up a database that Django had built, `RenameQuestionnaireToForm` moved every name to `forms_*`, and `RenameTablesToDotNetNames` moved them to the snake case convention names. Every existing database has these applied, so they stay. `FormTypeIdsToUuidArray` changed `battery_types.form_type_ids` from a Django-style `jsonb` list to `uuid[]` (`List<Guid>` in the model) and dropped any non-UUID items. The code that adopted a Django-built database was removed in issue #12. `AddFormEvents` and `AddFormEventChecks` (issue #15) add the `form_events` table and the `events_match` and `event_gaps` columns on `forms`. `AddPublicForms` (issue #17) adds `is_public` and `is_public_response`, both false for existing rows. `Database.MigrateAsync` renames the history table columns (`MigrationId` to `migration_id`) once on databases migrated before the naming convention, because the convention applies to that table too.

Table, column, key and index names come from `UseSnakeCaseNamingConvention` (`EFCore.NamingConventions`), set in `AppDbContext.OnConfiguring`: tables `form_types`, `forms`, `battery_types`, `batteries`, `form_events`, and names such as `pk_forms`, `ak_forms_share_token`, `fk_forms_form_types_form_type_id`, `ix_forms_form_type_id`. Rename migrations use raw SQL so no key is dropped and rebuilt; `SchemaTests.Migrated_constraint_and_index_names_match_the_model` checks that the database names still match the model.

## Tests

`tests/FormBuilder.Api.Tests/` is one xUnit project. `just net-test` runs it, and `just net-coverage` adds a per-file line coverage table.

How the harness works (`Infrastructure.cs`):

- `PostgresFixture` starts one `postgres:16-alpine` container through Testcontainers and applies the EF migrations. Every class in the `db` collection shares it, so those classes run one after another.
- `ApiTest` is the base class for API tests. `PostgresFixture` also creates one owner (`OwnerId`, fixed) and logs in once. `ApiTest.Client` is signed in as that owner and `Anonymous` has no session; `Fx.OwnerClient(host)` adds the owner's cookie on a derived host. Before each test it truncates the app tables and deletes every user but the owner, so the cookie stays valid. It provides `Register`, `LogIn`, `SignedInClient`, `Seed` (form types and battery types get the fixture owner), `Body`, `Patch`, `PostJson`, `NewType`, `JsonEquals`, and the problem assertions `Errors`, `AssertProblem` and `AssertUnreadableBody`. `FixedTime` is a `TimeProvider` for tests.
- Pure unit test classes take no base class and need no database.

| File | Classes | Covers |
|---|---|---|
| `AuthTests.cs` | `AuthTests` | register, login cookie flags, `me`, logout, wrong password, lockout, bearer login refused, password rules, registration off, `config`, rate limit, keys in the database, `create-user`, reset code only to confirmed emails, confirm then reset through the dev mailbox, the mailbox only in Development and not in OpenAPI, `LoggingEmailSender` never logs secrets outside Development |
| `EndpointAuthTests.cs` | `EndpointAuthTests` | the anonymous endpoints equal an explicit list, all 22 owner endpoints answer 401 signed out, all 6 share-token endpoints reach their handler, 401 is a problem, unknown routes |
| `OwnershipTests.cs` | `OwnershipTests` | a second user gets 404 on each owner row and endpoint, lists show only own rows, no deploying or linking another owner's types, owner set from the session, ownerless rows hidden and claimed by `create-user`, `migrate` report, `Cli.RunAsync` |
| `PublicFormTests.cs` | `PublicFormTests` | private by default, the `isPublic` switch and who cannot use it, the preview (no token, answers or owner), separate copies per visitor, private forms look missing, prior answers kept apart, the start limit, visitor events reach only the owner, responses outlive the listed form, the preview follows edits to the type |
| `PublicInstanceTests.cs` | `PublicInstanceTests` | the lists of every form and battery: all statuses, all owners, slot order, blank tokens and answers, the full rows for their owner, a listed private form still cannot be opened, ownerless rows hidden |
| `FormTypeTests.cs` | `FormTypeTests` | `/api/form-types` CRUD, field order, validation problems, no-op PATCH keeps `updatedAt`, CORS |
| `FormTests.cs` | `FormTests` | `/api/forms` CRUD, by-token, submit (snapshot, 409 on resubmit, concurrent submits), prior answers, ISO 8601 datetime output |
| `BatteryTests.cs` | `BatteryTypeTests`, `BatteryTests` | battery types, battery create with ordered slots, `isComplete`, by-token, delete behaviour, one SQL query per list |
| `ContractTests.cs` | `ContractTests` | contract edge cases: 404 problems on every resource, malformed JSON, OpenAPI document (typed schemas, matches the committed file), non-GUID ids, PATCH type swap, name trim and length, submit without answers, frozen snapshot, battery slot type validation, newest-first lists, CORS rejection |
| `FormEventTests.cs` | `FormEventTests` | the three event endpoints (order, 404, 409, idempotent resend, validation problems, limits, cascade delete), `started_at` (set by the first stored event, not by empty or rejected batches) and the submit check (match, mismatch, gaps, no log) |
| `FormActivityTests.cs` | `FormActivityTests` | `GET /api/forms/activity`: grouping and order, exact fields, the 10-event cap, forms without events, `limit` and its validation message, owner scoping |
| `PdfTests.cs` | `QuestionResolverTests`, `PdfEndpointTests` | answer formatting (Yes/No, lists, objects), choice matching, date format, file name, the PDF endpoint |
| `SchemaTests.cs` | `SchemaTests` | fresh schema (tables, cascade rules), database names match the model, old history columns renamed, idempotent migrate, `form_type_ids` jsonb to `uuid[]` conversion, forms from before `AddPublicForms` stay private, `TimeProvider` timestamps, constraints |
| `UnitTests.cs` | `RequestTests`, `ApiJsonTests`, `BatteryDtoTests`, `FormEventFoldTests` | `[NotBlank]` and `RequestText`, datetime output, JSON round trip, `GetUtcNowMicros`, `BatteryDto` slot order, `FormEventFold` against the shared fixtures |
