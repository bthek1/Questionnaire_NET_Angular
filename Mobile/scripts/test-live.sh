#!/usr/bin/env bash
# The Core tests against real APIs, as the app on a phone would call them through the dev proxy.
# Starts its own AuthApi (:8110) and FormApi (:8010), so it never touches the servers of just dev.
# Needs Postgres (just db-up) and the e2e owner account (Frontend/e2e/auth.setup.ts).
# The test with a second organisation also needs the mobile check account (Mobile/scripts/seed.sh).
set -euo pipefail
cd "$(dirname "$0")/../.."
logs=$(mktemp -d)
dotnet build Backend -v q --nologo > /dev/null
export ASPNETCORE_ENVIRONMENT=Development
ASPNETCORE_URLS=http://localhost:8110 dotnet run --no-build --no-launch-profile --project Backend/src/FormBuilder.AuthApi > "$logs/auth.log" 2>&1 &
auth=$!
ASPNETCORE_URLS=http://localhost:8010 AUTH_URL=http://localhost:8110 dotnet run --no-build --no-launch-profile --project Backend/src/FormBuilder.FormApi > "$logs/form.log" 2>&1 &
form=$!
trap 'pkill -P $auth; pkill -P $form; kill $auth $form 2>/dev/null || true' EXIT
for _ in $(seq 60); do
    curl -sf localhost:8010/api/health > /dev/null && curl -sf localhost:8110/api/auth/health > /dev/null && break
    sleep 1
done
cd Mobile
MOBILE_API_URL=http://localhost:8010 MOBILE_AUTH_URL=http://localhost:8110 dotnet test tests/FormBuilder.Mobile.Tests --nologo -v q
