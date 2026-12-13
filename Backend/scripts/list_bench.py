"""Time the list endpoints on 10,000 forms, in a throwaway database.

Creates the catalog `list_bench` and the database of one tenant next to the dev database, seeds
them, starts its own API on :8020, prints p50, p95 and size per request, and drops both. Needs Postgres (`just db-up`).

Usage: uv run --no-project --with rich Backend/scripts/list_bench.py
"""

import statistics
import time
import urllib.request

from rich.console import Console
from rich.table import Table

from bench_api import SPLIT, api, database, login, percentile, psql, tenant, tenant_database

DB = "list_bench"
API = "http://localhost:8020"
RUNS = 40
TARGET_MS = 50
console = Console()

# 20 types with about 8 kB of questions, 1,000 batteries with 5 slots each, and 5,000 other
# forms. A third is pending, a third in progress and a third submitted with a snapshot.
SEED = """
INSERT INTO form_types (id, title, form_json, is_public, tenant_id, created_at, updated_at)
SELECT gen_random_uuid(), 'Survey ' || t,
       jsonb_build_object('pages', jsonb_build_array(jsonb_build_object('elements',
           (SELECT jsonb_agg(jsonb_build_object('type', 'text', 'name', 'q' || q,
                                                'title', 'Question ' || q || ' ' || md5(q::text || t::text)))
            FROM generate_series(1, 80) q)))),
       true, :'tenant', now() - t * interval '1 hour', now()
FROM generate_series(1, 20) t;

INSERT INTO battery_types (id, title, form_type_ids, tenant_id, created_at, updated_at)
SELECT gen_random_uuid(), 'Battery ' || t, ARRAY(SELECT id FROM form_types LIMIT 5),
       :'tenant', now(), now()
FROM generate_series(1, 5) t;

INSERT INTO batteries (id, battery_type_id, name, share_token, created_at, updated_at)
SELECT gen_random_uuid(), (ARRAY(SELECT id FROM battery_types))[1 + b % 5], 'Cohort ' || b,
       gen_random_uuid(), now() - b * interval '1 minute', now()
FROM generate_series(1, 1000) b;

INSERT INTO forms (id, form_type_id, battery_id, battery_order, name, share_token, answers_json, metrics_json,
                   form_json_snapshot, started_at, submitted_at, created_by_visitor, created_at, updated_at)
SELECT gen_random_uuid(), t.id, b.id, CASE WHEN b.id IS NULL THEN NULL ELSE (n - 1) % 5 END,
       CASE WHEN b.id IS NULL THEN 'Run ' || n || ' ' || md5(n::text) ELSE '' END, gen_random_uuid(),
       CASE WHEN n % 3 = 2 THEN (SELECT jsonb_object_agg('q' || q, md5(q::text || n::text))
                                 FROM generate_series(1, 20) q) ELSE '{}' END, '{}',
       CASE WHEN n % 3 = 2 THEN t.form_json ELSE '{}' END,
       CASE WHEN n % 3 > 0 THEN now() END, CASE WHEN n % 3 = 2 THEN now() - n * interval '1 second' END,
       false, now() - n * interval '1 minute', now()
FROM generate_series(1, 10000) n
JOIN (SELECT *, row_number() OVER () AS i FROM form_types) t ON t.i = 1 + n % 20
LEFT JOIN (SELECT id, row_number() OVER () AS i FROM batteries) b ON n <= 5000 AND b.i = 1 + (n - 1) / 5;
VACUUM ANALYZE;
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


def get(path: str, cookie: str) -> tuple[float, int]:
    request = urllib.request.Request(f"{API}/api{path}", headers={"Cookie": cookie})
    start = time.perf_counter()
    with urllib.request.urlopen(request) as response:
        size = len(response.read())
    return (time.perf_counter() - start) * 1000, size


def main() -> None:
    with database(DB):
        tenant_id = psql("SELECT id FROM tenants", DB).strip()
        psql(f"\\set tenant {tenant_id}\n{SEED}", tenant_database(tenant_id) if SPLIT else DB)
        with api(DB, API):
            measure(login(API))


def measure(cookie: str) -> None:
    table = Table(title=f"List endpoints, 10,000 forms, {RUNS} runs each, " + ("a database per tenant" if SPLIT else "one database"))
    for column in ("Caller", "Request", "p50 ms", "p95 ms", "kB"):
        table.add_column(column, justify="left" if column in ("Caller", "Request") else "right")
    slow = 0
    public = f"/tenants/{tenant(API, cookie)}"
    for caller, key, base in (("owner", cookie, ""), ("visitor", "", public)):
        for path in REQUESTS:
            if not key and not path.startswith(("/forms", "/batteries")) or not key and "counts" in path:
                continue
            for _ in range(5):
                get(base + path, key)
            runs = [get(base + path, key) for _ in range(RUNS)]
            times = [ms for ms, _ in runs]
            p95 = percentile(times, 0.95)
            slow += p95 > TARGET_MS
            table.add_row(caller, path, f"{statistics.median(times):.1f}",
                          f"[red]{p95:.1f}[/]" if p95 > TARGET_MS else f"{p95:.1f}", f"{runs[0][1] / 1000:.1f}")
    console.print(table)
    console.print(f"{slow} requests over {TARGET_MS} ms")


main()
