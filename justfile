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

# Start Postgres, RabbitMQ, AuthApi on :8100, FormApi on :8000 and the Angular dev servers (Forms :4200, auth :4201)
[group('frontend')]
dev: db-up mq-up
    #!/usr/bin/env bash
    set -e
    export RABBITMQ_URL={{rabbitmq_url}}
    # Build first, so a compile error stops here and the migrate runs do not rebuild.
    dotnet build {{net_dir}} -v q --nologo
    dotnet run --no-build --project {{net_auth}} -- migrate
    dotnet run --no-build --project {{net_api}} -- migrate
    # Non-interactive: a background process cannot answer the "restart?" prompt.
    dotnet watch --non-interactive --project {{net_auth}} run &
    auth_pid=$!
    dotnet watch --non-interactive --project {{net_api}} run &
    api_pid=$!
    # Kill each watcher (a child of its `dotnet` command) first, or it restarts its API on
    # the next edit. They ignore SIGTERM here, hence KILL. Then free the ports.
    trap "for p in $auth_pid $api_pid; do pkill -KILL -P \$p || true; kill -KILL \$p 2>/dev/null || true; done; fuser -k 8000/tcp 8100/tcp 4200/tcp 4201/tcp 2>/dev/null" EXIT INT TERM
    just fe-dev

# Angular dev servers only: Forms on :4200 and the auth app on :4201 under /auth. Open :4200;
# it proxies /auth to :4201, /api/auth to :8100 and the rest of /api to :8000
[group('frontend')]
fe-dev:
    #!/usr/bin/env bash
    set -e
    just fe dev:auth &
    auth_pid=$!
    trap "pkill -P $auth_pid 2>/dev/null || true; kill $auth_pid 2>/dev/null || true; fuser -k 4201/tcp 2>/dev/null || true" EXIT INT TERM
    just fe dev

# Production build of both apps (dist/forms and dist/auth)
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

# Unit tests of the auth app under the test lock; extra args go to ng test
[group('frontend-test')]
[positional-arguments]
test-auth *args:
    {{test_lock}} just fe test:auth "$@"

# Unit tests with coverage, in three batches under the test lock (Forms pages, the rest of
# Forms, the auth app; one run can exhaust 8 GB of RAM), then a merged per-file line coverage table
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
            '--coverage-include=forms/src/app/**/*.ts' '--coverage-include=shared/**/*.ts' \
            '--coverage-exclude=forms/src/app/**/*.spec.ts' '--coverage-exclude=shared/**/*.spec.ts' \
            '--coverage-exclude=forms/src/app/testing/**' '--coverage-exclude=forms/src/app/api/testing.ts' "$@"
        cp Frontend/coverage/forms/coverage-final.json "$out/$name.json"
    }
    batch pages '--include=forms/src/app/pages/**/*.spec.ts'
    batch core '--include=forms/src/app/{lib,api,ui,survey,builder,layouts}/**/*.spec.ts' '--include=forms/src/app/*.spec.ts' '--include=../../shared/**/*.spec.ts'
    {{test_lock}} just fe test:auth --coverage --coverage-reporters=json \
        '--coverage-include=auth/src/app/**/*.ts' '--coverage-include=shared/**/*.ts' \
        '--coverage-exclude=**/*.spec.ts' '--coverage-exclude=auth/src/app/testing.ts'
    cp Frontend/coverage/auth/coverage-final.json "$out/auth.json"
    uv run --no-project --with rich Frontend/scripts/coverage.py "$out"

# Playwright under the test lock. Needs both APIs (`just net-dev`);
# starts the Angular dev server if none is running. Extra args go to playwright.
[group('frontend-test')]
[positional-arguments]
test-e2e *args:
    {{test_lock}} just fe test:e2e "$@"

# ── .NET backend ──────────────────────────────────────────────────────────────

net_dir := "Backend"
net_api := net_dir / "src/FormBuilder.FormApi"
net_auth := net_dir / "src/FormBuilder.AuthApi"
# The development broker in Backend/docker-compose.yml.
rabbitmq_url := "amqp://form_builder:form_builder_pass@localhost:5672"
test_lock := "flock -w 1800 -E 75 -o /tmp/agent-tests.lock timeout -k 30 1200"

