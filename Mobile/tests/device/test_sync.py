"""The state of the sync in the top bar, on the pages and in the looks a person can meet it."""

import time
from collections.abc import Callable

import pytest
from appium.webdriver.common.appiumby import AppiumBy
from audit import problems
from conftest import PACKAGE, WEB, open_link, shot
from screen import Screen
from survey import NATIVE, Survey
from test_accessibility import appearance  # noqa: F401
from test_offline import answers, network  # noqa: F401


@pytest.fixture
def bar(driver) -> Callable[[], str]:
    def text() -> str:
        found = driver.find_elements(AppiumBy.ID, "sync-status") or driver.find_elements(AppiumBy.ACCESSIBILITY_ID, "sync-status")
        return found[0].text if found else ""

    return text


def below(driver, text: str) -> None:
    """Shows a text that is under the fold when the text is large."""
    selector = f'new UiSelector().textContains("{text}")'
    driver.execute_script("mobile: scroll", {"strategy": "-android uiautomator", "selector": selector})


def tap(driver, name: str) -> None:
    (driver.find_elements(AppiumBy.ID, name) or driver.find_elements(AppiumBy.ACCESSIBILITY_ID, name))[0].click()


@pytest.mark.parametrize("appearance", ["light", "dark", "large-text"], indirect=True)
def test_every_status_shows(driver, server, form_of, network, bar, appearance):  # noqa: F811
    # Without what earlier tests left on the phone: their deleted forms need attention.
    driver.execute_script("mobile: shell", {"command": "pm", "args": ["clear", PACKAGE]})
    form = form_of("Mobile check")
    driver.activate_app(PACKAGE)
    screen = Screen(driver, WEB)
    found = []

    def look(name: str, start: str) -> None:
        driver.switch_to.context(NATIVE)
        screen.wait(lambda: bar().startswith(start), seconds=30)
        found.extend(problems(driver, name))
        shot(driver, f"sync-{appearance}-{name}")

    look("up-to-date", "Up to date, ")
    s = open_link(driver, form)
    s.wait(lambda: server.log(form))
    look("form-up-to-date", "Up to date, ")

    network(False)
    look("form-offline", "Offline")
    s.attach()
    s.type("name", "Ann")
    look("form-waiting", "Offline, 1 form waiting")
    tap(driver, "sync-status")
    screen.text("Last sync")
    below(driver, form["name"])
    look("details-waiting", "Offline, 1 form waiting")
    tap(driver, "sync-button")
    below(driver, "Offline, 1 form waiting")
    screen.text("The server does not answer.")
    look("details-failed", "Offline, 1 form waiting")
    driver.back()
    driver.back()
    screen.tab("Forms").text("Waiting to send")
    look("list-waiting", "Offline, 1 form waiting")

    network(True)
    started = time.monotonic()
    s.wait(lambda: "name" in answers(server, form), seconds=30)
    print(f"offline: last answer stored {time.monotonic() - started:.1f} s after the network was back")
    look("list-sent", "Up to date, ")
    screen.wait(lambda: not screen.shows("Waiting to send") and not screen.shows("Offline."))

    # The owner deletes the form while its answers are on the phone.
    form = server.deploy("Mobile check")
    s = open_link(driver, form)
    s.wait(lambda: server.log(form))
    network(False)
    s.type("name", "Bob")
    look("form-again", "Offline, 1 form waiting")
    if driver.is_keyboard_shown():
        driver.hide_keyboard()
    driver.back()
    screen.text("Paste the link")
    server.call("DELETE", f"/api/forms/{form['id']}")
    network(True)
    look("attention", "1 form needs attention")
    tap(driver, "sync-status")
    below(driver, "This form was removed or is private.")
    look("details-attention", "1 form needs attention")
    driver.back()
    assert not found, "\n" + "\n".join(map(str, found))
