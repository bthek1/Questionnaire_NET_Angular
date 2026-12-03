# Questionnaire Builder API (.NET)

ASP.NET Core 10 Minimal API with EF Core 10 on PostgreSQL. It replaced the original Django backend and kept its `/api/...` JSON contract, so the frontend did not change.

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
| `django_schema.sql` | Tables built from the Django models (generated before Django was removed) |
| `django_schema_migrated.sql` | Schema of the real dev database (Django migrations `0001` to `0018`), with stubs for the `auth_*` and `django_*` tables |

`DropDjangoLeftovers` then removes the unused `owner_id` columns and Django's own tables (`auth_*`, `django_*`). Its `Down` restores the columns but not those tables.
