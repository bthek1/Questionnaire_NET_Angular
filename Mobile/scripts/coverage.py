"""Per-file line coverage of FormBuilder.Mobile.Core from a Cobertura report (Kiota code excluded)."""

import sys
import xml.etree.ElementTree as ET
from collections import defaultdict
from pathlib import Path

from rich.console import Console
from rich.table import Table

report = next(Path(sys.argv[1]).glob("*/coverage.cobertura.xml"))
lines: dict[str, dict[int, bool]] = defaultdict(dict)
for cls in ET.parse(report).getroot().iter("class"):
    name = cls.get("filename", "").split("FormBuilder.Mobile.Core/")[-1]
    for line in cls.iter("line"):
        n = int(line.get("number", 0))
        lines[name][n] = lines[name].get(n, False) or int(line.get("hits", 0)) > 0

table = Table(title="FormBuilder.Mobile.Core line coverage")
table.add_column("File")
table.add_column("Lines", justify="right")
table.add_column("Covered", justify="right")
covered = total = 0
for name, hits in sorted(lines.items()):
    c = sum(hits.values())
    covered, total = covered + c, total + len(hits)
    table.add_row(name, str(len(hits)), f"{100 * c / len(hits):.1f}%")
table.add_row("[bold]Total", str(total), f"[bold]{100 * covered / total:.1f}%")
Console().print(table)
