"""Compare every GET endpoint of two backends that share one database.

Usage: uv run --no-project --with rich BackendNet/scripts/parity.py \
           http://127.0.0.1:8001/api http://127.0.0.1:8000/api

Exit code 0 only when every response matches (status code, JSON value, key order).
"""

import json
import sys
import urllib.error
import urllib.request
import uuid

from rich.console import Console
from rich.table import Table

console = Console()


def fetch(base: str, path: str) -> tuple[int, object]:
    try:
        with urllib.request.urlopen(base + path, timeout=30) as r:  # noqa: S310
            return r.status, json.loads(r.read() or b"null")
    except urllib.error.HTTPError as e:
        body = e.read()
        try:
            return e.code, json.loads(body or b"null")
        except json.JSONDecodeError:
            return e.code, body.decode(errors="replace")[:200]


def paths(base: str) -> list[tuple[str, str]]:
    """Build the endpoint list from the reference backend's own data."""
    _, types = fetch(base, "/questionnaire-types/")
    _, questionnaires = fetch(base, "/questionnaires/")
    _, battery_types = fetch(base, "/battery-types/")
    _, batteries = fetch(base, "/batteries/")
    missing = uuid.UUID(int=0)

    out = [
        ("list", "/questionnaire-types/"),
        ("list", "/questionnaires/"),
        ("list", "/battery-types/"),
        ("list", "/batteries/"),
    ]
    out += [("detail", f"/questionnaire-types/{t['id']}/") for t in types]
    out += [("detail", f"/questionnaires/{q['id']}/") for q in questionnaires]
    out += [("by-token", f"/questionnaires/by-token/{q['shareToken']}/") for q in questionnaires]
    out += [("prior-answers", f"/questionnaires/by-token/{q['shareToken']}/prior-answers/") for q in questionnaires]
    out += [("detail", f"/battery-types/{t['id']}/") for t in battery_types]
    out += [("detail", f"/batteries/{b['id']}/") for b in batteries]
    out += [("by-token", f"/batteries/by-token/{b['shareToken']}/") for b in batteries]
    out += [
        ("not-found", f"/questionnaire-types/{missing}/"),
        ("not-found", f"/questionnaires/{missing}/"),
        ("not-found", f"/questionnaires/by-token/{missing}/"),
        ("not-found", f"/battery-types/{missing}/"),
        ("not-found", f"/batteries/{missing}/"),
        ("not-found", f"/batteries/by-token/{missing}/"),
    ]
    return out


def main() -> int:
    ref, new = sys.argv[1].rstrip("/"), sys.argv[2].rstrip("/")
    checks = paths(ref)
    by_kind: dict[str, list[int]] = {}
    diffs = []
    for kind, path in checks:
        a, b = fetch(ref, path), fetch(new, path)
        ok_status = a[0] == b[0]
        ok_value = a[1] == b[1]
        ok_order = json.dumps(a[1]) == json.dumps(b[1])
        stats = by_kind.setdefault(kind, [0, 0])
        stats[0] += 1
        if ok_status and ok_value and ok_order:
            stats[1] += 1
        else:
            reason = "status" if not ok_status else "value" if not ok_value else "key order"
            diffs.append((path, reason, a, b))

    table = Table(title=f"Parity: {ref} vs {new}")
    table.add_column("Endpoint kind")
    table.add_column("Checked", justify="right")
    table.add_column("Identical", justify="right")
    for kind, (total, same) in by_kind.items():
        style = "green" if total == same else "red"
        table.add_row(kind, str(total), f"[{style}]{same}[/{style}]")
    console.print(table)

    for path, reason, a, b in diffs[:10]:
        console.print(f"[red]DIFF[/red] {path} ({reason})")
        console.print(f"  ref: {a[0]} {json.dumps(a[1])[:300]}")
        console.print(f"  new: {b[0]} {json.dumps(b[1])[:300]}")
    console.print(f"[bold]{len(checks)} endpoints, {len(diffs)} differences[/bold]")
    return 1 if diffs else 0


if __name__ == "__main__":
    sys.exit(main())
