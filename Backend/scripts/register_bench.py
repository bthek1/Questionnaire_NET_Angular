"""Time from a registration until the new tenant can create its first form type.

Runs its own API instance on :8023 with Tenancy:SplitDatabases on, in throwaway databases. Like the
app, a client that gets 503 "setting up" asks again after 1 s. Two rounds: one registration at a
time, then all at once. Needs Postgres (`just db-up`).

Usage: uv run --no-project --with rich Backend/scripts/register_bench.py
"""

import json
import statistics
import time
import urllib.error
import urllib.request
from concurrent.futures import ThreadPoolExecutor

from rich.console import Console
from rich.table import Table

from bench_api import PASSWORD, api, database, percentile, psql

DB = "register_bench"
URL = "http://localhost:8023"
TENANTS = 20
TARGET_MS = 5000
RETRY_S = 1
SPLIT = {"Tenancy__SplitDatabases": "true"}


def post(path: str, body: dict, cookie: str = "") -> str:
    """The session cookie in the answer, if any."""
    request = urllib.request.Request(URL + path, json.dumps(body).encode(),
                                     {"Content-Type": "application/json", "Cookie": cookie})
    with urllib.request.urlopen(request, timeout=30) as response:
        return response.headers.get("Set-Cookie", "").split(";")[0]


def register(name: str) -> float:
    start = time.perf_counter()
    account = {"email": f"{name}@example.com", "password": PASSWORD}
    post("/api/auth/register", account)
    cookie = post("/api/auth/login?useCookies=true", account)
    while True:
        try:
            post("/api/form-types", {"title": "First", "formJson": {}}, cookie)
            return (time.perf_counter() - start) * 1000
        except urllib.error.HTTPError as e:
            if e.code != 503:
                raise
            time.sleep(RETRY_S)


def main() -> None:
    table = Table(title=f"Registration to first form type, {TENANTS} tenants")
    for column in ("Round", "p50 ms", "p95 ms", "max ms"):
        table.add_column(column, justify="left" if column == "Round" else "right")
    with (database(DB, **SPLIT),
          api(DB, URL, Auth__AllowRegistration="true", Auth__RateLimitPerMinute="1000", **SPLIT)):
        rounds = {"one at a time": [register(f"one{i}") for i in range(TENANTS)]}
        with ThreadPoolExecutor(TENANTS) as pool:
            rounds["all at once"] = list(pool.map(register, [f"all{i}" for i in range(TENANTS)]))
        connections = psql(f"SELECT count(*) FROM pg_stat_activity WHERE datname = '{DB}' OR datname LIKE 'tenant_%'", "postgres")
        for name, times in rounds.items():
            p95 = percentile(times, 0.95)
            table.add_row(name, f"{statistics.median(times):.0f}",
                          f"[red]{p95:.0f}[/]" if p95 > TARGET_MS else f"{p95:.0f}", f"{max(times):.0f}")
    console = Console()
    console.print(table)
    console.print(f"Database connections after it, for {2 * TENANTS + 1} tenants: {connections.strip()}")


main()
