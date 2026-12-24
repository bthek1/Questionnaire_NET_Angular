#!/usr/bin/env bash
# The server for the app checks in CI: both APIs and the Forms dev server as the proxy, at
# http://localhost:4200, with the seeded forms. Needs Postgres on :5432 with the login of
# Backend/docker-compose.yml. Logs go to auth.log, form.log and ng.log in the repository folder.
#   Mobile/scripts/ci-server.sh
set -euo pipefail
cd "$(dirname "$0")/../.."
dotnet build Backend -v q --nologo
dotnet run --no-build --project Backend/src/FormBuilder.AuthApi -- migrate
dotnet run --no-build --project Backend/src/FormBuilder.FormApi -- migrate
# The launch profiles give the ports of just dev: AuthApi :8100, FormApi :8000.
nohup dotnet run --no-build --project Backend/src/FormBuilder.AuthApi > auth.log 2>&1 &
nohup dotnet run --no-build --project Backend/src/FormBuilder.FormApi > form.log 2>&1 &
(cd Frontend && nohup pnpm exec ng serve forms > ../ng.log 2>&1 &)
for _ in $(seq 180); do
    curl -sf localhost:4200/api/health > /dev/null && curl -sf localhost:4200/api/auth/health > /dev/null && break
    sleep 1
done
Mobile/scripts/seed.sh http://localhost:4200
