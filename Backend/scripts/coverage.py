"""Print line coverage per file from the coverlet Cobertura reports, merged.

`just net-coverage` empties the folder first, and writes one report per database mode.

Usage: uv run --no-project --with rich Backend/scripts/coverage.py [results_dir]
"""

import sys
import xml.etree.ElementTree as ET
from pathlib import Path

from rich.console import Console
from rich.table import Table

results = Path(sys.argv[1] if len(sys.argv) > 1 else "Backend/TestResults/coverage")
reports = list(results.rglob("coverage.cobertura.xml"))
if not reports:
    sys.exit(f"no coverage.cobertura.xml under {results}")

# A class can appear more than once per file (partials, lambdas), so merge by line.
files: dict[str, dict[int, int]] = {}
for cls in (c for report in reports for c in ET.parse(report).getroot().iter("class")):
    name = cls.get("filename", "")
    if "Migrations/" in name or name.startswith("obj/") or "/obj/" in name:
        continue
    # FormBuilder.AuthApi/..., FormBuilder.Common/... and FormBuilder.FormApi/...
    lines = files.setdefault("FormBuilder." + name.split("FormBuilder.")[-1], {})
    for line in cls.iter("line"):
        n = int(line.get("number", 0))
        lines[n] = max(lines.get(n, 0), int(line.get("hits", 0)))

table = Table(title="Backend line coverage")
for col in ("File", "Covered", "Lines", "%", "Missed lines"):
    table.add_column(col, justify="left" if col in ("File", "Missed lines") else "right")

total = hit = 0
for name, lines in sorted(files.items()):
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
