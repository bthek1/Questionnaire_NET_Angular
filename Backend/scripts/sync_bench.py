"""Time how fast a change to a form reaches another client through the live stream.

One client appends an event. The other hears the signal on its stream and loads the event.
Runs its own API instances on :8021 and :8022, in a throwaway database: first one instance with
signals in memory, then both clients on different instances with RabbitMQ between them. Needs
Postgres and the broker at RABBITMQ_URL; `just sync-bench` sets both up. The browser adds up to 300 ms before it sends; e2e/live-sync.spec.ts measures
that too.

Usage: uv run --no-project --with rich Backend/scripts/sync_bench.py
"""

import json
import os
import statistics
import threading
import time
import urllib.request
from contextlib import ExitStack
from datetime import UTC, datetime
from queue import Queue

from rich.console import Console
from rich.table import Table

from bench_api import SPLIT, api, database, login, percentile, tenant

DB = "sync_bench"
CHANGES = 100
TARGET_MS = 500
console = Console()


def call(url: str, body: dict | None = None, cookie: str = "") -> bytes:
    data = None if body is None else json.dumps(body).encode()
    request = urllib.request.Request(url, data, {"Content-Type": "application/json", "Cookie": cookie})
    with urllib.request.urlopen(request, timeout=30) as response:
        return response.read()


def listen(events_url: str, loaded: Queue) -> None:
    """Puts (seq, time) for each event once it is loaded, as the page does after a signal."""
    known = -1
    with urllib.request.urlopen(f"{events_url}/stream", timeout=60) as stream:
        loaded.put((None, 0.0))
        for line in stream:
            if not line.startswith(b"data:"):
                continue
            signal = json.loads(line[5:])
            if signal["seq"] is None or signal["seq"] <= known:
                continue
            for event in json.loads(call(f"{events_url}?after={known}")):
                known = event["seq"]
                loaded.put((known, time.perf_counter()))


def measure(write_to: str, read_from: str) -> list[float]:
    cookie = login(write_to)
    kind = json.loads(call(f"{write_to}/api/form-types", {"title": "Bench", "formJson": {}}, cookie))
    form = json.loads(call(f"{write_to}/api/forms", {"formTypeId": kind["id"], "name": "Bench"}, cookie))
    path = f"/api/tenants/{tenant(write_to, cookie)}/forms/by-token/{form['shareToken']}/events"

    loaded: Queue = Queue()
    threading.Thread(target=listen, args=(read_from + path, loaded), daemon=True).start()
    loaded.get(timeout=10)

    times = []
    for seq in range(CHANGES):
        event = {"seq": seq, "type": "value_changed", "at": datetime.now(UTC).isoformat(),
                 "payload": {"name": "q1", "value": seq}}
        start = time.perf_counter()
        call(write_to + path, {"events": [event]})
        got, at = loaded.get(timeout=10)
        assert got == seq, f"expected seq {seq}, got {got}"
        times.append((at - start) * 1000)
    return times


def main() -> None:
    first, second = "http://localhost:8021", "http://localhost:8022"
    broker = os.environ["RABBITMQ_URL"]
    table = Table(title=f"Append to loaded elsewhere, {CHANGES} changes, " + ("a database per tenant" if SPLIT else "one database"))
    for column in ("Route", "p50 ms", "p95 ms", "max ms"):
        table.add_column(column, justify="left" if column == "Route" else "right")
    with database(DB):
        for route, urls, url in (("one API instance", [first], ""), ("two, through RabbitMQ", [first, second], broker)):
            with ExitStack() as running:
                for instance in urls:
                    running.enter_context(api(DB, instance, RABBITMQ_URL=url))
                times = measure(urls[0], urls[-1])
            p95 = percentile(times, 0.95)
            table.add_row(route, f"{statistics.median(times):.1f}",
                          f"[red]{p95:.1f}[/]" if p95 > TARGET_MS else f"{p95:.1f}", f"{max(times):.1f}")
    console.print(table)


main()