# Build the .NET solution
[group('dotnet')]
net-build:
    dotnet build {{net_dir}} -v q --nologo

# Apply EF migrations: the auth database (AuthApi), then the catalog and every tenant (FormApi)
[group('dotnet')]
net-migrate:
    dotnet run --project {{net_auth}} -- migrate
    dotnet run --project {{net_api}} -- migrate

# Create a user with a confirmed email, in the tenant of a colleague if given. Asks for the password without echoing it.
[group('dotnet')]
net-create-user email colleague="":
    #!/usr/bin/env bash
    set -euo pipefail
    read -rsp "Password: " pw; echo
    printf '%s\n' "$pw" | dotnet run --project {{net_auth}} -- create-user {{quote(email)}} {{ if colleague == "" { "" } else { quote(colleague) } }}

# Keep a setting of this machine outside the repo: just net-secret SMTP_URL smtp://localhost:1025
# Both APIs have the same UserSecretsId, so one call reaches both.
[group('dotnet')]
net-secret key value:
    dotnet user-secrets set {{quote(key)}} {{quote(value)}} --project {{net_api}}

# Start AuthApi on :8100 and FormApi on :8000, without RabbitMQ
[group('dotnet')]
net-dev:
    #!/usr/bin/env bash
    set -e
    dotnet build {{net_dir}} -v q --nologo
    dotnet run --no-build --project {{net_auth}} &
    auth_pid=$!
    # `dotnet run` starts the API as its child; stop both.
    trap "pkill -P $auth_pid 2>/dev/null || true; kill $auth_pid 2>/dev/null || true" EXIT INT TERM
    dotnet run --no-build --project {{net_api}}

# Start a second FormApi on :8001, next to `just dev`, to see signals cross between instances
[group('dotnet')]
net-dev-second: mq-up
    ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://localhost:8001 RABBITMQ_URL={{rabbitmq_url}} \
        dotnet run --no-build --no-launch-profile --project {{net_api}}

# Run .NET tests (Testcontainers Postgres and RabbitMQ) under the shared test lock
[group('dotnet')]
net-test:
    {{test_lock}} dotnet test {{net_dir}} --nologo -v q

# Run .NET tests with line coverage, and print one per-file table
[group('dotnet')]
net-coverage:
    rm -rf {{net_dir}}/TestResults/coverage
    {{test_lock}} dotnet test {{net_dir}} --nologo -v q --collect:"XPlat Code Coverage" --results-directory {{net_dir}}/TestResults/coverage
    uv run --no-project --with rich {{net_dir}}/scripts/coverage.py {{net_dir}}/TestResults/coverage

# Regenerate the OpenAPI documents of both APIs and the API types of the web and mobile apps. Run after any DTO or request change.
[group('dotnet')]
api-types:
    dotnet build {{net_auth}} -v q --nologo -p:OpenApiGenerateDocumentsOnBuild=true
    dotnet build {{net_api}} -v q --nologo -p:OpenApiGenerateDocumentsOnBuild=true
    just fe api-types
    just mobile-api

# Fail if the types of the web or the mobile app differ from the committed OpenAPI documents (the backend
# test Openapi_document_matches_the_committed_file guards the document itself)
[group('dotnet')]
api-types-check:
    just fe api-types:check
    just mobile-api-check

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

# Count the database connections of two API instances with every tenant in use. Throwaway databases; needs `just db-up`
[group('dotnet')]
connection-bench tenants="40":
    uv run --no-project --with rich {{net_dir}}/scripts/connection_bench.py {{tenants}}

# Add an EF migration: just net-migration tenant AddSomething. Contexts: auth, registry (the catalog), tenant
[group('dotnet')]
net-migration context name:
    #!/usr/bin/env bash
    set -euo pipefail
    case {{quote(context)}} in
        auth) class=AuthDbContext dir=Migrations project=src/FormBuilder.AuthApi ;;
        registry) class=RegistryDbContext dir=Data/CatalogMigrations project=src/FormBuilder.FormApi ;;
        tenant) class=TenantDbContext dir=Data/TenantMigrations project=src/FormBuilder.FormApi ;;
        *) echo "The context is auth, registry or tenant, not '"{{quote(context)}}"'." >&2; exit 1 ;;
    esac
    cd {{net_dir}}
    dotnet tool restore -v q
    dotnet ef migrations add {{quote(name)}} --context "$class" -p "$project" -o "$dir"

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

