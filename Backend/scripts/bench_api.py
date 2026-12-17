"""Throwaway databases and Release builds of AuthApi and FormApi for the benchmarks in this folder."""

import json
import os
import subprocess
import sys
import time
import urllib.error
import urllib.request
from collections.abc import Iterator
from contextlib import contextmanager
from pathlib import Path

BACKEND = Path(__file__).resolve().parent.parent
EMAIL, PASSWORD = "bench@example.com", "bench owner password"


def psql(sql: str, db: str) -> str:
    cmd = ["docker", "compose", "-f", str(BACKEND / "docker-compose.yml"), "exec", "-T", "db",
           "psql", "-qAt", "-v", "ON_ERROR_STOP=1", "-U", "questionnaire_user", "-d", db]
    done = subprocess.run(cmd, input=sql, text=True, capture_output=True)
    if done.returncode:
        sys.exit(done.stderr)
    return done.stdout


def auth_database(db: str) -> str:
    """The auth database that goes with the throwaway catalog `db`."""
    return f"{db}_auth"


# AuthApi of the benchmarks. Each FormApi instance reads its keys here (AUTH_URL), and the scripts
# send /api/auth/* here, as the proxy would.
AUTH_URL = "http://localhost:8190"


def command(db: str, project: str, *args: str, **settings: str) -> tuple[list[str], dict]:
    """`project` is AuthApi or FormApi."""
    env = os.environ | {"DB_NAME": db, "AUTH_DB_NAME": auth_database(db), "AUTH_URL": AUTH_URL,
                        "ASPNETCORE_ENVIRONMENT": "Production", "Logging__LogLevel__Default": "Warning"} | settings
    dll = BACKEND / f"src/FormBuilder.{project}/bin/Release/net10.0/FormBuilder.{project}.dll"
    return ["dotnet", str(dll), *args], {"env": env, "cwd": BACKEND, "stdout": subprocess.DEVNULL}


def tenant_database(tenant_id: str) -> str:
    return f"tenant_{tenant_id.replace('-', '')}"


@contextmanager
def database(name: str, **settings: str) -> Iterator[None]:
    """Builds both APIs, then creates and migrates the catalog and the auth database with one owner.
    The owner's tenant goes into the catalog as its first request would put it, and the second
    migrate makes its database. Runs AuthApi on AUTH_URL with `settings` until the end, then drops
    the databases, with the tenant databases that the catalog names."""
    for project in ("AuthApi", "FormApi"):
        subprocess.run(["dotnet", "build", str(BACKEND / f"src/FormBuilder.{project}"), "-c", "Release", "-v", "q", "--nologo"],
                       check=True, stdout=subprocess.DEVNULL)
    for db in (name, auth_database(name)):
        psql(f"DROP DATABASE IF EXISTS {db} WITH (FORCE)", "postgres")
        psql(f"CREATE DATABASE {db}", "postgres")
    try:
        for project, args, stdin in (("AuthApi", ["migrate"], None), ("FormApi", ["migrate"], None),
                                     ("AuthApi", ["create-user", EMAIL], PASSWORD + "\n")):
            cmd, kwargs = command(name, project, *args, **settings)
            subprocess.run(cmd, input=stdin, text=True, check=True, **kwargs)
        register(name)
        with server(name, "AuthApi", AUTH_URL, **settings):
            yield
    finally:
        for tenant_id in psql("SELECT id FROM tenants", name).split():
            psql(f"DROP DATABASE IF EXISTS {tenant_database(tenant_id)} WITH (FORCE)", "postgres")
        for db in (name, auth_database(name)):
            psql(f"DROP DATABASE IF EXISTS {db} WITH (FORCE)", "postgres")


def register(db: str) -> None:
    """Adds the tenants of the users to the catalog, as their first requests would, then makes their
    databases with migrate."""
    for tenant_id in psql("SELECT DISTINCT tenant_id FROM asp_net_users", auth_database(db)).split():
        psql(f"INSERT INTO tenants (id, name, created_at, updated_at) VALUES ('{tenant_id}', '', now(), now())"
             " ON CONFLICT DO NOTHING", db)
    cmd, kwargs = command(db, "FormApi", "migrate")
    subprocess.run(cmd, check=True, **kwargs)


@contextmanager
def server(db: str, project: str, url: str, **settings: str) -> Iterator[None]:
    cmd, kwargs = command(db, project, ASPNETCORE_URLS=url, **settings)
    process = subprocess.Popen(cmd, **kwargs)
    health = f"{url}/api/auth/health" if project == "AuthApi" else f"{url}/api/health"
    try:
        for _ in range(60):
            try:
                urllib.request.urlopen(health).close()
                break
            except (urllib.error.URLError, ConnectionError):
                time.sleep(0.5)
        else:
            sys.exit(f"{project} did not start")
        yield
    finally:
        process.terminate()
        process.wait()


def api(db: str, url: str, **settings: str):
    """A FormApi instance on `url`. AuthApi runs as long as `database`."""
    return server(db, "FormApi", url, **settings)


class Session:
    """A signed-in user, as the app keeps one: the session cookie for AuthApi, and an access token
    for FormApi that is renewed before it expires (5 minutes)."""

    RENEW_AFTER_S = 240

    def __init__(self, email: str = EMAIL, password: str = PASSWORD) -> None:
        body = json.dumps({"email": email, "password": password}).encode()
        request = urllib.request.Request(f"{AUTH_URL}/api/auth/login?useCookies=true", body,
                                         {"Content-Type": "application/json"})
        with urllib.request.urlopen(request, timeout=30) as response:
            self.session = response.headers["Set-Cookie"].split(";")[0]
        self._renew()

    def _renew(self) -> None:
        request = urllib.request.Request(f"{AUTH_URL}/api/auth/token", b"", {"Cookie": self.session}, method="POST")
        with urllib.request.urlopen(request, timeout=30) as response:
            self.access = next(c for c in response.headers.get_all("Set-Cookie") if c.startswith("access=")).split(";")[0]
            self.tenant = json.load(response)["user"]["tenantId"]
        self._renewed = time.monotonic()

    @property
    def cookie(self) -> str:
        """The Cookie header for FormApi."""
        if time.monotonic() - self._renewed > self.RENEW_AFTER_S:
            self._renew()
        return self.access


def sign_up(email: str, password: str = PASSWORD) -> None:
    body = json.dumps({"email": email, "password": password}).encode()
    request = urllib.request.Request(f"{AUTH_URL}/api/auth/register", body, {"Content-Type": "application/json"})
    urllib.request.urlopen(request, timeout=30).close()


def percentile(times: list[float], p: float) -> float:
    ordered = sorted(times)
    return ordered[max(0, int(len(ordered) * p) - 1)]
