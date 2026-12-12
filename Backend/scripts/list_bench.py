"""Time the list endpoints on 10,000 forms, in a throwaway database.

Creates the database `list_bench` next to the dev database, seeds it, starts its own API on
:8020, prints p50, p95 and size per request, and drops the database. Needs Postgres (`just db-up`).

Usage: uv run --no-project --with rich Backend/scripts/list_bench.py
"""

import json
import os
import statistics
import subprocess
import sys
import time
import urllib.error
import urllib.request
from pathlib import Path

from rich.console import Console
from rich.table import Table

BACKEND = Path(__file__).resolve().parent.parent
DB = "list_bench"
API = "http://localhost:8020"
EMAIL, PASSWORD = "bench@example.com", "bench owner password"
RUNS = 40
TARGET_MS = 50
console = Console()

# 20 types with about 8 kB of questions, 1,000 batteries with 5 slots each, and 5,000 other
# forms. A third is pending, a third in progress and a third submitted with a snapshot.
SEED = """
INSERT INTO form_types (id, title, form_json, owner_id, created_at, updated_at)
SELECT gen_random_uuid(), 'Survey ' || t,
       jsonb_build_object('pages', jsonb_build_array(jsonb_build_object('elements',
           (SELECT jsonb_agg(jsonb_build_object('type', 'text', 'name', 'q' || q,
                                                'title', 'Question ' || q || ' ' || md5(q::text || t::text)))
            FROM generate_series(1, 80) q)))),
       (SELECT id FROM asp_net_users), now() - t * interval '1 hour', now()
FROM generate_series(1, 20) t;

INSERT INTO battery_types (id, title, form_type_ids, owner_id, created_at, updated_at)
SELECT gen_random_uuid(), 'Battery ' || t, ARRAY(SELECT id FROM form_types LIMIT 5),
       (SELECT id FROM asp_net_users), now(), now()
FROM generate_series(1, 5) t;

INSERT INTO batteries (id, battery_type_id, name, share_token, created_at, updated_at)
SELECT gen_random_uuid(), (ARRAY(SELECT id FROM battery_types))[1 + b % 5], 'Cohort ' || b,
       gen_random_uuid(), now() - b * interval '1 minute', now()
FROM generate_series(1, 1000) b;

INSERT INTO forms (id, form_type_id, battery_id, battery_order, name, share_token, answers_json, metrics_json,
                   form_json_snapshot, started_at, submitted_at, is_public, is_public_response, created_at, updated_at)
SELECT gen_random_uuid(), t.id, b.id, CASE WHEN b.id IS NULL THEN NULL ELSE (n - 1) % 5 END,
       CASE WHEN b.id IS NULL THEN 'Run ' || n || ' ' || md5(n::text) ELSE '' END, gen_random_uuid(),
       CASE WHEN n % 3 = 2 THEN (SELECT jsonb_object_agg('q' || q, md5(q::text || n::text))
                                 FROM generate_series(1, 20) q) ELSE '{}' END, '{}',
       CASE WHEN n % 3 = 2 THEN t.form_json ELSE '{}' END,
       CASE WHEN n % 3 > 0 THEN now() END, CASE WHEN n % 3 = 2 THEN now() - n * interval '1 second' END,
       false, false, now() - n * interval '1 minute', now()
FROM generate_series(1, 10000) n
JOIN (SELECT *, row_number() OVER () AS i FROM form_types) t ON t.i = 1 + n % 20
LEFT JOIN (SELECT id, row_number() OVER () AS i FROM batteries) b ON n <= 5000 AND b.i = 1 + (n - 1) / 5;
ANALYZE;
"""

REQUESTS = [
    "/forms",
    "/forms?pageSize=100",
    "/forms?page=400",
    "/forms?status=pending",
    "/forms?status=submitted&sort=-submittedAt",
    "/forms?sort=name",
    "/forms?sort=typeTitle",
    "/forms?search=survey%201",
    "/forms?search=nothing-like-this",
    "/forms/counts",
    "/batteries",
    "/batteries?status=in_progress",
    "/batteries?search=cohort%2099",
    "/form-types",
    "/battery-types",
]


