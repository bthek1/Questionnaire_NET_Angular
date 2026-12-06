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
| Names | Snake case tables and columns from `UseSnakeCaseNamingConvention` | `AppDbContext.OnConfiguring` |

The Angular app is the only client. A contract change updates the backend, the Angular service and its spec, and the e2e seeds (`Frontend/e2e/`) together.

## Commands

Run from the repo root.

| Command | What it does |
|---|---|
| `just dev` | Start Postgres, apply migrations, then run the API on :8000 and Angular on :4200 |
| `just net-dev` | Start the API on `http://0.0.0.0:8000` |
| `just net-migrate` | Apply EF migrations |
| `just net-test` | Run all tests (starts a throwaway Postgres with Testcontainers; needs Docker) |
| `just net-coverage` | Run all tests with line coverage and print a per-file table (`scripts/coverage.py`) |
| `just net-migration Name` | Add an EF migration |
| `docker compose -f Backend/docker-compose.yml --profile api up -d --build` | Run Postgres and the API image (`Dockerfile`) in Docker instead of `dotnet run` |

## Configuration

Environment variables:

| Variable | Default |
|---|---|
| `DB_HOST`, `DB_PORT`, `DB_NAME`, `DB_USER`, `DB_PASSWORD` | the local docker-compose database |
| `CORS_ALLOWED_ORIGINS` | `http://localhost:4200` (comma separated) |
| `ConnectionStrings__Default` | overrides all `DB_*` values |

The default database name and credentials stay `questionnaire_db` / `questionnaire_user` / `questionnaire_pass`. Postgres creates them only when the Docker volume is first initialised, so renaming them would orphan the existing dev data.

## Migrations

The first migrations come from the Django era. `Initial` created the Django table names, `NormalizeDjangoSchema` and `DropDjangoLeftovers` cleaned up a database that Django had built, `RenameQuestionnaireToForm` moved every name to `forms_*`, and `RenameTablesToDotNetNames` moved them to the snake case convention names. Every existing database has these applied, so they stay. `FormTypeIdsToUuidArray` changed `battery_types.form_type_ids` from a Django-style `jsonb` list to `uuid[]` (`List<Guid>` in the model) and dropped any non-UUID items. The code that adopted a Django-built database was removed in issue #12. `Database.MigrateAsync` renames the history table columns (`MigrationId` to `migration_id`) once on databases migrated before the naming convention, because the convention applies to that table too.

Table, column, key and index names come from `UseSnakeCaseNamingConvention` (`EFCore.NamingConventions`), set in `AppDbContext.OnConfiguring`: tables `form_types`, `forms`, `battery_types`, `batteries`, and names such as `pk_forms`, `ak_forms_share_token`, `fk_forms_form_types_form_type_id`, `ix_forms_form_type_id`. Rename migrations use raw SQL so no key is dropped and rebuilt; `SchemaTests.Migrated_constraint_and_index_names_match_the_model` checks that the database names still match the model.

## Tests

`tests/FormBuilder.Api.Tests/` is one xUnit project. `just net-test` runs it, and `just net-coverage` adds a per-file line coverage table.

How the harness works (`Infrastructure.cs`):

- `PostgresFixture` starts one `postgres:16-alpine` container through Testcontainers and applies the EF migrations. Every class in the `db` collection shares it, so those classes run one after another.
- `ApiTest` is the base class for API tests. It gives an `HttpClient` from `WebApplicationFactory`, truncates all four tables before each test, and provides `Seed`, `Body`, `Patch`, `PostJson`, `NewType`, `JsonEquals`, and the problem assertions `Errors`, `AssertProblem` and `AssertUnreadableBody`. `FixedTime` is a `TimeProvider` for tests.
- Pure unit test classes take no base class and need no database.

| File | Classes | Covers |
|---|---|---|
| `FormTypeTests.cs` | `FormTypeTests` | `/api/form-types` CRUD, field order, validation problems, no-op PATCH keeps `updatedAt`, CORS |
| `FormTests.cs` | `FormTests` | `/api/forms` CRUD, by-token, submit (snapshot, 409 on resubmit, concurrent submits), prior answers, ISO 8601 datetime output |
| `BatteryTests.cs` | `BatteryTypeTests`, `BatteryTests` | battery types, battery create with ordered slots, `isComplete`, by-token, delete behaviour, one SQL query per list |
| `ContractTests.cs` | `ContractTests` | contract edge cases: 404 problems on every resource, malformed JSON, OpenAPI document (typed schemas, matches the committed file), non-GUID ids, PATCH type swap, name trim and length, submit without answers, frozen snapshot, battery slot type validation, newest-first lists, CORS rejection |
| `PdfTests.cs` | `QuestionResolverTests`, `PdfEndpointTests` | answer formatting (Yes/No, lists, objects), choice matching, date format, file name, the PDF endpoint |
| `SchemaTests.cs` | `SchemaTests` | fresh schema (tables, cascade rules), database names match the model, old history columns renamed, idempotent migrate, `form_type_ids` jsonb to `uuid[]` conversion, `TimeProvider` timestamps, constraints |
| `UnitTests.cs` | `RequestTests`, `ApiJsonTests`, `BatteryDtoTests` | `[NotBlank]` and `RequestText`, datetime output, JSON round trip, `GetUtcNowMicros`, `BatteryDto` slot order |
