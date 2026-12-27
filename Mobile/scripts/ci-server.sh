#!/usr/bin/env bash
# The server for the app checks in CI: both APIs behind a small proxy, at
# http://localhost:4200, with the seeded forms. Needs Postgres on :5432 with the login of
# Backend/docker-compose.yml. Logs go to auth.log, form.log and proxy.log in the repository folder.
#   Mobile/scripts/ci-server.sh
set -euo pipefail
cd "$(dirname "$0")/../.."
dotnet build Backend -v q --nologo
dotnet run --no-build --project Backend/src/FormBuilder.AuthApi -- migrate
dotnet run --no-build --project Backend/src/FormBuilder.FormApi -- migrate
# The compilers of this build and the one before stay in memory otherwise.
dotnet build-server shutdown > /dev/null
# The launch profiles give the ports of just dev: AuthApi :8100, FormApi :8000.
nohup dotnet run --no-build --project Backend/src/FormBuilder.AuthApi > auth.log 2>&1 &
nohup dotnet run --no-build --project Backend/src/FormBuilder.FormApi > form.log 2>&1 &
nohup node Mobile/scripts/proxy.mjs > proxy.log 2>&1 &
for _ in $(seq 180); do
    curl -sf localhost:4200/api/health > /dev/null && curl -sf localhost:4200/api/auth/health > /dev/null && break
    sleep 1
done
Mobile/scripts/seed.sh http://localhost:4200
