# Questionnaire Builder API (.NET)

ASP.NET Core 10 Minimal API with EF Core 10 on PostgreSQL. It serves the same `/api/...` contract as the Django backend, so the React frontend runs unchanged.

## Commands

Run from the repo root.

| Command | What it does |
|---|---|
| `just net-dev` | Start the API on `http://0.0.0.0:8000` |
| `just net-migrate` | Apply EF migrations |
| `just net-test` | Run all tests (starts a throwaway Postgres with Testcontainers; needs Docker) |
| `just net-coverage` | Run all tests with line coverage and print a per-file table (`scripts/coverage.py`) |
| `just net-migration Name` | Add an EF migration |

## Configuration

Environment variables, same names as the Django settings:

| Variable | Default |
|---|---|
| `DB_HOST`, `DB_PORT`, `DB_NAME`, `DB_USER`, `DB_PASSWORD` | the local docker-compose database |
| `CORS_ALLOWED_ORIGINS` | `http://localhost:5173` (comma separated) |
| `ConnectionStrings__Default` | overrides all `DB_*` values |

## Taking over a Django database

The `Initial` migration creates the same tables, constraint names and index names as Django. `just net-migrate` checks for this case automatically:

1. If `questionnaires_questionnairetype` exists and `__EFMigrationsHistory` does not, it is a Django database.
2. It creates `__EFMigrationsHistory` and records `Initial` as applied. No table is touched.
3. It runs the remaining migrations. `NormalizeDjangoSchema` makes the database match the EF model exactly:
   - It rebuilds the three foreign keys with `ON DELETE CASCADE` / `SET NULL`. Django did those deletes in Python, but EF relies on the database.
   - It renames constraints and rebuilds indexes, found by structure. A database that went through Django's full migration history has older names, such as `responses_questionnaireresponse_pkey`.

Back up the database before the first run (`pg_dump`). `SchemaTests` covers both database shapes. It adopts each fixture and checks that the result equals a fresh EF database:

| Fixture | Source |
|---|---|
| `django_schema.sql` | Tables built from the Django models (`scripts/django-schema.sh`) |
| `django_schema_migrated.sql` | Schema of the real dev database (Django migrations `0001` to `0018`) |
