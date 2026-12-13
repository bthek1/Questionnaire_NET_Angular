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
# A database per tenant. `Tenancy__SplitDatabases=false just list-bench` measures the one database.
SPLIT = os.environ.get("Tenancy__SplitDatabases", "true").lower() == "true"
EMAIL, PASSWORD = "bench@example.com", "bench owner password"


def psql(sql: str, db: str) -> str:
    cmd = ["docker", "compose", "-f", str(BACKEND / "docker-compose.yml"), "exec", "-T", "db",
           "psql", "-qAt", "-v", "ON_ERROR_STOP=1", "-U", "questionnaire_user", "-d", db]
    done = subprocess.run(cmd, input=sql, text=True, capture_output=True)
    if done.returncode:
        sys.exit(done.stderr)
    return done.stdout


def command(db: str, *args: str, **settings: str) -> tuple[list[str], dict]:
    env = os.environ | {"DB_NAME": db, "ASPNETCORE_ENVIRONMENT": "Production",
                        "Tenancy__SplitDatabases": str(SPLIT).lower(),
                        "Logging__LogLevel__Default": "Warning"} | settings
    dll = BACKEND / "src/FormBuilder.Api/bin/Release/net10.0/FormBuilder.Api.dll"
    return ["dotnet", str(dll), *args], {"env": env, "cwd": BACKEND, "stdout": subprocess.DEVNULL}


def tenant_database(tenant_id: str) -> str:
    return f"tenant_{tenant_id.replace('-', '')}"


@contextmanager
def database(name: str, **settings: str) -> Iterator[None]:
    """Builds the API, then creates and migrates the database with one owner. Drops it at the end,
    with the tenant databases that its catalog names."""
    subprocess.run(["dotnet", "build", str(BACKEND / "src/FormBuilder.Api"), "-c", "Release", "-v", "q", "--nologo"],
                   check=True, stdout=subprocess.DEVNULL)
    psql(f"DROP DATABASE IF EXISTS {name} WITH (FORCE)", "postgres")
    psql(f"CREATE DATABASE {name}", "postgres")
    try:
        for args, stdin in ((["migrate"], None), (["create-user", EMAIL], PASSWORD + "\n")):
            cmd, kwargs = command(name, *args, **settings)
            subprocess.run(cmd, input=stdin, text=True, check=True, **kwargs)
        yield
    finally:
        if SPLIT:
            for tenant_id in psql("SELECT id FROM tenants", name).split():
                psql(f"DROP DATABASE IF EXISTS {tenant_database(tenant_id)} WITH (FORCE)", "postgres")
        psql(f"DROP DATABASE IF EXISTS {name} WITH (FORCE)", "postgres")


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
