"""A throwaway database and Release builds of the API for the benchmarks in this folder."""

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


def command(db: str, *args: str, **settings: str) -> tuple[list[str], dict]:
    env = os.environ | {"DB_NAME": db, "AUTH_DB_NAME": auth_database(db), "ASPNETCORE_ENVIRONMENT": "Production",
                        "Logging__LogLevel__Default": "Warning"} | settings
    dll = BACKEND / "src/FormBuilder.FormApi/bin/Release/net10.0/FormBuilder.FormApi.dll"
    return ["dotnet", str(dll), *args], {"env": env, "cwd": BACKEND, "stdout": subprocess.DEVNULL}


def tenant_database(tenant_id: str) -> str:
    return f"tenant_{tenant_id.replace('-', '')}"


@contextmanager
def database(name: str, **settings: str) -> Iterator[None]:
    """Builds the API, then creates and migrates the catalog and the auth database with one owner.
    The owner's tenant goes into the catalog as its first request would put it, and the second
    migrate makes its database. Drops them at the end, with the tenant databases that the catalog
    names."""
    subprocess.run(["dotnet", "build", str(BACKEND / "src/FormBuilder.FormApi"), "-c", "Release", "-v", "q", "--nologo"],
                   check=True, stdout=subprocess.DEVNULL)
    for db in (name, auth_database(name)):
        psql(f"DROP DATABASE IF EXISTS {db} WITH (FORCE)", "postgres")
        psql(f"CREATE DATABASE {db}", "postgres")
    try:
        for args, stdin in ((["migrate"], None), (["create-user", EMAIL], PASSWORD + "\n")):
            cmd, kwargs = command(name, *args, **settings)
            subprocess.run(cmd, input=stdin, text=True, check=True, **kwargs)
        register(name)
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
    cmd, kwargs = command(db, "migrate")
    subprocess.run(cmd, check=True, **kwargs)


@contextmanager
def api(db: str, url: str, **settings: str) -> Iterator[None]:
    cmd, kwargs = command(db, ASPNETCORE_URLS=url, **settings)
    server = subprocess.Popen(cmd, **kwargs)
    try:
        for _ in range(60):
            try:
                urllib.request.urlopen(f"{url}/api/health").close()
                break
            except (urllib.error.URLError, ConnectionError):
                time.sleep(0.5)
        else:
            sys.exit("the API did not start")
        yield
    finally:
        server.terminate()
        server.wait()


def login(url: str) -> str:
    body = json.dumps({"email": EMAIL, "password": PASSWORD}).encode()
    request = urllib.request.Request(f"{url}/api/auth/login?useCookies=true", body,
                                     {"Content-Type": "application/json"})
    with urllib.request.urlopen(request) as response:
        return response.headers["Set-Cookie"].split(";")[0]


def tenant(url: str, cookie: str) -> str:
    """The id that the public URLs of the signed-in user start with."""
    request = urllib.request.Request(f"{url}/api/auth/me", headers={"Cookie": cookie})
    with urllib.request.urlopen(request) as response:
        return json.load(response)["tenantId"]


def percentile(times: list[float], p: float) -> float:
    ordered = sorted(times)
    return ordered[max(0, int(len(ordered) * p) - 1)]
