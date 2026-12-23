"""Back up and restore the database of one tenant, on the development server.

<tenant> is its id, its name or the email of one of its users. A backup holds the answers of real
people: it is readable by you only, and backups/ is not in git. The users and the name of the
tenant are in the auth database, so neither command touches them.

A restore goes to a new database first, which then takes the place of the old one. The old one
stays under another name, so a failure or a wrong file loses nothing. The API can stay up: each
connection that it has open to the old database fails once with a 500.

Usage: uv run --no-project --with rich Backend/scripts/tenant_backup.py backup <tenant>
       uv run --no-project --with rich Backend/scripts/tenant_backup.py restore <tenant> <file>
"""

import os
import re
import subprocess
import sys
from datetime import UTC, datetime
from pathlib import Path

from rich.console import Console
from rich.markup import escape

from reports import AUTH, CATALOG, COMPOSE, DatabaseError, query

BACKUPS = Path(__file__).resolve().parent.parent / "backups"
TABLES = ("form_types", "forms", "battery_types", "batteries", "command_log")
USER = "questionnaire_user"
console = Console()


def in_db_container(*args: str, stdin=None, stdout=subprocess.PIPE) -> subprocess.CompletedProcess:
    done = subprocess.run(["docker", "compose", "-f", str(COMPOSE), "exec", "-T", "db", *args],
                          stdin=stdin, stdout=stdout, stderr=subprocess.PIPE)
    if done.returncode:
        raise DatabaseError(done.stderr.decode().strip())
    return done


def execute(sql: str) -> None:
    in_db_container("psql", "-qAt", "-v", "ON_ERROR_STOP=1", "-U", USER, "-d", "postgres", "-c", sql)


def find(wanted: str) -> str:
    """The database of the tenant."""
    ready = {r["id"] for r in query(CATALOG, "SELECT id FROM tenants WHERE provisioned_at IS NOT NULL")}
    rows = query(AUTH, "SELECT t.id, t.name, array_remove(array_agg(u.email), NULL) AS emails FROM tenants t"
                       " LEFT JOIN asp_net_users u ON u.tenant_id = t.id GROUP BY t.id")
    found = [r["id"] for r in rows if r["id"] in ready
             if wanted.lower() in (r["id"], r["id"].replace("-", ""), r["name"].lower(), *map(str.lower, r["emails"]))]
    if len(found) != 1:
        raise DatabaseError(f"{len(found)} tenants have the id, name or user '{wanted}'.")
    return f"tenant_{found[0].replace('-', '')}"


def counts(db: str) -> str:
    row = query(db, "SELECT " + ", ".join(f"(SELECT count(*) FROM {t}) AS {t}" for t in TABLES))[0]
    return ", ".join(f"{row[t]} {t}" for t in TABLES)


def backup(tenant: str) -> Path:
    db = find(tenant)
    BACKUPS.mkdir(mode=0o700, exist_ok=True)
    file = BACKUPS / f"{db}_{datetime.now(UTC):%Y%m%dT%H%M%SZ}.dump"
    part = file.with_suffix(".part")
    try:
        with os.fdopen(os.open(part, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600), "wb") as out:
            in_db_container("pg_dump", "-Fc", "-U", USER, "-d", db, stdout=out)
        # A dump that is cut off has no readable table of contents.
        contents(part)
        part.rename(file)
    finally:
        part.unlink(missing_ok=True)
    console.print(f"Backed up {db}: {counts(db)}", soft_wrap=True)
    console.print(str(file), soft_wrap=True)
    return file


def contents(file: Path) -> str:
    with file.open("rb") as dump:
        return in_db_container("pg_restore", "-l", stdin=dump).stdout.decode()


def restore(tenant: str, file: Path) -> str:
    """The name that the old database has now."""
    db = find(tenant)
    source = re.search(r"dbname: (\S+)", contents(file))
    if source is None or source[1] != db:
        raise DatabaseError(f"{file} is a backup of {source[1] if source else 'an unknown database'}, not of {db}.")

    new, old = f"{db}_new", f"{db}_{datetime.now(UTC):%Y%m%d%H%M%S}"
    execute(f"DROP DATABASE IF EXISTS {new} WITH (FORCE)")
    execute(f"CREATE DATABASE {new}")
    try:
        with file.open("rb") as dump:
            in_db_container("pg_restore", "--exit-on-error", "--single-transaction", "--no-owner", "-U", USER, "-d", new, stdin=dump)
        restored = counts(new)
        # A database can be renamed only while nobody uses it. The API connects again by itself.
        execute(f"ALTER DATABASE {db} ALLOW_CONNECTIONS false")
        try:
            execute(f"SELECT pg_terminate_backend(pid, 5000) FROM pg_stat_activity WHERE datname = '{db}'")
            # One string is one transaction: either both names change or none.
            execute(f"ALTER DATABASE {db} RENAME TO {old}; ALTER DATABASE {new} RENAME TO {db}")
        except DatabaseError:
            execute(f"ALTER DATABASE {db} ALLOW_CONNECTIONS true")
            raise
        execute(f"ALTER DATABASE {old} ALLOW_CONNECTIONS true")
    except DatabaseError:
        execute(f"DROP DATABASE IF EXISTS {new} WITH (FORCE)")
        raise

    console.print(f"Restored {db}: {restored}", soft_wrap=True)
    console.print(f"The data from before is in {old}: {counts(old)}", soft_wrap=True)
    history = 'SELECT migration_id FROM "__EFMigrationsHistory" ORDER BY 1'
    if query(db, history) != query(old, history):
        console.print("[yellow]The backup has an older schema. Run `just net-migrate` now.[/]")
    return old


def main() -> None:
    try:
        match sys.argv[1:]:
            case ["backup", tenant]:
                backup(tenant)
            case ["restore", tenant, file]:
                restore(tenant, Path(file))
            case _:
                sys.exit(__doc__)
    except (DatabaseError, OSError) as e:
        console.print(f"[red]{escape(str(e))}[/]")
        sys.exit(1)


if __name__ == "__main__":
    main()
