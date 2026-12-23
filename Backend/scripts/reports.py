"""Reports over every tenant of the development server: `just events-report`, `just mq-report`,
and `just audit-report`.

Reads the catalog, the auth database (for the names of the tenants) and the database of each
tenant. DB_NAME and AUTH_DB_NAME change the names of the first two, as they do for the API.
Read only. Exits with 1 when a tenant database cannot be read.

Usage: uv run --no-project --with rich Backend/scripts/reports.py events|outbox|audit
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
CATALOG = os.environ.get("DB_NAME", "form_builder_catalog")
AUTH = os.environ.get("AUTH_DB_NAME", "form_builder_auth")
console = Console()

# Visitor and respondent rows of command_log (issue #31): owner rows always have a user.
EVENTS = """
WITH visitors AS (SELECT * FROM command_log WHERE user_id IS NULL),
     signed AS (SELECT min(at) AS first_at FROM visitors WHERE visitor_id IS NOT NULL),
     recent AS (SELECT visitors.* FROM visitors, signed WHERE at >= first_at)
SELECT count(*) AS submitted,
       count(events_match) AS with_log,
       count(*) FILTER (WHERE NOT events_match) AS mismatched,
       count(*) FILTER (WHERE event_gaps > 0) AS with_gaps,
       (SELECT count(*) FROM recent) AS events,
       (SELECT count(*) FROM recent WHERE visitor_id IS NULL) AS unsigned,
       (SELECT count(*) FROM (SELECT entity_id FROM recent WHERE seq IS NOT NULL
                              GROUP BY entity_id HAVING count(DISTINCT visitor_id) > 1) f) AS shared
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

# The change history: owner edits (issue #26), visitor writes and respondent commands (issue #31). Bytes of a row are pg_column_size of the whole row;
# the table size adds the indexes and the page overhead.
AUDIT = """
SELECT count(*) AS rows,
       count(*) FILTER (WHERE user_id IS NOT NULL) AS owner,
       count(*) FILTER (WHERE user_id IS NULL AND seq IS NULL) AS visitor,
       count(*) FILTER (WHERE seq IS NOT NULL) AS respondent,
       coalesce(sum(pg_column_size(c.*)), 0)::bigint AS row_bytes,
       pg_total_relation_size('command_log') AS table_bytes
FROM command_log c
"""

AUDIT_COMMANDS = """
SELECT command, count(*) AS rows, sum(pg_column_size(c.*))::bigint AS bytes FROM command_log c GROUP BY command
"""

AUDIT_LARGEST = """
SELECT at, command, entity, label, pg_column_size(c.*) AS bytes FROM command_log c ORDER BY bytes DESC LIMIT 5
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


def databases() -> list[tuple[str, str]]:
    """(label, database) for each tenant with forms. The label is its name, or its id when the auth
    database does not know it."""
    names = {t["id"]: t["name"] for t in query(AUTH, "SELECT id, name FROM tenants")}
    tenants = query(CATALOG, "SELECT id FROM tenants WHERE provisioned_at IS NOT NULL ORDER BY created_at")
    return [(names.get(t["id"], t["id"]), f"tenant_{t['id'].replace('-', '')}") for t in tenants]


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


def events(sources: list[tuple[str, str]]) -> int:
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


def outbox(sources: list[tuple[str, str]]) -> int:
    rows, failed = read(sources, OUTBOX)
    show("Outbox", rows, {"unpublished": "Unpublished", "published": "Published, 7 days"}, {"unpublished"})
    if oldest := max((row["oldest_s"] for _, row in rows), default=0):
        console.print(f"The oldest unpublished row has waited {oldest} s.")
    console.print(f"Processed messages, 7 days: {query(AUTH, 'SELECT count(*) AS n FROM processed_messages')[0]['n']}")
    return failed


def audit(sources: list[tuple[str, str]]) -> int:
    rows, failed = read(sources, AUDIT)
    show("Change history (command_log)", rows,
         {"rows": "Rows", "owner": "Owner", "visitor": "Visitor", "respondent": "Respondent",
          "row_bytes": "Row bytes", "table_bytes": "Table bytes"})

    commands, _ = read(sources, AUDIT_COMMANDS)
    totals: dict[str, list[int]] = {}
    for _, row in commands:
        total = totals.setdefault(row["command"], [0, 0])
        total[0] += row["rows"]
        total[1] += row["bytes"]
    table = Table("Command", title="By command, all tenants")
    table.add_column("Rows", justify="right")
    table.add_column("Bytes", justify="right")
    table.add_column("Bytes per row", justify="right")
    for command, (count, size) in sorted(totals.items(), key=lambda t: -t[1][1]):
        table.add_row(command, str(count), str(size), str(size // count))
    console.print(table)

    largest, _ = read(sources, AUDIT_LARGEST)
    if largest:
        table = Table("Tenant", title="Largest rows")
        for column in ("At", "Command", "Entity", "Label", "Bytes"):
            table.add_column(column, justify="right" if column == "Bytes" else "left")
        for label, row in sorted(largest, key=lambda r: -r[1]["bytes"])[:5]:
            table.add_row(escape(label), row["at"][:19], row["command"], row["entity"], escape(row["label"]), str(row["bytes"]))
        console.print(table)
    return failed


def main() -> None:
    report = {"events": events, "outbox": outbox, "audit": audit}[sys.argv[1]]
    try:
        sources = databases()
        console.print(f"Reading {CATALOG}, {AUTH} and {len(sources)} tenant databases")
        sys.exit(1 if report(sources) else 0)
    except DatabaseError as e:
        sys.exit(str(e))


if __name__ == "__main__":
    main()
