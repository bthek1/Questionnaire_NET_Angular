"""Count the database connections of two API instances while every tenant is in use.

Runs its own instances on :8025 and :8026, in throwaway databases. Each tenant reads its form
types on both instances: first with pauses, as people do, then 20 requests at a time without one.
A request that fails is counted. Needs Postgres (`just db-up`).

Usage: uv run --no-project --with rich Backend/scripts/connection_bench.py [tenants]
"""

import json
import sys
import threading
import time
import urllib.error
import urllib.request
from concurrent.futures import ThreadPoolExecutor

from rich.console import Console
from rich.table import Table

from bench_api import PASSWORD, api, database, psql

DB = "connection_bench"
URLS = ("http://localhost:8025", "http://localhost:8026")
TENANTS = int(sys.argv[1]) if len(sys.argv) > 1 else 40
SECONDS = 60
# Issue #23: at most 95 of the server's 100, the auth database included.
TARGET = 95
COUNT = f"SELECT count(*) FROM pg_stat_activity WHERE datname IN ('{DB}', '{DB}_auth') OR datname LIKE 'tenant_%'"


def call(url: str, body: dict | None = None, cookie: str = "") -> str:
    request = urllib.request.Request(url, None if body is None else json.dumps(body).encode(),
                                     {"Content-Type": "application/json", "Cookie": cookie})
    with urllib.request.urlopen(request, timeout=30) as response:
        response.read()
        return response.headers.get("Set-Cookie", "").split(";")[0]


def session(i: int) -> str:
    """A new tenant whose database is ready: its first request makes it."""
    account = {"email": f"c{i}@example.com", "password": PASSWORD}
    call(f"{URLS[0]}/api/auth/register", account)
    cookie = call(f"{URLS[0]}/api/auth/login?useCookies=true", account)
    while True:
        try:
            call(f"{URLS[0]}/api/form-types", cookie=cookie)
            return cookie
        except urllib.error.HTTPError as e:
            if e.code != 503:
                raise
            time.sleep(0.5)


def use(cookies: list[str], workers: int, every: float) -> tuple[int, int, int]:
    """(requests, failed, most connections) of each tenant on each instance, once per `every` seconds."""
    failed, requests, most = [], 0, 0
    stop = threading.Event()

    def sample() -> None:
        nonlocal most
        while not stop.wait(1):
            most = max(most, int(psql(COUNT, "postgres")))

    def read(target: tuple[str, str]) -> None:
        try:
            call(f"{target[0]}/api/form-types", cookie=target[1])
        except (urllib.error.URLError, OSError) as e:
            failed.append(e)

    sampler = threading.Thread(target=sample)
    sampler.start()
    targets = [(url, cookie) for cookie in cookies for url in URLS]
    end = time.monotonic() + SECONDS
    with ThreadPoolExecutor(workers) as pool:
        while time.monotonic() < end:
            for target in targets:
                pool.submit(read, target)
                requests += 1
                time.sleep(every / len(targets))
            while pool._work_queue.qsize() > workers:
                time.sleep(0.01)
    stop.set()
    sampler.join()
    return requests, len(failed), most


def main() -> None:
    settings = {"Auth__AllowRegistration": "true", "Auth__RateLimitPerMinute": "10000"}
    table = Table(title=f"Connections of 2 API instances, {TENANTS} tenants in use")
    for column in ("Each tenant, on each instance", "Requests", "Failed", "Most connections"):
        table.add_column(column, justify="left" if column.startswith("Each") else "right")
    with database(DB), api(DB, URLS[0], **settings), api(DB, URLS[1], **settings):
        cookies = [session(i) for i in range(TENANTS)]
        for name, workers, every in (("once in 30 s", 4, 30), ("once in 5 s", 8, 5), ("all the time", 20, 0)):
            requests, failed, most = use(cookies, workers, every)
            table.add_row(name, str(requests), f"[red]{failed}[/]" if failed else "0",
                          f"[red]{most}[/]" if most >= TARGET else str(most))
    Console().print(table)


main()
