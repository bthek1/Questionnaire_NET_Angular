#!/usr/bin/env bash
# Makes sure the server has an open public form, for `device.py --live`: registers (or signs in)
# the mobile check account, then creates a public form type and one form of it, and a battery type
# of two forms (device.py creates its battery as a visitor), and the Feature Showcase for the
# Appium tests.
#   Mobile/scripts/seed.sh [origin]   default http://localhost:4200 (the dev proxy)
# Needs registration on (Development) or the account made once with just net-create-user.
set -euo pipefail
origin=${1:-http://localhost:4200}
email=mobile-check@example.com
password="mobile check password"
jar=$(mktemp)
trap 'rm -f "$jar"' EXIT
call() { curl -sS -b "$jar" -c "$jar" -H 'Content-Type: application/json' "$@"; }

call -o /dev/null -X POST "$origin/api/auth/register" -d "{\"email\":\"$email\",\"password\":\"$password\"}" || true
call -f -o /dev/null -X POST "$origin/api/auth/login?useCookies=true" -d "{\"email\":\"$email\",\"password\":\"$password\"}"
call -f -o /dev/null -X POST "$origin/api/auth/token"

# The first request of a new organisation waits while its database is made (503 setting-up).
survey='{"pages":[{"name":"p1","elements":[{"type":"text","name":"name","title":"Your name"}]}]}'
for _ in $(seq 30); do
    status=$(call -o /tmp/seed-type.json -w '%{http_code}' -X POST "$origin/api/form-types" \
        -d "{\"title\":\"Mobile check\",\"formJson\":$survey,\"isPublic\":true}")
    [ "$status" != 503 ] && break
    sleep 1
done
[ "$status" = 201 ] || { echo "Creating the form type failed: $status $(cat /tmp/seed-type.json)"; exit 1; }
type=$(python3 -c "import json;print(json.load(open('/tmp/seed-type.json'))['id'])")
call -f -o /dev/null -X POST "$origin/api/forms" -d "{\"formTypeId\":\"$type\",\"name\":\"Mobile check $(date -u +%FT%RZ)\"}"
second='{"pages":[{"name":"p1","elements":[{"type":"text","name":"town","title":"Your town"}]}]}'
town=$(call -f -X POST "$origin/api/form-types" -d "{\"title\":\"Mobile check town\",\"formJson\":$second,\"isPublic\":true}" \
    | python3 -c "import json,sys;print(json.load(sys.stdin)['id'])")
call -f -o /dev/null -X POST "$origin/api/battery-types" -d "{\"title\":\"Mobile check battery\",\"formTypeIds\":[\"$type\",\"$town\"]}"
showcase=$(dirname "$0")/../../Docs/SurveyJS/question-types-showcase.survey.json
python3 -c 'import json,sys;print(json.dumps({"title":"Mobile check showcase","isPublic":True,"formJson":json.load(open(sys.argv[1]))}))' "$showcase" \
    | call -f -o /dev/null -X POST "$origin/api/form-types" -d @-
echo "Seeded an open public form, a battery type and the showcase on $origin."
