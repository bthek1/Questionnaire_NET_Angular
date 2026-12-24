"""Checks the app on a running emulator or phone through adb and uiautomator. Used by CI and by hand.

    python3 Mobile/scripts/device.py <apk> [--server URL] [--live] [--only batteries]

Installs and starts the app, and checks in order:
  1. the first screen shows (and how long a cold start takes),
  2. with --server: both APIs answer "ok" through the app's own HTTP stack,
  3. with --live: the live stream of an open public form gives a signal,
  4. Survey check on the Server tab: SurveyJS renders in the web view, can be answered and completed, and its
     messages reach the native side, and the sign-in screen opens from the Account tab and
     checks its fields (signing in itself is in tests/device/test_account.py),
  5. the Open link tab: pasted links to no form say "Form not found.", and with --live a
     formbuilder:// link from the phone opens the seeded form,
  6. with --live: another person's answers appear, also those given while the app was in the
     background, and leaving the form (back, or a second link) logs CloseForm,
  7. with --live: the seeded form opens from the list and is answered and submitted,
  8. with --live: a battery opens from its link, goes through its two forms, also after leaving in
     between, ends with "All done!" and is Complete in the list.
--only batteries runs 1 and 8, for a quick check of that part.
Screenshots go to Mobile/test-results/screenshots/. Exit code 1 on the first failed check.
"""

import argparse
import json
import os
import re
import subprocess
import sys
import time
import urllib.error
import urllib.request
import uuid
import xml.etree.ElementTree as ET
from datetime import UTC, datetime
from pathlib import Path

PACKAGE = "io.github.bthek1.inform"
ADB = str(Path(os.environ.get("ANDROID_HOME", Path.home() / "Android/Sdk")) / "platform-tools/adb")
SHOTS = Path(__file__).resolve().parent.parent / "test-results/screenshots"


def adb(*args: str, check: bool = True) -> str:
    return subprocess.run([ADB, *args], capture_output=True, text=True, check=check).stdout


last_dump = ""


def nodes() -> list[ET.Element]:
    global last_dump
    # Without the old file: a dump that fails would leave it, and the screen before would pass for this one.
    last_dump = adb("shell", "rm -f /sdcard/ui.xml; uiautomator dump /sdcard/ui.xml 2>&1", check=False).strip()
    xml = adb("shell", "cat", "/sdcard/ui.xml", check=False)
    try:
        return list(ET.fromstring(xml).iter("node"))
    except ET.ParseError:
        return []


def label(node: ET.Element) -> str:
    return node.get("text") or node.get("content-desc") or ""


def wait_for(pattern: str, seconds: float = 30) -> ET.Element:
    """The first node whose text or description matches, waiting up to `seconds`."""
    end = time.monotonic() + seconds
    while time.monotonic() < end:
        for node in nodes():
            if re.search(pattern, label(node)):
                return node
        time.sleep(0.5)
    fail(f"Nothing on screen matched {pattern!r} in {seconds:.0f} s")