# Back up one tenant to Backend/backups/ (not in git): its id, its name or the email of a user
[group('database')]
net-tenant-backup tenant:
    uv run --no-project --with rich {{net_dir}}/scripts/tenant_backup.py backup {{quote(tenant)}}

# Put a backup in place of the tenant's database. The old database stays under another name
[group('database')]
net-tenant-restore tenant file:
    uv run --no-project --with rich {{net_dir}}/scripts/tenant_backup.py restore {{quote(tenant)}} {{quote(absolute_path(file))}}

# Check backup and restore on three throwaway tenants
[group('database')]
net-tenant-backup-check:
    uv run --no-project --with rich {{net_dir}}/scripts/backup_check.py

# Reliability of the form event log, per tenant and in total: submits whose stored log folds to the
# submitted answers (events_match), submits with missing seqs (event_gaps), and events
# without an anonymous visitor signature (visitor_id)
[group('database')]
events-report:
    uv run --no-project --with rich {{net_dir}}/scripts/reports.py events

# Rows and bytes of the change history (command_log) per tenant, per kind (owner, visitor,
# respondent) and per command, and the largest rows. Read only. There is no retention yet: these
# numbers decide it
[group('database')]
audit-report:
    uv run --no-project --with rich {{net_dir}}/scripts/reports.py audit

# Start RabbitMQ. Management page: http://localhost:15672 (form_builder / form_builder_pass)
[group('rabbitmq')]
mq-up:
    docker compose -f {{net_dir}}/docker-compose.yml --profile mq up -d --wait rabbitmq

# Stop RabbitMQ. Its durable queues stay in the volume.
[group('rabbitmq')]
mq-down:
    docker compose -f {{net_dir}}/docker-compose.yml --profile mq stop rabbitmq

# State of the owner emails: messages and consumers per queue, dead letters, and the
# submits of each tenant that the outbox has not published yet. Target: 0 dead and 0 unpublished
[group('rabbitmq')]
mq-report:
    #!/usr/bin/env bash
    set -euo pipefail
    docker compose -f {{net_dir}}/docker-compose.yml --profile mq exec -T rabbitmq \
        rabbitmqctl -q list_queues name messages_ready messages_unacknowledged consumers \
        | column -t || echo "RabbitMQ is not running: just mq-up"
    uv run --no-project --with rich {{net_dir}}/scripts/reports.py outbox

# Show Postgres container logs
[group('database')]
db-logs:
    docker compose -f {{net_dir}}/docker-compose.yml logs -f



# ── Mobile (MAUI, Mobile/) ───────────────────────────────────────────────────
# Mobile/global.json picks the .NET 11 SDK, so every recipe runs from Mobile/. See Docs/mobile.md.

mobile_dir := "Mobile"
mobile_app := "src/FormBuilder.Mobile"
mobile_tfm := "net11.0-android"

# Install the .NET 11 SDK, maui-android, OpenJDK 21, the Android SDK and the emulator (no sudo)
[group('mobile')]
mobile-setup:
    {{mobile_dir}}/scripts/setup.sh

# Build the survey bundle (Frontend/embed) that the app shows in its web view
[group('mobile')]
mobile-embed:
    just fe exec ng build embed

# Build the Android app (debug), with a fresh survey bundle
[group('mobile')]
mobile-build: mobile-embed
    cd {{mobile_dir}} && dotnet build {{mobile_app}} -f {{mobile_tfm}} -v q --nologo

# Build a release package for phones: just mobile-release https://forms.example.com. Signed with the key of just mobile-signing-key, if there is one
[group('mobile')]
mobile-release server: mobile-embed
    {{mobile_dir}}/scripts/release.sh {{server}}

# Make the key that signs release packages, outside the repository, and show how to give it to CI
[group('mobile')]
mobile-signing-key:
    {{mobile_dir}}/scripts/signing-key.sh

