# Form Builder — task runner
# Run `just <recipe>` from the repo root.

# Show all available recipes
default:
    @just --list

# ── Frontend (Angular, Frontend/) ────────────────────────────────────────────

# Run a pnpm command in Frontend/ with the Node from its .nvmrc: just fe add -D <pkg>
[group('frontend')]
[positional-arguments]
fe *args:
    #!/usr/bin/env bash
    set -euo pipefail
    source "${NVM_DIR:-$HOME/.nvm}/nvm.sh"
    cd Frontend
    nvm use --silent
    # Node 24 has no global pnpm; corepack runs the version pinned in packageManager.
    COREPACK_ENABLE_DOWNLOAD_PROMPT=0 corepack pnpm "$@"

# Install the workspace dependencies
[group('frontend')]
install:
    just fe install

# Start Postgres, RabbitMQ, the .NET API on :8000 and the Angular dev server on :4200
[group('frontend')]
dev: db-up mq-up
    #!/usr/bin/env bash
    set -e
    export RABBITMQ_URL={{rabbitmq_url}}
    # Build first, so a compile error stops here and the migrate run does not rebuild.
    dotnet build {{net_api}} -v q --nologo
    dotnet run --no-build --project {{net_api}} -- migrate
    # Non-interactive: a background process cannot answer the "restart?" prompt.
    dotnet watch --non-interactive --project {{net_api}} run &
    api_pid=$!
    # Kill the watcher (a child of the `dotnet` command) first, or it restarts the API on
    # the next edit. It ignores SIGTERM here, hence KILL. Then free the ports.
    trap "pkill -KILL -P $api_pid || true; kill -KILL $api_pid 2>/dev/null || true; fuser -k 8000/tcp 4200/tcp 2>/dev/null" EXIT INT TERM
    just fe dev

# Angular dev server only, on :4200 (proxies /api to :8000)
[group('frontend')]
fe-dev:
    just fe dev

# Production build
[group('frontend')]
build:
    just fe build

# Lint source files
[group('frontend')]
lint:
    just fe lint

# Lint and auto-fix
[group('frontend')]
lint-fix:
    just fe lint:fix

# Format source files with Prettier
[group('frontend')]
format:
    just fe format

# ── Frontend Tests ────────────────────────────────────────────────────────────

# Unit tests (Vitest through ng test) under the test lock; extra args go to ng test
[group('frontend-test')]
[positional-arguments]
test *args:
    {{test_lock}} just fe test "$@"

# Unit tests with coverage, in two batches under the test lock (one run can exhaust
# 8 GB of RAM), then a merged per-file line coverage table
[group('frontend-test')]
coverage:
    #!/usr/bin/env bash
    set -euo pipefail
    out=Frontend/coverage/batches
    rm -rf "${out:?}"
    mkdir -p "$out"
    batch() {
        local name=$1; shift
        {{test_lock}} just fe test --coverage --coverage-reporters=json \
            '--coverage-include=src/app/**/*.ts' '--coverage-exclude=src/app/**/*.spec.ts' \
            '--coverage-exclude=src/app/testing/**' '--coverage-exclude=src/app/api/testing.ts' "$@"
        cp Frontend/coverage/form-builder/coverage-final.json "$out/$name.json"
    }
    batch pages '--include=src/app/pages/**/*.spec.ts'
    batch core '--include=src/app/{lib,api,ui,survey,builder}/**/*.spec.ts' '--include=src/app/*.spec.ts'
    uv run --no-project --with rich Frontend/scripts/coverage.py "$out"

# Playwright under the test lock. Needs an API on :8000 (`just net-dev`);
# starts the Angular dev server if none is running. Extra args go to playwright.
[group('frontend-test')]
[positional-arguments]
test-e2e *args:
    {{test_lock}} just fe test:e2e "$@"

# ── .NET backend ──────────────────────────────────────────────────────────────

net_dir := "Backend"
net_api := net_dir / "src/FormBuilder.Api"
# The development broker in Backend/docker-compose.yml.
rabbitmq_url := "amqp://form_builder:form_builder_pass@localhost:5672"
test_lock := "flock -w 1800 -E 75 -o /tmp/agent-tests.lock timeout -k 30 1200"

