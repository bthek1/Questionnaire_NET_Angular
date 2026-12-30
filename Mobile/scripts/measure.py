#!/usr/bin/env python3
"""Times the installed measuring build (-p:Measure=true, Docs/mobile.md) on the connected phone or emulator:
cold start until the first list, and opening a form until its first question can be answered.
Needs the servers of just dev on :4200; the phone reaches them through `adb reverse`."""

import argparse
import re
import statistics
import subprocess
import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "tests/device"))
from server import Server  # noqa: E402

PACKAGE = "io.github.bthek1.inform"
ADB = Path.home() / "Android/Sdk/platform-tools/adb"
TARGETS = {"cold start to the first list": 2500, "tap to the first question": 1500}


def adb(*args: str) -> str:
    return subprocess.run([str(ADB), *args], capture_output=True, text=True, check=True).stdout


def marks(until: str, seconds: float = 40) -> list[tuple[int, str]]:
    """The time marks since the log was cleared, in ms since the process started."""
    end = time.monotonic() + seconds
    while time.monotonic() < end:
        found = [(int(m[1]), m[2]) for m in re.finditer(r"inform-time: (\d+) (.+)", adb("logcat", "-d", "-s", "inform-time"))]
        if any(what == until for _, what in found):
            return found
        time.sleep(0.3)
    sys.exit(f"no mark {until!r} in {seconds} s: is the measuring build (-p:Measure=true) installed? {found}")


def at(found: list[tuple[int, str]], what: str) -> int:
    return next(t for t, w in found if w == what)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--runs", type=int, default=7)
    args = parser.parse_args()
    server = Server("http://localhost:4200")
    form = server.deploy("Mobile check")
    link = f"formbuilder://o/{form['tenantId']}/take/{form['shareToken']}"
    adb("reverse", "tcp:4200", "tcp:4200")
    totals: dict[str, list[int]] = {name: [] for name in TARGETS}
    steps: dict[str, list[int]] = {}
    try:
        for _ in range(args.runs):
            adb("shell", "am", "force-stop", PACKAGE)
            time.sleep(1)
            adb("logcat", "-c")
            adb("shell", "monkey", "-p", PACKAGE, "-c", "android.intent.category.LAUNCHER", "1")
            start = marks("list")
            totals["cold start to the first list"].append(at(start, "list"))
            time.sleep(1.5)
            adb("logcat", "-c")
            adb("shell", "am", "start", "-a", "android.intent.action.VIEW", "-d", link, PACKAGE)
            opened = marks("page ready")
            totals["tap to the first question"].append(at(opened, "page ready") - at(opened, "open"))
            for group, base, found in (("start", 0, start), ("open", at(opened, "open"), opened)):
                for t, what in found:
                    steps.setdefault(f"{group}: {what}", []).append(t - base)
    finally:
        server.call("DELETE", f"/api/forms/{form['id']}")
        subprocess.run([str(ADB), "reverse", "--remove", "tcp:4200"], check=False)

    phone = " ".join(adb("shell", "getprop", f"ro.product.{p}").strip() for p in ("manufacturer", "model"))
    print(f"\n{phone}, Android {adb('shell', 'getprop', 'ro.build.version.release').strip()}, {args.runs} runs, median ms\n")
    for name, values in steps.items():
        if len(values) == args.runs:
            print(f"  {statistics.median(values):6.0f}  {name}")
    print()
    for name, values in totals.items():
        median = statistics.median(values)
        print(f"{'ok  ' if median <= TARGETS[name] else 'OVER'} {name}: {median:.0f} ms (target {TARGETS[name]}; {min(values)} to {max(values)})")


if __name__ == "__main__":
    main()