# Start and open times of a release build on the connected phone or emulator (needs just dev). x64 for an emulator: just mobile-measure android-x64
[group('mobile')]
mobile-measure rid="android-arm64": mobile-embed
    cd {{mobile_dir}} && dotnet build {{mobile_app}} -f {{mobile_tfm}} -c Release -m:1 -r {{rid}} -p:Measure=true -p:ServerUrl=http://localhost:4200 -v q --nologo
    $HOME/Android/Sdk/platform-tools/adb install -r {{mobile_dir}}/{{mobile_app}}/bin/Release/{{mobile_tfm}}/{{rid}}/io.github.bthek1.inform-Signed.apk
    {{mobile_dir}}/scripts/measure.py

# Unit tests of FormBuilder.Mobile.Core and of the survey bundle, under the test lock
[group('mobile')]
mobile-test:
    cd {{mobile_dir}} && {{test_lock}} dotnet test tests/FormBuilder.Mobile.Tests --nologo -v q
    {{test_lock}} just fe exec ng test embed --watch=false

# The Core tests against real APIs: starts AuthApi on :8110 and FormApi on :8010, under the lock
[group('mobile')]
mobile-test-live:
    {{test_lock}} {{mobile_dir}}/scripts/test-live.sh

# Start the emulator without a window and wait for it to boot; Ctrl+C stops it
[group('mobile')]
mobile-emulator:
    {{mobile_dir}}/scripts/emulator.sh

# Core tests with line coverage (Kiota code excluded), and a per-file table. Target: 90%
[group('mobile')]
mobile-coverage:
    rm -rf {{mobile_dir}}/test-results/coverage
    cd {{mobile_dir}} && {{test_lock}} dotnet test tests/FormBuilder.Mobile.Tests --nologo -v q --collect:"XPlat Code Coverage" --results-directory test-results/coverage -- DataCollectionRunSettings.DataCollectors.DataCollector.Configuration.ExcludeByAttribute=GeneratedCodeAttribute
    uv run --no-project --with rich {{mobile_dir}}/scripts/coverage.py {{mobile_dir}}/test-results/coverage

# Build, install and start the app on the running emulator or phone
[group('mobile')]
mobile-run: mobile-embed
    cd {{mobile_dir}} && dotnet build {{mobile_app}} -t:Run -f {{mobile_tfm}} -v q --nologo

# Check the debug app on the running emulator: form list, APIs, live stream, survey, share links, background and return, batteries (needs just dev on :4200). One part: just mobile-check --only batteries
[group('mobile')]
[positional-arguments]
mobile-check *args: mobile-embed
    cd {{mobile_dir}} && dotnet build {{mobile_app}} -f {{mobile_tfm}} -r android-x64 -p:EmbedAssembliesIntoApk=true -v q --nologo
    {{mobile_dir}}/scripts/seed.sh http://localhost:4200
    python3 {{mobile_dir}}/scripts/device.py {{mobile_dir}}/{{mobile_app}}/bin/Debug/{{mobile_tfm}}/android-x64/io.github.bthek1.inform-Signed.apk --server http://10.0.2.2:4200 --live "$@"

# Appium tests (Mobile/tests/device) of the app that just mobile-check installed: every question type, file picker, signature, keyboard, jump back, live updates (needs just dev on :4200). Some of them: just mobile-appium -k "live or jump"
[group('mobile')]
[positional-arguments]
mobile-appium *args:
    {{test_lock}} {{mobile_dir}}/scripts/appium.sh "$@"

# Save the screen of the emulator or phone: just mobile-shot health
[group('mobile')]
mobile-shot name:
    mkdir -p {{mobile_dir}}/test-results/screenshots
    ${ANDROID_HOME:-$HOME/Android/Sdk}/platform-tools/adb exec-out screencap -p > {{mobile_dir}}/test-results/screenshots/{{name}}.png
    @echo {{mobile_dir}}/test-results/screenshots/{{name}}.png

# Regenerate the mobile API clients from Backend/openapi (just api-types does it too)
[group('mobile')]
mobile-api:
    {{mobile_dir}}/scripts/api.sh

# Fail if the mobile API clients differ from Backend/openapi
[group('mobile')]
mobile-api-check:
    {{mobile_dir}}/scripts/api.sh --check
