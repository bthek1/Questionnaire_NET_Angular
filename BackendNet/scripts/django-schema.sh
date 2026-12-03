#!/usr/bin/env bash
# Regenerate tests/.../Fixtures/django_schema.sql from the Django models.
# Builds tables straight from the models (like pytest --no-migrations) because
# Django's migration 0003 cannot run on an empty database.
set -euo pipefail

root="$(cd "$(dirname "$0")/../.." && pwd)"
out="$root/BackendNet/tests/QuestionnaireBuilder.Api.Tests/Fixtures/django_schema.sql"
name="qnet-django-schema-$$"
port=55433

docker run -d --rm --name "$name" -e POSTGRES_PASSWORD=pw -e POSTGRES_USER=u -e POSTGRES_DB=d \
  -p "127.0.0.1:$port:5432" postgres:16-alpine >/dev/null
trap 'docker rm -f "$name" >/dev/null' EXIT
until docker exec "$name" pg_isready -U u -d d -q; do sleep 1; done
sleep 1

export DB_HOST=127.0.0.1 DB_PORT=$port DB_NAME=d DB_USER=u DB_PASSWORD=pw
cd "$root/Backend"
.venv/bin/python manage.py migrate contenttypes -v0
.venv/bin/python manage.py migrate auth -v0
.venv/bin/python manage.py shell -v0 -c "
from django.db import connection
from questionnaires.models import Battery, BatteryType, Questionnaire, QuestionnaireType
with connection.schema_editor() as e:
    for m in (QuestionnaireType, BatteryType, Battery, Questionnaire):
        e.create_model(m)
"

{
  echo "-- Django model schema for the questionnaires app (pg_dump --schema-only), used to test EF adoption of a Django database."
  echo "-- Regenerate with scripts/django-schema.sh while Backend/ still exists."
  echo "CREATE TABLE public.auth_user (id serial PRIMARY KEY);"
  docker exec "$name" pg_dump -U u -d d --schema-only --no-owner --no-privileges -t 'questionnaires_*' \
    | grep -vE '^(--|SET |SELECT pg_catalog|\\(un)?restrict|$)'
} > "$out"
echo "wrote $out"