def psql(sql: str, db: str = DB) -> str:
    cmd = ["docker", "compose", "-f", str(BACKEND / "docker-compose.yml"), "exec", "-T", "db",
           "psql", "-qAt", "-v", "ON_ERROR_STOP=1", "-U", "questionnaire_user", "-d", db]
    done = subprocess.run(cmd, input=sql, text=True, capture_output=True)
    if done.returncode:
        sys.exit(done.stderr)
    return done.stdout


def api(*args: str, **kwargs):
    env = os.environ | {"DB_NAME": DB, "ASPNETCORE_URLS": API, "ASPNETCORE_ENVIRONMENT": "Production",
                        "Logging__LogLevel__Default": "Warning"}
    dll = BACKEND / "src/FormBuilder.Api/bin/Release/net10.0/FormBuilder.Api.dll"
    return ["dotnet", str(dll), *args], {"env": env, "cwd": BACKEND, **kwargs}


def get(path: str, cookie: str) -> tuple[float, int]:
    request = urllib.request.Request(f"{API}/api{path}", headers={"Cookie": cookie})
    start = time.perf_counter()
    with urllib.request.urlopen(request) as response:
        size = len(response.read())
    return (time.perf_counter() - start) * 1000, size


def login() -> str:
    body = json.dumps({"email": EMAIL, "password": PASSWORD}).encode()
    request = urllib.request.Request(f"{API}/api/auth/login?useCookies=true", body,
                                     {"Content-Type": "application/json"})
    with urllib.request.urlopen(request) as response:
        return response.headers["Set-Cookie"].split(";")[0]


def wait_until_up() -> None:
    for _ in range(60):
        try:
            urllib.request.urlopen(f"{API}/api/health").close()
            return
        except (urllib.error.URLError, ConnectionError):
            time.sleep(0.5)
    sys.exit("the API did not start")


def main() -> None:
    subprocess.run(["dotnet", "build", str(BACKEND / "src/FormBuilder.Api"), "-c", "Release", "-v", "q", "--nologo"],
                   check=True, stdout=subprocess.DEVNULL)
    psql(f"DROP DATABASE IF EXISTS {DB} WITH (FORCE)", "postgres")
    psql(f"CREATE DATABASE {DB}", "postgres")
    server = None
    try:
        for args, stdin in ((["migrate"], None), (["create-user", EMAIL], PASSWORD + "\n")):
            cmd, kwargs = api(*args, input=stdin, text=True, check=True, stdout=subprocess.DEVNULL)
            subprocess.run(cmd, **kwargs)
        psql(SEED)
        cmd, kwargs = api(stdout=subprocess.DEVNULL)
        server = subprocess.Popen(cmd, **kwargs)
        wait_until_up()
        cookie = login()

        table = Table(title=f"List endpoints, 10,000 forms, {RUNS} runs each")
        for column in ("Caller", "Request", "p50 ms", "p95 ms", "kB"):
            table.add_column(column, justify="left" if column in ("Caller", "Request") else "right")
        slow = 0
        for caller, key in (("owner", cookie), ("visitor", "")):
            for path in REQUESTS:
                if not key and not path.startswith(("/forms", "/batteries")) or not key and "counts" in path:
                    continue
                for _ in range(5):
                    get(path, key)
                runs = [get(path, key) for _ in range(RUNS)]
                times = sorted(ms for ms, _ in runs)
                p95 = times[int(len(times) * 0.95) - 1]
                slow += p95 > TARGET_MS
                table.add_row(caller, path, f"{statistics.median(times):.1f}",
                              f"[red]{p95:.1f}[/]" if p95 > TARGET_MS else f"{p95:.1f}", f"{runs[0][1] / 1000:.1f}")
        console.print(table)
        console.print(f"{slow} requests over {TARGET_MS} ms")
    finally:
        if server:
            server.terminate()
            server.wait()
        psql(f"DROP DATABASE IF EXISTS {DB} WITH (FORCE)", "postgres")


main()
