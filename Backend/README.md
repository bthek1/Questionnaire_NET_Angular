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

## Taking over a Django database

The `Initial` migration creates the same tables, constraint names and index names as Django. `just net-migrate` checks for this case automatically:

1. If `questionnaires_questionnairetype` exists and `__EFMigrationsHistory` does not, it is a Django database.
2. It creates `__EFMigrationsHistory` and records `Initial` as applied. No table is touched.
3. It runs the remaining migrations. `NormalizeDjangoSchema` makes the database match the EF model exactly:
   - It rebuilds the three foreign keys with `ON DELETE CASCADE` / `SET NULL`. Django did those deletes in Python, but EF relies on the database.
   - It renames constraints and rebuilds indexes, found by structure. A database that went through Django's full migration history has older names, such as `responses_questionnaireresponse_pkey`.
4. `DropDjangoLeftovers` removes Django's own tables and the unused `owner_id` columns.
5. `RenameQuestionnaireToForm` renames the tables, columns, indexes and constraints from the Django `questionnaires_*` names to `forms_*`. It only renames, so no data is copied. Step 1 still looks for the Django name, because an adopted database has not been renamed yet.

Back up the database before the first run (`pg_dump`). `SchemaTests` covers both database shapes. It adopts each fixture and checks that the result equals a fresh EF database:

| Fixture | Source |
|---|---|
| `django_schema.sql` | Tables built from the Django models (generated before Django was removed) |
| `django_schema_migrated.sql` | Schema of the real dev database (Django migrations `0001` to `0018`), with stubs for the `auth_*` and `django_*` tables |

`DropDjangoLeftovers` then removes the unused `owner_id` columns and Django's own tables (`auth_*`, `django_*`). Its `Down` restores the columns but not those tables.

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
| `SchemaTests.cs` | `SchemaTests` | Django database adoption against both fixtures, idempotent migrate, timestamps, constraints |
| `UnitTests.cs` | `FieldsTests`, `DrfDateTimeTests`, `ApiJsonTests`, `BatteryDtoTests` | DRF field rules in `Fields`, datetime read and write, JSON escaping, `Clock`, `BatteryDto` slot order |
