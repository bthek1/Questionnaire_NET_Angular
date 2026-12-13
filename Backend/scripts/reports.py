"""Reports over every tenant of the development server: `just events-report` and `just mq-report`.

Reads the catalog and the database of each tenant, or questionnaire_db while there is no catalog.
Tenancy__SplitDatabases=true or false overrides that choice, and DB_NAME the name of the catalog or
the one database. Both are settings of the API too.
Read only. Exits with 1 when a tenant database cannot be read.

Usage: uv run --no-project --with rich Backend/scripts/reports.py events|outbox
"""

import json
import os
import subprocess
import sys
from pathlib import Path

from rich.console import Console
from rich.markup import escape
from rich.table import Table

COMPOSE = Path(__file__).resolve().parent.parent / "docker-compose.yml"
ONE = os.environ.get("DB_NAME", "questionnaire_db")
CATALOG = os.environ.get("DB_NAME", "form_builder_catalog")
console = Console()

EVENTS = """
WITH signed AS (SELECT min(id) AS first_id FROM form_events WHERE visitor_id IS NOT NULL),
     recent AS (SELECT form_events.* FROM form_events, signed WHERE id >= first_id)
SELECT count(*) AS submitted,
       count(events_match) AS with_log,
       count(*) FILTER (WHERE NOT events_match) AS mismatched,
       count(*) FILTER (WHERE event_gaps > 0) AS with_gaps,
       (SELECT count(*) FROM recent) AS events,
       (SELECT count(*) FROM recent WHERE visitor_id IS NULL) AS unsigned,
       (SELECT count(*) FROM (SELECT form_id FROM recent WHERE seq IS NOT NULL
                              GROUP BY form_id HAVING count(DISTINCT visitor_id) > 1) f) AS shared
FROM forms WHERE submitted_at IS NOT NULL
"""

PROBLEMS = """
SELECT id, submitted_at, events_match, event_gaps FROM forms
WHERE submitted_at IS NOT NULL AND (NOT events_match OR event_gaps > 0)
ORDER BY submitted_at DESC LIMIT 10
"""

OUTBOX = """
SELECT count(*) FILTER (WHERE published_at IS NULL) AS unpublished,
       coalesce(extract(epoch FROM now() - min(created_at) FILTER (WHERE published_at IS NULL)), 0)::int AS oldest_s,
       count(published_at) AS published
FROM outbox_messages
"""


class DatabaseError(Exception):
    pass


def query(db: str, sql: str) -> list[dict]:
    cmd = ["docker", "compose", "-f", str(COMPOSE), "exec", "-T", "db", "psql", "-qAt",
           "-v", "ON_ERROR_STOP=1", "-U", "questionnaire_user", "-d", db]
    done = subprocess.run(cmd, input=f"SELECT row_to_json(r) FROM ({sql}) r", text=True, capture_output=True)
    if done.returncode:
        raise DatabaseError(done.stderr.strip())
    return [json.loads(line) for line in done.stdout.splitlines()]


def databases() -> tuple[str, list[tuple[str, str]]]:
    """The database with the accounts, and (label, database) for each one with forms."""
    setting = os.environ.get("Tenancy__SplitDatabases", "").lower()
    split = setting == "true" or not setting and bool(
        query("postgres", f"SELECT 1 FROM pg_database WHERE datname = '{CATALOG}'"))
    if not split:
        return ONE, [("all tenants", ONE)]
    tenants = query(CATALOG, "SELECT id, name FROM tenants WHERE provisioned_at IS NOT NULL ORDER BY created_at")
    return CATALOG, [(t["name"], f"tenant_{t['id'].replace('-', '')}") for t in tenants]


def read(sources: list[tuple[str, str]], sql: str) -> tuple[list[tuple[str, dict]], int]:
    """(label, row) for each row of each database. One that fails does not stop the others."""
    rows, failed = [], 0
    for label, db in sources:
        try:
            rows += [(label, row) for row in query(db, sql)]
        except DatabaseError as e:
            failed += 1
            console.print(f"[red]Could not read {db} ({escape(label)}):[/] {escape(str(e))}")
    return rows, failed


def show(title: str, rows: list[tuple[str, dict]], columns: dict[str, str], zero: set[str] = frozenset()) -> None:
    """A row per tenant, then the total. Numbers in `zero` are red when they are not 0."""
    table = Table(title=title, show_footer=True)
    table.add_column("Tenant", footer=f"Total of {len(rows)}")
    total = {key: sum(row[key] for _, row in rows) for key in columns}

    def cell(key: str, value: int) -> str:
        return f"[red]{value}[/]" if key in zero and value else str(value)

    for key, name in columns.items():
        table.add_column(name, justify="right", footer=cell(key, total[key]))
    for label, row in rows:
        table.add_row(escape(label), *(cell(key, row[key]) for key in columns))
    console.print(table)


def events(sources: list[tuple[str, str]], _: str) -> int:
    rows, failed = read(sources, EVENTS)
    show("Event log of the submitted forms", rows,
         {"submitted": "Submitted", "with_log": "With a log", "mismatched": "Mismatched", "with_gaps": "With gaps"},
         {"mismatched", "with_gaps"})
    logged = sum(row["with_log"] for _, row in rows)
    for name, key in (("Mismatch", "mismatched"), ("Gap", "with_gaps")):
        count = sum(row[key] for _, row in rows)
        console.print(f"{name} rate: {100 * count / logged:.1f}%" if logged else f"{name} rate: no submitted form has a log")

    problems, _ = read([s for s in sources if any(s[0] == label and (row["mismatched"] or row["with_gaps"])
                                                  for label, row in rows)], PROBLEMS)
    if problems:
        table = Table("Tenant", title="Latest problem forms")
        for column in ("Form", "Submitted", "Log matches", "Gaps"):
            table.add_column(column, no_wrap=True)
        for label, row in sorted(problems, key=lambda p: p[1]["submitted_at"], reverse=True)[:10]:
            table.add_row(escape(label), row["id"], row["submitted_at"][:19], str(row["events_match"]), str(row["event_gaps"]))
        console.print(table)

    show("Events since the first one with a visitor signature", rows,
         {"events": "Events", "unsigned": "Unsigned", "shared": "Forms with many browsers"}, {"unsigned"})
    return failed


def outbox(sources: list[tuple[str, str]], accounts: str) -> int:
    rows, failed = read(sources, OUTBOX)
    show("Outbox", rows, {"unpublished": "Unpublished", "published": "Published, 7 days"}, {"unpublished"})
    if oldest := max((row["oldest_s"] for _, row in rows), default=0):
        console.print(f"The oldest unpublished row has waited {oldest} s.")
    console.print(f"Processed messages, 7 days: {query(accounts, 'SELECT count(*) AS n FROM processed_messages')[0]['n']}")
    return failed


def main() -> None:
    report = {"events": events, "outbox": outbox}[sys.argv[1]]
    try:
        accounts, sources = databases()
        console.print(f"Reading {accounts}" + (f" and {len(sources)} tenant databases" if accounts == CATALOG else ""))
        sys.exit(1 if report(sources, accounts) else 0)
    except DatabaseError as e:
        sys.exit(str(e))


if __name__ == "__main__":
    main()
