"""Merge Istanbul coverage-final.json reports and print line coverage per file.

`just coverage` runs the unit tests in batches, because one run can exhaust memory on an
8 GB machine, and keeps one report per batch. A line counts as covered when any batch hit it.

Usage: uv run --no-project --with rich Frontend/scripts/coverage.py [reports_dir]
"""

import json
import re
import sys
from pathlib import Path

from rich.console import Console
from rich.table import Table

reports_dir = Path(sys.argv[1] if len(sys.argv) > 1 else "Frontend/coverage/batches")
reports = sorted(reports_dir.glob("*.json"))
if not reports:
    sys.exit(f"no coverage reports under {reports_dir}")

def line_hits(data: dict) -> dict[int, int]:
    lines: dict[int, int] = {}
    for key, loc in data["statementMap"].items():
        n = loc["start"]["line"]
        lines[n] = max(lines.get(n, 0), data["s"][key])
    return lines


# A batch that never loads a file still reports it, but maps its statements from the raw
# source, where every inline template line counts as a statement. Mixing that with a batch
# that ran the file would count rendered template lines as missed. So merge only the
# batches that ran the file, and fall back to the raw version when none did.
# Table names: a Forms file by its path under forms/src/app/, any other by its path under Frontend/.
FRONTEND = reports_dir.parents[1]
APP_ROOTS = [("forms/src/app/", ""), ("auth/src/app/", "auth/"), ("shared/", "shared/")]


def table_name(path: str) -> str:
    for root, prefix in APP_ROOTS:
        if f"/Frontend/{root}" in path:
            return prefix + path.split(f"/Frontend/{root}")[-1]
    return path


def source_file(name: str) -> Path:
    for root, prefix in APP_ROOTS:
        if prefix and name.startswith(prefix):
            return FRONTEND / root / name.removeprefix(prefix)
    return FRONTEND / "forms" / "src" / "app" / name


versions: dict[str, list[dict[int, int]]] = {}
for report in reports:
    for path, data in json.loads(report.read_text()).items():
        versions.setdefault(table_name(path), []).append(line_hits(data))

def template_lines(name: str) -> set[int]:
    """Lines inside an inline `template:` string.

    V8 does not map Angular's compiled template code back to these lines, so they read as
    missed even when a spec renders them. Template files (templateUrl) are not reported at
    all. Page specs and e2e cover templates; this table measures TypeScript logic only.
    """
    source = source_file(name)
    if not source.exists():
        return set()
    skip: set[int] = set()
    inside = False
    for n, line in enumerate(source.read_text().splitlines(), start=1):
        if not inside and re.search(r"\btemplate:\s*`", line):
            inside = "`" not in line.split("template:", 1)[1].strip()[1:]
            skip.add(n)
        elif inside:
            skip.add(n)
            if "`" in line:
                inside = False
    return skip


files: dict[str, dict[int, int]] = {}
for name, found in versions.items():
    ran = [v for v in found if any(v.values())] or found[:1]
    skip = template_lines(name)
    lines = files[name] = {}
    for version in ran:
        for n, hits in version.items():
            if n not in skip:
                lines[n] = max(lines.get(n, 0), hits)

table = Table(title=f"Frontend TypeScript line coverage, inline templates excluded ({len(reports)} batches)")
for col in ("File", "Covered", "Lines", "%", "Missed lines"):
    table.add_column(col, justify="left" if col in ("File", "Missed lines") else "right")

total = hit = 0
for name, lines in sorted(files.items()):
    if not lines:
        continue
    missed = sorted(n for n, h in lines.items() if not h)
    covered = len(lines) - len(missed)
    total += len(lines)
    hit += covered
    pct = 100 * covered / len(lines)
    style = "green" if pct >= 95 else "yellow" if pct >= 80 else "red"
    table.add_row(name, str(covered), str(len(lines)), f"[{style}]{pct:.1f}[/]", ", ".join(map(str, missed[:15])))

table.add_section()
table.add_row("TOTAL", str(hit), str(total), f"{100 * hit / total:.1f}", "")
Console().print(table)
