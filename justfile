# Questionnaire Builder — task runner
# Run `just <recipe>` from the repo root.

backend_dir := "Backend"
venv := backend_dir / ".venv"
python := venv / "bin/python"
manage := python + " " + backend_dir / "manage.py"

# Show all available recipes
default:
    @just --list

# ── Frontend ──────────────────────────────────────────────────────────────────

# Start Postgres, Django, and Vite dev server
[group('frontend')]
dev: db-up
    #!/usr/bin/env bash
    set -e
    {{manage}} migrate
    {{manage}} runserver 0.0.0.0:8000 &
    DJANGO_PID=$!
    trap "kill $DJANGO_PID 2>/dev/null; fuser -k 5173/tcp 2>/dev/null" EXIT INT TERM
    pnpm dev
    wait

# Production build
[group('frontend')]
build:
    pnpm build

# Lint source files
[group('frontend')]
lint:
    pnpm lint

# Lint and auto-fix
[group('frontend')]
lint-fix:
    pnpm lint:fix

# Format source files with Prettier
[group('frontend')]
format:
    pnpm format

# ── Frontend Tests ────────────────────────────────────────────────────────────

# Run unit / integration tests
[group('frontend-test')]
test:
    pnpm test

# Run tests with coverage
[group('frontend-test')]
coverage:
    pnpm coverage

# Run Playwright e2e tests
[group('frontend-test')]
test-e2e:
    pnpm test:e2e

# Run the Playwright parity suite under the test lock against `react` or `angular`.
# Needs an API on :8000 (`just net-dev`); starts the frontend dev server if none is running.
[group('frontend-test')]
[positional-arguments]
e2e target="react" *args:
    #!/usr/bin/env bash
    set -euo pipefail
    shift
    cd Frontend
    if [ "{{target}}" = angular ]; then
        export E2E_TARGET=angular E2E_BASE_URL=http://localhost:4200 E2E_WEB_CMD="just --justfile ../justfile ng-dev"
    fi
    {{test_lock}} pnpm exec playwright test "$@"

# ── Angular (FrontendAngular/, replacing Frontend/; milestone "Angular frontend") ──

# Run pnpm in FrontendAngular/ with the Node version from its .nvmrc
[group('angular')]
ng *args:
    #!/usr/bin/env bash
    set -euo pipefail
    source "${NVM_DIR:-$HOME/.nvm}/nvm.sh"
    cd FrontendAngular
    nvm use --silent
    # Node 24 has no global pnpm; corepack runs the version pinned in packageManager.
    COREPACK_ENABLE_DOWNLOAD_PROMPT=0 corepack pnpm {{args}}

# Angular dev server on :4200 (proxies /api to :8000)
[group('angular')]
ng-dev:
    just ng start

# Angular production build
[group('angular')]
ng-build:
    just ng build

# Angular unit tests (Vitest) under the test lock
[group('angular')]
ng-test:
    {{test_lock}} just ng test

# Angular ESLint
[group('angular')]
ng-lint:
    just ng lint

# ── Django ────────────────────────────────────────────────────────────────────

# Create a Python virtual environment and install dependencies
[group('django')]
install:
    python3 -m venv {{venv}}
    {{venv}}/bin/pip install -e {{backend_dir}}

# Start the Django development server
[group('django')]
backend-dev:
    {{manage}} runserver 0.0.0.0:8000

# Apply all pending migrations
[group('django')]
migrate:
    {{manage}} migrate

# Create new migrations from model changes
[group('django')]
makemigrations:
    {{manage}} makemigrations

# Open the Django shell
[group('django')]
shell:
    {{manage}} shell

# Delete and recreate the superuser from DJANGO_SUPERUSER_* vars in Backend/.env
[group('django')]
createsuperuser:
    {{manage}} recreate_superuser

# Collect static files
[group('django')]
collectstatic:
    {{manage}} collectstatic --noinput

# Run Django tests
[group('django')]
backend-test:
    {{python}} -m pytest {{backend_dir}}

# ── .NET backend ──────────────────────────────────────────────────────────────

net_dir := "BackendNet"
net_api := net_dir / "src/QuestionnaireBuilder.Api"
test_lock := "flock -w 1800 -E 75 -o /tmp/agent-tests.lock timeout -k 30 1200"

# Build the .NET solution
[group('dotnet')]
net-build:
    dotnet build {{net_dir}} -v q --nologo

# Apply EF migrations (adopts a Django-built database on first run)
[group('dotnet')]
net-migrate:
    dotnet run --project {{net_api}} -- migrate

# Start the ASP.NET Core API on :8000
[group('dotnet')]
net-dev:
    dotnet run --project {{net_api}}

# Run .NET tests (Testcontainers Postgres) under the shared test lock
[group('dotnet')]
net-test:
    {{test_lock}} dotnet test {{net_dir}} --nologo -v q

# Run .NET tests with line coverage and print a per-file table
[group('dotnet')]
net-coverage:
    rm -rf {{net_dir}}/TestResults/coverage
    {{test_lock}} dotnet test {{net_dir}} --nologo -v q --collect:"XPlat Code Coverage" --results-directory {{net_dir}}/TestResults/coverage
    uv run --no-project --with rich {{net_dir}}/scripts/coverage.py {{net_dir}}/TestResults/coverage

# Add an EF migration: just net-migration AddSomething
[group('dotnet')]
net-migration name:
    cd {{net_dir}} && dotnet tool restore -v q && dotnet ef migrations add {{name}} -p src/QuestionnaireBuilder.Api -o Data/Migrations

# ── Database ──────────────────────────────────────────────────────────────────

# Start the Postgres container
[group('database')]
db-up:
    docker compose -f {{backend_dir}}/docker-compose.yml up -d

# Stop the Postgres container
[group('database')]
db-down:
    docker compose -f {{backend_dir}}/docker-compose.yml down

# Stop the Postgres container and remove volumes
[group('database')]
db-reset:
    docker compose -f {{backend_dir}}/docker-compose.yml down -v

# Show Postgres container logs
[group('database')]
db-logs:
    docker compose -f {{backend_dir}}/docker-compose.yml logs -f

# ── Combined ──────────────────────────────────────────────────────────────────

# Start Postgres + Django + Vite (alias for dev)
[group('combined')]
start: dev
