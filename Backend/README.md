# Form Builder API (.NET)

ASP.NET Core 10 Minimal API with EF Core 10 on PostgreSQL. It replaced the original Django backend and kept its DRF-style JSON shapes (field order, error bodies, datetime format). Issue #11 then renamed "questionnaire" to "form" in the routes (`/api/form-types/`, `/api/forms/`), the JSON fields (`formJson`, `formTypeIds`) and the tables (`forms_*`).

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

The first migrations come from the Django era. `Initial` created the Django table names, `NormalizeDjangoSchema` and `DropDjangoLeftovers` cleaned up a database that Django had built, `RenameQuestionnaireToForm` moved every name to `forms_*`, and `RenameTablesToDotNetNames` moved them to the snake case convention names. Every existing database has these applied, so they stay. The code that adopted a Django-built database was removed in issue #12.

Table, column, key and index names come from `UseSnakeCaseNamingConvention` (`EFCore.NamingConventions`), set in `AppDbContext.OnConfiguring`: tables `form_types`, `forms`, `battery_types`, `batteries`, and names such as `pk_forms`, `ak_forms_share_token`, `fk_forms_form_types_form_type_id`, `ix_forms_form_type_id`. Rename migrations use raw SQL so no key is dropped and rebuilt; `SchemaTests.Migrated_constraint_and_index_names_match_the_model` checks that the database names still match the model.

## Tests

`tests/FormBuilder.Api.Tests/` is one xUnit project. `just net-test` runs it, and `just net-coverage` adds a per-file line coverage table.

How the harness works (`Infrastructure.cs`):

- `PostgresFixture` starts one `postgres:16-alpine` container through Testcontainers and applies the EF migrations. Every class in the `db` collection shares it, so those classes run one after another.
- `ApiTest` is the base class for API tests. It gives an `HttpClient` from `WebApplicationFactory`, truncates all four tables before each test, and provides `Seed`, `Body`, `Patch`, `NewType` and `JsonEquals`.
- Pure unit test classes take no base class and need no database.

| File | Classes | Covers |
|---|---|---|
| `FormTypeTests.cs` | `FormTypeTests` | `/api/form-types` CRUD, DRF field order and errors, trailing slash, CORS |
| `FormTests.cs` | `FormTests` | `/api/forms` CRUD, by-token, submit (snapshot, 409 on resubmit, concurrent submits), prior answers, DRF datetime output |
| `BatteryTests.cs` | `BatteryTypeTests`, `BatteryTests` | battery types, battery create with ordered slots, `isComplete`, by-token, delete behaviour, one SQL query per list |
| `ContractTests.cs` | `ContractTests` | contract edge cases: 404 bodies on every resource, non-GUID ids, PATCH type swap, name trim and length, submit without answers, frozen snapshot, battery slot type validation, newest-first lists, CORS rejection |
| `PdfTests.cs` | `QuestionResolverTests`, `PdfEndpointTests` | answer resolution with Python `str()` rules, Django date format, file name, the PDF endpoint |
| `SchemaTests.cs` | `SchemaTests` | fresh schema (tables, cascade rules), database names match the model, idempotent migrate, timestamps, constraints |
| `UnitTests.cs` | `FieldsTests`, `DrfDateTimeTests`, `ApiJsonTests`, `BatteryDtoTests` | DRF field rules in `Fields`, datetime read and write, JSON escaping, `Clock`, `BatteryDto` slot order |