# Build the .NET solution
[group('dotnet')]
net-build:
    dotnet build {{net_dir}} -v q --nologo

# Apply EF migrations
[group('dotnet')]
net-migrate:
    dotnet run --project {{net_api}} -- migrate

# Create a user with a confirmed email, in the tenant of a colleague if given. Asks for the password without echoing it.
[group('dotnet')]
net-create-user email colleague="":
    #!/usr/bin/env bash
    set -euo pipefail
    read -rsp "Password: " pw; echo
    printf '%s\n' "$pw" | dotnet run --project {{net_api}} -- create-user {{quote(email)}} {{ if colleague == "" { "" } else { quote(colleague) } }}

# Keep a setting of this machine outside the repo: just net-secret SMTP_URL smtp://localhost:1025
[group('dotnet')]
net-secret key value:
    dotnet user-secrets set {{quote(key)}} {{quote(value)}} --project {{net_api}}

# Start the ASP.NET Core API on :8000
[group('dotnet')]
net-dev:
    dotnet run --project {{net_api}}

# Start a second API on :8001, next to `just dev`, to see signals cross between instances
[group('dotnet')]
net-dev-second: mq-up
    ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://localhost:8001 RABBITMQ_URL={{rabbitmq_url}} \
        dotnet run --no-build --no-launch-profile --project {{net_api}}

# Run .NET tests (Testcontainers Postgres and RabbitMQ) under the shared test lock
[group('dotnet')]
net-test:
    {{test_lock}} dotnet test {{net_dir}} --nologo -v q

# The same tests with one database for every tenant (Tenancy:SplitDatabases off, the default until issue #22 is done)
[group('dotnet')]
net-test-single:
    TEST_SPLIT_DATABASES=false {{test_lock}} dotnet test {{net_dir}} --nologo -v q

# Run .NET tests in both database modes with line coverage, and print one per-file table
[group('dotnet')]
net-coverage:
    rm -rf {{net_dir}}/TestResults/coverage
    {{test_lock}} dotnet test {{net_dir}} --nologo -v q --collect:"XPlat Code Coverage" --results-directory {{net_dir}}/TestResults/coverage
    TEST_SPLIT_DATABASES=false {{test_lock}} dotnet test {{net_dir}} --no-build --nologo -v q --collect:"XPlat Code Coverage" --results-directory {{net_dir}}/TestResults/coverage
    uv run --no-project --with rich {{net_dir}}/scripts/coverage.py {{net_dir}}/TestResults/coverage

# Regenerate the OpenAPI document and the frontend API types. Run after any DTO or request change.
[group('dotnet')]
api-types:
    dotnet build {{net_api}} -v q --nologo -p:OpenApiGenerateDocumentsOnBuild=true
    just fe api-types

# Fail if schema.d.ts differs from the committed OpenAPI document (the backend
# test Openapi_document_matches_the_committed_file guards the document itself)
[group('dotnet')]
api-types-check:
    just fe api-types:check

# Time the list endpoints on 10,000 forms, in a throwaway database. Needs Postgres (`just db-up`)
[group('dotnet')]
list-bench:
    uv run --no-project --with rich {{net_dir}}/scripts/list_bench.py

# Time how fast a change reaches another open form, on one API and across two. Throwaway database; needs `just db-up`
[group('dotnet')]
sync-bench: mq-up
    RABBITMQ_URL={{rabbitmq_url}} uv run --no-project --with rich {{net_dir}}/scripts/sync_bench.py

# Time from a registration to the first form type, with a database per tenant. Throwaway databases; needs `just db-up`
[group('dotnet')]
register-bench:
    uv run --no-project --with rich {{net_dir}}/scripts/register_bench.py

# Add an EF migration: just net-migration tenant AddSomething. Contexts: catalog, tenant, and app
# (the one database that is used while Tenancy:SplitDatabases is off; it needs every change too)
[group('dotnet')]
net-migration context name:
    #!/usr/bin/env bash
    set -euo pipefail
    case {{quote(context)}} in
        catalog) class=CatalogDbContext dir=Data/CatalogMigrations ;;
        tenant) class=TenantDbContext dir=Data/TenantMigrations ;;
        app) class=AppDbContext dir=Data/Migrations ;;
        *) echo "The context is catalog, tenant or app, not '"{{quote(context)}}"'." >&2; exit 1 ;;
    esac
    cd {{net_dir}}
    dotnet tool restore -v q
    dotnet ef migrations add {{quote(name)}} --context "$class" -p src/FormBuilder.Api -o "$dir"

