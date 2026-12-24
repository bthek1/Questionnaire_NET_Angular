"""What an accessibility service finds on the screen: controls without a name, and small touch targets."""

import re
from dataclasses import dataclass
from xml.etree import ElementTree

# Android's own minimum for a finger, in dp.
TARGET = 48


@dataclass(frozen=True)
class Problem:
    screen: str
    rule: str
    what: str

    def __str__(self) -> str:
        return f"{self.screen}: {self.rule}: {self.what}"


def _own_name(node) -> str:
    return next((v for key in ("content-desc", "text", "hint") if (v := node.get(key, "").strip())), "")


def _on(node, key: str) -> bool:
    return node.get(key) == "true"


def _name(node) -> str:
    """Its own name, or what a screen reader collects from the parts that are not controls themselves."""
    parts = [_name(child) for child in node if not _on(child, "clickable")]
    return _own_name(node) or " ".join(p for p in parts if p)


def problems(driver, screen: str) -> list[Problem]:
    """For the native context: it holds the controls of a web view too."""
    root = ElementTree.fromstring(driver.page_source)
    dp = driver.execute_script("mobile: getDisplayDensity") / 160
    found = []

    def visit(node, clip: tuple[int, ...]) -> None:
        box = tuple(map(int, re.findall(r"-?\d+", node.get("bounds", "")))) or clip
        if (_on(node, "clickable") or _on(node, "checkable")) and _on(node, "enabled"):
            left, top, right, bottom = box
            name = _name(node)
            what = f"{node.get('class', '').rpartition('.')[2]} {name[:50]!r} {node.get('resource-id', '').rpartition('/')[2]}"
            if not name:
                found.append(Problem(screen, "no name", f"{what} {box}"))
            # A control that touches the edge of what scrolls it is cut off there, not small.
            cut = top <= clip[1] or bottom >= clip[3]
            if not cut and min(right - left, bottom - top) < TARGET * dp - 1:
                found.append(Problem(screen, "small", f"{what} {(right - left) / dp:.0f}x{(bottom - top) / dp:.0f} dp"))
        for child in node:
            visit(child, box if _on(node, "scrollable") else clip)

    size = driver.get_window_size()
    visit(root, (0, 0, size["width"], size["height"]))
    return found