def tap(node: ET.Element) -> None:
    x1, y1, x2, y2 = bounds(node)
    adb("shell", "input", "tap", str((x1 + x2) // 2), str((y1 + y2) // 2))


def text_field(pattern: str = "", seconds: float = 10) -> ET.Element:
    """The first text field whose text, description or hint matches, waiting up to `seconds`."""
    end = time.monotonic() + seconds
    seen: list[str] = []
    while time.monotonic() < end:
        fields = [n for n in nodes() if re.search(r"EditText|AutoCompleteTextView", n.get("class", ""))]
        for node in fields:
            if any(re.search(pattern, node.get(a) or "") for a in ("text", "content-desc", "hint")):
                return node
        seen = [f"{n.get('class')} text={n.get('text')!r} desc={n.get('content-desc')!r} hint={n.get('hint')!r}" for n in fields]
        time.sleep(0.5)
    fail(f"no text field matching {pattern!r}; fields: {seen}")


def bounds(node: ET.Element) -> tuple[int, int, int, int]:
    x1, y1, x2, y2 = map(int, re.findall(r"\d+", node.get("bounds", "")))
    return x1, y1, x2, y2


def screen_height() -> int:
    size = re.search(r"(\d+)x(\d+)", adb("shell", "wm", "size"))
    return int(size.group(2)) if size else 2400


def tab_bar_top() -> int:
    return min(bounds(n)[1] for n in nodes() if n.get("content-desc") in ("Forms", "Batteries", "Open link", "Account", "Server"))


def scroll_to(pattern: str, below: str | None = None, tries: int = 8) -> ET.Element:
    """A node with its whole box above the node matching `below` (else the tab bar). A web view
    lists elements under the fold too, and may clamp their bounds to its edge, so a tap on one
    there lands outside the page."""
    for _ in range(tries):
        found = wait_for(pattern, 10)
        limit = bounds(wait_for(below, 10))[1] if below else tab_bar_top()
        x1, y1, x2, y2 = bounds(found)
        print(f"  {pattern} at [{x1},{y1}][{x2},{y2}], visible above y={limit}")
        if y2 - y1 > 10 and y2 <= limit:
            return found
        adb("shell", "input", "swipe", str((x1 + x2) // 2 or 160), str(limit * 3 // 4), str((x1 + x2) // 2 or 160), str(limit // 3), "400")
        time.sleep(1)
    fail(f"{pattern!r} stayed below y={limit} after {tries} swipes")


def web_field(seconds: float = 10) -> ET.Element:
    """The first input of the web view, waiting up to `seconds`: a dump taken while the keyboard
    opens can miss it. The list's search box is an AutoCompleteTextView."""
    end = time.monotonic() + seconds
    while time.monotonic() < end:
        if (field := next((n for n in nodes() if n.get("class") == "android.widget.EditText"), None)) is not None:
            return field
        time.sleep(0.5)
    fail(f"no text field in the survey; classes on screen: {sorted({n.get('class', '') for n in nodes()})}")


def replace_text(field: ET.Element, text: str) -> None:
    tap(field)
    adb("shell", "input", "keyevent", "KEYCODE_MOVE_END")
    for _ in range(len(label(field))):
        adb("shell", "input", "keyevent", "KEYCODE_DEL")
    adb("shell", "input", "text", text)
    adb("shell", "input", "keyevent", "KEYCODE_BACK")  # close the keyboard


def seeded_form(server: str) -> tuple[str, str]:
    """Tenant and share token of the newest open "Mobile check" form, read from this machine. The
    emulator reaches this machine as 10.0.2.2."""
    origin = server.replace("10.0.2.2", "localhost")
    with urllib.request.urlopen(f"{origin}/api/public/forms?search=Mobile%20check&pageSize=25", timeout=15) as r:
        items = json.load(r)["items"]
    form = next((f for f in items if f["name"].startswith("Mobile check") and not f.get("submittedAt")), None)
    if form is None:
        fail(f"no open Mobile check form on {origin}")
    return form["tenantId"], form["shareToken"]


class OtherPerson:
    """Someone else with the same share link, as a browser on this machine would be."""

    def __init__(self, server: str, tenant: str, token: str) -> None:
        self.url = f"{server.replace('10.0.2.2', 'localhost')}/api/tenants/{tenant}/forms/by-token/{token}/commands"

    def log(self) -> list[dict]:
        with urllib.request.urlopen(self.url, timeout=15) as r:
            return json.load(r)

    def answer(self, value: str) -> None:
        for _ in range(5):
            command = {"seq": self.log()[-1]["seq"] + 1, "command": "ChangeAnswer",
                       "at": datetime.now(UTC).isoformat(), "payload": {"name": "name", "value": value, "title": "Your name"}}
            request = urllib.request.Request(self.url, json.dumps({"commands": [command]}).encode(),
                                             {"Content-Type": "application/json"})
            try:
                urllib.request.urlopen(request, timeout=15).close()
                return
            except urllib.error.HTTPError as e:
                if e.code != 409:  # 409: the app stored that seq first
                    fail(f"the other person's answer: {e.code} {e.read().decode()[:300]}")
        fail("the other person's answer: 409 five times")

    def wait_closed(self, times: int, seconds: float = 15) -> None:
        end = time.monotonic() + seconds
        while (names := [c["command"] for c in self.log()]).count("CloseForm") < times:
            if time.monotonic() > end:
                fail(f"expected {times} CloseForm in the log: {names}")
            time.sleep(0.5)


def call(url: str, body: dict | None = None) -> dict | list:
    data = None if body is None else json.dumps(body).encode()
    with urllib.request.urlopen(urllib.request.Request(url, data, {"Content-Type": "application/json"}), timeout=15) as r:
        return json.load(r)


def open_link(path: str) -> None:
    """Through the intent filter, as a browser or a chat app would open it."""
    adb("shell", "am", "start", "-a", "android.intent.action.VIEW", "-c", "android.intent.category.BROWSABLE", "-d", f"formbuilder://{path}")


def answer_and_complete(question: str, text: str) -> None:
    tap(wait_for(question, 60))
    tap(web_field())
    adb("shell", "input", "text", text)
    adb("shell", "input", "keyevent", "KEYCODE_BACK")
    tap(scroll_to(r"^Complete$"))


def check_batteries(server: str) -> None:
    origin = server.replace("10.0.2.2", "localhost")
    types = call(f"{origin}/api/public/battery-types/options")
    kind = next((t for t in types if t["title"] == "Mobile check battery"), None)
    if kind is None:
        fail(f"no Mobile check battery type on {origin}")
    name = f"Battery {datetime.now(UTC):%H%M%S}"
    battery = call(f"{origin}/api/tenants/{kind['tenantId']}/batteries", {"batteryTypeId": kind["id"], "name": name})
    url = f"{origin}/api/tenants/{kind['tenantId']}/batteries/by-token/{battery['shareToken']}"
    link = f"o/{kind['tenantId']}/take-battery/{battery['shareToken']}"

    open_link(link)
    wait_for(r"^Survey 1 of 2$", 60)
    wait_for(r"Your name", 60)
    shot("battery-1")
    answer_and_complete(r"Your name", "Ann")
    wait_for(r"^Survey 2 of 2$", 30)
    wait_for(r"Your town", 30)
    ok("a battery link opens the first form, and its submit leads to the second")
    shot("battery-2")

    adb("shell", "input", "keyevent", "KEYCODE_BACK")
    wait_for(r"^Share link$", 15)
    tap(wait_for(r"^Batteries$"))
    wait_for(rf"^{name}$", 30)
    wait_for(r"1 of 2 submitted", 10)
    shot("batteries")
    ok("the battery list shows it with 1 of 2 submitted")
    open_link(link)
    wait_for(r"^Survey 2 of 2$", 60)
    answer_and_complete(r"Your town", "Perth")
    wait_for(r"^All done!$", 30)
    shot("battery-done")
    if not call(url)["isComplete"]:
        fail("the server does not have the battery as complete")
    ok("opened again it goes on with the second form, and ends with All done!")

    adb("shell", "input", "keyevent", "KEYCODE_BACK")
    wait_for(r"^Share link$", 15)
    open_link(f"o/{uuid.uuid4()}/take-battery/{uuid.uuid4()}")
    wait_for(r"^Battery not found\.$", 30)
    ok("a battery link that leads nowhere says Battery not found.")
    shot("battery-not-found")
    adb("shell", "input", "keyevent", "KEYCODE_BACK")
    tap(wait_for(r"^Batteries$", 15))
    end = time.monotonic() + 30
    while not any(label(n) == "Complete" for n in nodes()):
        if time.monotonic() > end:
            fail("the battery list does not say Complete")
        # Pull to refresh, in parts of the screen: CI's emulator has 320 x 640 pixels.
        height = screen_height()
        adb("shell", "input", "swipe", "160", str(height * 45 // 100), "160", str(height * 4 // 5), "300")
        time.sleep(2)
    ok("after a pull to refresh, the battery list says Complete")
    shot("batteries-after")


def shot(name: str) -> None:
    """A picture for people to look at. It is no check, so a phone too busy to take one does not end the run."""
    SHOTS.mkdir(parents=True, exist_ok=True)
    for _ in range(3):
        taken = subprocess.run([ADB, "exec-out", "screencap", "-p"], capture_output=True)
        if taken.returncode == 0:
            (SHOTS / f"{name}.png").write_bytes(taken.stdout)
            return
        time.sleep(2)
    print(f"No picture {name}: screencap gave {taken.returncode} {taken.stderr.decode(errors='replace').strip()}")


def crashed() -> bool:
    # The process that crashed, in managed or in native code: uiautomator crashes now and then too.
    log = adb("logcat", "-d", check=False)
    return re.search(rf"Process: {re.escape(PACKAGE)}\b|>>> {re.escape(PACKAGE)} <<<", log) is not None


APP_LOG = re.compile(rf"{PACKAGE}|monodroid|DOTNET|coreclr|FATAL|Fatal signal|ActivityTaskManager|ActivityManager|HybridWebView|chromium")


def fail(message: str):
    print(f"FAIL: {message}")
    print("On screen:", [label(n) for n in nodes() if label(n)], "|", last_dump)
    shot("failed")
    print("Installed:", adb("shell", "pm", "list", "packages", PACKAGE, check=False).strip() or "no")
    print("Process:", adb("shell", "pidof", PACKAGE, check=False).strip() or "not running")
    # Android's own record of why the app's process ended (crash, native abort, ANR, killed).
    exits = adb("shell", "dumpsys", "activity", "exit-info", PACKAGE, check=False)
    print("\n".join(line.strip() for line in exits.splitlines() if re.search(r"reason=|description=|status=", line))[:3000])
    log = adb("logcat", "-d", check=False)
    (SHOTS.parent / "logcat.txt").write_text(log)
    lines = [line for line in log.splitlines() if APP_LOG.search(line) and "uiautomator" not in line and "AppsFilter" not in line]
    print("\n".join(lines[:120]))
    sys.exit(1)


def ok(message: str) -> None:
    print(f"ok: {message}")
    if crashed():
        fail("the app crashed")


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("apk")
    parser.add_argument("--server", help="the address the app checks, as the device sees it")
    parser.add_argument("--live", action="store_true", help="also check the live stream (needs an open public form)")
    parser.add_argument("--only", choices=["batteries"], help="run only this part, after the first screen")
    args = parser.parse_args()

    print(adb("install", "-r", args.apk).strip().splitlines()[-1])
    adb("logcat", "-c")
    activity = adb("shell", "cmd", "package", "resolve-activity", "--brief", PACKAGE).strip().splitlines()[-1]
    if "/" not in activity:
        fail(f"no launcher activity: {activity}")
    # -W waits until the first frame is drawn and prints the launch time (TotalTime, in ms).
    launch = adb("shell", "am", "start", "-W", "-n", activity, check=False)
    print("\n".join(line for line in launch.splitlines() if re.match(r"(Status|LaunchState|TotalTime|Error)", line)))
    first = wait_for(r"^(Mobile check \d|Could not load the forms\.|No forms yet\.)", 60)
    total = re.search(r"TotalTime: (\d+)", launch)
    ok(f"first screen shown; cold start {total.group(1) if total else 'unknown'} ms (debug build)")
    shot("forms")
    if not label(first).startswith("Mobile check"):
        fail(f"the form list of the build's server: {label(first)}")
    ok("the public form list shows the seeded form")
    if args.live:
        # The list once opened scrolled past its first row: rows arrive above the loading footer.
        origin = args.server.replace("10.0.2.2", "localhost")
        newest = call(f"{origin}/api/public/forms?pageSize=1")["items"][0]["name"]
        time.sleep(1)
        rows = {label(n): bounds(n) for n in nodes() if re.search(r"^Mobile check \d", label(n))}
        heights = {name: y2 - y1 for name, (_, y1, _, y2) in rows.items()}
        # A row under the top edge is cut, so its text is less high than the others.
        if heights.get(newest, 0) < max(heights.values(), default=1):
            fail(f"the newest form {newest!r} is not fully on screen: {rows}")
        ok("the list opens at the top, with the newest form")

    if args.only == "batteries":
        check_batteries(args.server)
        return

    tap(text_field())
    adb("shell", "input", "text", "zz-no-match")
    adb("shell", "input", "keyevent", "KEYCODE_BACK")
    wait_for(r"^Nothing matches these filters\.$", 15)
    tap(wait_for(r"^Clear filters$"))
    wait_for(r"^Mobile check \d", 15)
    ok("search finds nothing, and Clear filters brings the rows back")

    tap(wait_for(r"^Server$"))
    wait_for(r"^Check connection$", 15)
    shot("server")

    if args.server:
        # Android puts the description first: "Server address, http://..."
        replace_text(text_field(r"https?://"), args.server)
        tap(wait_for(r"^Check connection$"))
        end = time.monotonic() + 30
        while sum(label(n) == "ok" for n in nodes()) < 2:
            if time.monotonic() > end:
                fail("the APIs did not both answer ok: " + ", ".join(label(n) for n in nodes() if "eachable" in label(n)))
            time.sleep(0.5)
        ok(f"both APIs answer through the app at {args.server}")
        shot("server-ok")
        if args.live:
            tap(wait_for(r"^Check live updates$"))
            node = wait_for(r"^(Live updates: seq|No open|No signal|Live updates failed|The stream)", 30)
            if not label(node).startswith("Live updates: seq"):
                fail(f"live check: {label(node)}")
            ok(f"live stream through the app: {label(node)}")
            shot("live-ok")

    tap(scroll_to(r"^Survey check$"))
    wait_for(r'"type":"ready"', 60)
    ok("the survey rendered in the web view and told the app")
    shot("survey")
    tap(wait_for(r"Your name", 10))
    tap(web_field())
    adb("shell", "input", "text", "Ann")
    adb("shell", "input", "keyevent", "KEYCODE_BACK")
    tap(scroll_to(r"^Complete$", below=r'^\{"type":"ready"\}$'))
    wait_for(r'"type":"completed".*"name":"Ann"', 30)
    ok("the survey completed and sent its answers to the app")
    shot("survey-done")
    adb("shell", "input", "keyevent", "KEYCODE_BACK")

    tap(wait_for(r"^Account$"))
    wait_for(r"^You are not signed in$", 15)
    shot("account-signed-out")
    tap(wait_for(r"^Sign in$"))
    wait_for(r"^Forgot password\?$", 15)
    # The first "Sign in" is the title of the screen.
    tap([n for n in nodes() if label(n) == "Sign in"][-1])
    wait_for(r"^Enter your email\.$", 15)
    wait_for(r"^Enter your password\.$", 5)
    ok("the sign-in screen opens from Account and checks its fields")
    shot("sign-in-empty")
    adb("shell", "input", "keyevent", "KEYCODE_BACK")

    tap(wait_for(r"^Open link$"))
    wait_for(r"^Share link$", 15)
    shot("open-link")
    replace_text(text_field(r"Share link"), f"https://example.invalid/o/{uuid.uuid4()}/take/{uuid.uuid4()}")
    tap(wait_for(r"^Open$"))
    wait_for(r"^Form not found\.$", 60)
    wait_for(r"^The link may be invalid, or the form has been removed or is private\.", 10)
    wait_for(r"If it belongs to your organisation, sign in to open it\.$", 10)
    ok("a pasted link to no form opens the survey screen, which says Form not found. and offers to sign in")
    shot("take-not-found")
    adb("shell", "input", "keyevent", "KEYCODE_BACK")
    replace_text(text_field(r"Share link"), f"/take/{uuid.uuid4()}")
    tap(wait_for(r"^Open$"))
    wait_for(r"^Form not found\.$", 30)
    wait_for(r"^The link may be invalid, or the form has been removed or is private\.$", 10)
    ok("a pasted old link to no form says Form not found. after asking the server")
    shot("open-link-not-found")

    if not args.live:
        return
    tenant, token = seeded_form(args.server)
    open_link(f"o/{tenant}/take/{token}")
    wait_for(r"recorded|Recording", 60)
    wait_for(r"Your name", 30)
    ok("a formbuilder:// link from the phone opens the form")
    shot("deep-link")

    other = OtherPerson(args.server, tenant, token)
    # Shorter than the page's 30 s fallback load, so the signal must have worked.
    other.answer("LiveAnswer")
    wait_for(r"LiveAnswer", 15)
    ok("another person's answer appears in the open form")
    adb("shell", "input", "keyevent", "KEYCODE_HOME")
    time.sleep(3)
    other.answer("AwayAnswer")
    adb("shell", "am", "start", "-n", activity)
    wait_for(r"AwayAnswer", 15)
    ok("back from the background, the form shows what changed meanwhile")
    shot("take-resumed")

    closed = [c["command"] for c in other.log()].count("CloseForm")
    adb("shell", "input", "keyevent", "KEYCODE_BACK")
    wait_for(r"^Share link$", 15)
    other.wait_closed(closed + 1)
    ok("going back logs that the form was closed")

    open_link(f"o/{tenant}/take/{token}")
    wait_for(r"AwayAnswer", 60)
    open_link(f"o/{uuid.uuid4()}/take/{uuid.uuid4()}")
    wait_for(r"^Form not found\.$", 60)
    other.wait_closed(closed + 2)
    adb("shell", "input", "keyevent", "KEYCODE_BACK")
    wait_for(r"^Share link$", 15)
    ok("a second link closes the form that was open")

    # Last, because it submits the seeded form that the live check listens to.
    tap(wait_for(r"^Forms$"))
    tap(wait_for(r"^Mobile check \d", 15))
    wait_for(r"recorded|Recording", 60)
    shot("take")
    answer_and_complete(r"Your name", "Ann")
    wait_for(r"^Thank you!$", 30)
    ok("a public form opened from the list, answered and submitted through the bridge")
    shot("take-done")
    adb("shell", "input", "keyevent", "KEYCODE_BACK")
    wait_for(r"^Submitted$", 30)
    ok("back on the list, the form is Submitted")
    shot("forms-after")
    check_batteries(args.server)


if __name__ == "__main__":
    main()