# ── Database ──────────────────────────────────────────────────────────────────

# Start the Postgres container
[group('database')]
db-up:
    docker compose -f {{net_dir}}/docker-compose.yml up -d

# Stop the Postgres container
[group('database')]
db-down:
    docker compose -f {{net_dir}}/docker-compose.yml down

# Stop the Postgres container and remove volumes
[group('database')]
db-reset:
    docker compose -f {{net_dir}}/docker-compose.yml down -v

# Reliability of the form event log: submits whose stored log folds to the
# submitted answers (events_match), submits with missing seqs (event_gaps), and events
# without an anonymous visitor signature (visitor_id)
[group('database')]
events-report:
    #!/usr/bin/env bash
    set -euo pipefail
    psql() { docker compose -f {{net_dir}}/docker-compose.yml exec -T db psql -U questionnaire_user -d questionnaire_db "$@"; }
    psql -c "
      SELECT count(*) AS submitted,
             count(events_match) AS with_log,
             count(*) FILTER (WHERE NOT events_match) AS mismatched,
             round(100.0 * count(*) FILTER (WHERE NOT events_match) / nullif(count(events_match), 0), 1) AS mismatch_pct,
             count(*) FILTER (WHERE event_gaps > 0) AS with_gaps,
             round(100.0 * count(*) FILTER (WHERE event_gaps > 0) / nullif(count(events_match), 0), 1) AS gap_pct
      FROM forms WHERE submitted_at IS NOT NULL"
    psql -c "
      SELECT id, submitted_at, events_match, event_gaps
      FROM forms WHERE NOT events_match OR event_gaps > 0
      ORDER BY submitted_at DESC LIMIT 10"
    psql -c "
      WITH signed AS (SELECT min(id) AS first_id FROM form_events WHERE visitor_id IS NOT NULL)
      SELECT count(*) AS events_since_first_signed,
             count(*) FILTER (WHERE visitor_id IS NULL) AS unsigned,
             count(DISTINCT visitor_id) AS browsers,
             (SELECT count(*) FROM (
                SELECT form_id FROM form_events WHERE seq IS NOT NULL
                GROUP BY form_id HAVING count(DISTINCT visitor_id) > 1) AS f) AS forms_with_many_browsers
      FROM form_events, signed WHERE id >= first_id"

# Start RabbitMQ. Management page: http://localhost:15672 (form_builder / form_builder_pass)
[group('rabbitmq')]
mq-up:
    docker compose -f {{net_dir}}/docker-compose.yml --profile mq up -d --wait rabbitmq

# Stop RabbitMQ. Its durable queues stay in the volume.
[group('rabbitmq')]
mq-down:
    docker compose -f {{net_dir}}/docker-compose.yml --profile mq stop rabbitmq

# State of the owner emails: messages and consumers per queue, dead letters, and the
# submits that the outbox has not published yet. Target: 0 dead and 0 unpublished
[group('rabbitmq')]
mq-report:
    #!/usr/bin/env bash
    set -euo pipefail
    compose() { docker compose -f {{net_dir}}/docker-compose.yml --profile mq "$@"; }
    compose exec -T rabbitmq rabbitmqctl -q list_queues name messages_ready messages_unacknowledged consumers \
        | column -t || echo "RabbitMQ is not running: just mq-up"
    compose exec -T db psql -U questionnaire_user -d questionnaire_db -c "
      SELECT count(*) FILTER (WHERE published_at IS NULL) AS unpublished,
             now() - min(created_at) FILTER (WHERE published_at IS NULL) AS oldest_unpublished,
             count(published_at) AS published_7_days,
             (SELECT count(*) FROM processed_messages) AS processed_7_days
      FROM outbox_messages"

# Show Postgres container logs
[group('database')]
db-logs:
    docker compose -f {{net_dir}}/docker-compose.yml logs -f


