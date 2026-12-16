"""Checks tenant_backup.py on three throwaway tenants, while an API serves them.

Usage: uv run --no-project --with rich Backend/scripts/backup_check.py
"""

import json
import os
import stat
import subprocess
import urllib.error
import urllib.request
from pathlib import Path

DB = "backup_check"
URL = "http://localhost:8024"
# Before the imports: reports.py reads them for the names of the catalog and the auth database.
os.environ["DB_NAME"] = DB
os.environ["AUTH_DB_NAME"] = f"{DB}_auth"

import tenant_backup  # noqa: E402
from bench_api import PASSWORD, api, auth_database, command, database, psql, register, tenant_database  # noqa: E402
from reports import DatabaseError  # noqa: E402

TITLES = "SELECT string_agg(title, ',' ORDER BY title) FROM form_types"


def call(path: str, body: dict | None = None, cookie: str = ""):
    request = urllib.request.Request(URL + path, None if body is None else json.dumps(body).encode(),
                                     {"Content-Type": "application/json", "Cookie": cookie})
    with urllib.request.urlopen(request, timeout=30) as response:
        return response.headers.get("Set-Cookie", "").split(";")[0], response.read()


def refused(text: str, act) -> None:
    try:
        act()
    except DatabaseError as e:
        assert text in str(e), str(e)
        return
    raise AssertionError(f"not refused: {text}")


def main() -> None:
    kept: list[str] = []
    files: list[Path] = []
    with database(DB):
        try:
            emails = [f"tenant{i}@example.com" for i in range(3)]
            for email in emails:
                cmd, kwargs = command(DB, "create-user", email)
                subprocess.run(cmd, input=PASSWORD + "\n", text=True, check=True, **kwargs)
            register(DB)
            ids = dict(line.split("|") for line in psql("SELECT email, tenant_id FROM asp_net_users", auth_database(DB)).split())
            dbs = [tenant_database(ids[email]) for email in emails]
            titles = lambda: [psql(TITLES, db).strip() for db in dbs]  # noqa: E731

            with api(DB, URL):
                cookies = [call("/api/auth/login?useCookies=true", {"email": e, "password": PASSWORD})[0] for e in emails]
                for cookie in cookies:
                    call("/api/form-types", {"title": "Before", "formJson": {}}, cookie)
                files.append(tenant_backup.backup(emails[1]))
                assert stat.S_IMODE(files[0].stat().st_mode) == 0o600
                for cookie in cookies:
                    call("/api/form-types", {"title": "After", "formJson": {}}, cookie)

                kept.append(tenant_backup.restore(ids[emails[1]], files[0]))

                assert titles() == ["After,Before", "Before", "After,Before"], titles()
                assert psql(TITLES, kept[0]).strip() == "After,Before"
                # The API is still running, with the sessions from before. Each connection that it had
                # open to the old database fails once, at most one per connection of the pool.
                for _ in range(5):
                    try:
                        call("/api/form-types", cookie=cookies[1])
                        break
                    except urllib.error.HTTPError as e:
                        assert e.code == 500, e
                for cookie, total in zip(cookies, (2, 1, 2), strict=True):
                    assert json.loads(call("/api/form-types", cookie=cookie)[1])["total"] == total
                call("/api/form-types", {"title": "Later", "formJson": {}}, cookies[1])

            before = titles()
            refused(f"not of {dbs[0]}", lambda: tenant_backup.restore(emails[0], files[0]))
            refused("0 tenants have the id, name or user", lambda: tenant_backup.backup("nobody"))
            broken = files[0].with_suffix(".broken")
            files.append(broken)
            # Cut off in the data: the table of contents at the start still reads.
            broken.write_bytes(files[0].read_bytes()[:-400])
            refused("", lambda: tenant_backup.restore(emails[1], broken))
            assert titles() == before, titles()
            left = psql("SELECT datname FROM pg_database WHERE datname LIKE 'tenant%new'", "postgres")
            assert not left.strip(), left
        finally:
            for file in files:
                file.unlink(missing_ok=True)
            for name in kept:
                psql(f"DROP DATABASE IF EXISTS {name} WITH (FORCE)", "postgres")
    print("Backup and restore work: one tenant came back, two did not change, and a wrong or broken file changed nothing.")


main()
