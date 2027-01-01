"""Every screen as an accessibility service sees it, large text, landscape, and less motion."""

import os
import time
from collections.abc import Callable, Iterator

import pytest
from appium.webdriver.common.appiumby import AppiumBy
from audit import Problem, problems
from conftest import PACKAGE, open_form, open_link, shot, submitted
from server import EMAIL, PASSWORD
from survey import NATIVE


def setting(driver, group: str, name: str, value: str) -> None:
    driver.execute_script("mobile: shell", {"command": "settings", "args": ["put", group, name, value]})


def restart(driver) -> None:
    driver.terminate_app(PACKAGE)
    driver.activate_app(PACKAGE)


LOOKS = {"light": ("1.0", "no"), "dark": ("1.0", "yes"), "large-text": ("2.0", "no")}


@pytest.fixture(params=os.environ.get("MOBILE_LOOKS", " ".join(LOOKS)).split())
def appearance(driver, request) -> Iterator[str]:
    def use(font_scale: str, night: str) -> None:
        setting(driver, "system", "font_scale", font_scale)
        driver.execute_script("mobile: shell", {"command": "cmd", "args": ["uimode", "night", night]})

    use(*LOOKS[request.param])
    yield request.param
    use(*LOOKS["light"])


@pytest.fixture
def battery(server) -> Iterator[dict]:
    made = server.battery()
    yield made
    server.call("DELETE", f"/api/batteries/{made['id']}")


def test_every_screen_has_names_and_large_targets(driver, appearance, screen, server, form_of, battery):
    """Also takes the pictures of every screen, screen-<look>-<name>.png."""
    # Android draws an activity again for a new font size, and MAUI's pages with it.
    restart(driver)
    found: list[Problem] = []

    def look(name: str, ready: Callable[[], object]) -> None:
        driver.switch_to.context(NATIVE)
        ready()
        found.extend(problems(driver, name))
        shot(driver, f"screen-{appearance}-{name}")

    form = form_of("Mobile check showcase")
    look("forms", lambda: screen.text(form["name"]))
    look("batteries", lambda: screen.tab("Batteries").text("open the link you were sent"))
    look("open-link", lambda: screen.tab("Open link").text("Paste the link"))
    screen.button("Open")
    look("open-link-error", lambda: screen.text("link"))
    look("server", lambda: screen.tab("Server").text("Server"))
    screen.tap_below("Survey check")
    look("survey-check", lambda: screen.text("Your name"))
    driver.back()
    look("signed-out", lambda: screen.tab("Account").text("You are not signed in"))
    screen.button("Create an account")
    look("register", lambda: screen.text("Password"))
    driver.back()
    screen.button("Sign in")
    look("sign-in", lambda: screen.text("Forgot password?"))
    screen.tap_below("Forgot password?")
    look("forgot-password", lambda: screen.text("Send code"))
    screen.fill("Email", "nobody@example.com")
    screen.button("Send code")
    screen.tap_below("Enter the code")
    look("reset-password", lambda: screen.text("Reset code"))
    driver.back()
    screen.tab("Account")
    if screen.shows("You are not signed in"):
        screen.button("Sign in")
    screen.sign_in(EMAIL, PASSWORD)
    look("account", lambda: screen.text("Email not confirmed."))
    look("own-forms", lambda: screen.tab("Forms").text("Your organisation"))
    screen.tap(lambda: driver.find_elements(AppiumBy.XPATH, '//*[contains(@resource-id, "sync-status") or @content-desc="sync-status"]'))
    look("sync", lambda: screen.text("Last sync"))
    driver.back()

    s = open_form(driver, form)
    # A web view shares its content with accessibility services a moment after it draws it.
    look("survey", lambda: screen.text("History ("))
    s.attach()
    s.open_history()
    # Accessibility services know of the panel a moment before it is drawn.
    look("survey-history", lambda: (screen.text("Close"), time.sleep(1)))
    driver.back()
    missing = open_link(driver, {**form, "shareToken": "0" * 8 + "-0000-4000-8000-" + "0" * 12})
    missing.find('[data-testid="take-not-found"]')
    look("not-found", lambda: None)
    driver.back()
    link = lambda path: driver.execute_script("mobile: deepLink", {"url": f"formbuilder://o/{form['tenantId']}/{path}", "package": PACKAGE})
    link(f"take-battery/{battery['shareToken']}")
    look("battery", lambda: (screen.text("Survey 1 of 2"), screen.text("Your name")))
    driver.back()
    link("forms")
    look("organisation-forms", lambda: screen.text("The public forms of organisation"))
    driver.back()
    assert not found, "\n" + "\n".join(map(str, found))


@pytest.fixture
def landscape(driver) -> Iterator[None]:
    yield
    driver.orientation = "PORTRAIT"


def test_turning_the_phone_keeps_the_answers(driver, screen, server, form_of, landscape):
    form = form_of("Mobile check")
    s = open_form(driver, form)
    s.type("name", "Ann")
    driver.switch_to.context(NATIVE)
    driver.orientation = "LANDSCAPE"
    s.attach()
    s.wait(lambda: s.js("return innerWidth > innerHeight"))
    assert s.js("return arguments[0].value", s.within("name", "input")) == "Ann"
    assert s.js("return document.documentElement.scrollWidth <= innerWidth")
    shot(driver, "appium-landscape-survey")
    s.attach()
    s.press("Complete")
    submitted(s, server, form)
    driver.switch_to.context(NATIVE)
    driver.back()
    screen.tab("Forms").text("Newest first")
    # Side by side, so that the list keeps its height.
    search, status = (driver.find_element(AppiumBy.ID, f"{PACKAGE}:id/{i}").rect for i in ("list-search", "list-status"))
    assert status["x"] >= search["x"] + search["width"]
    shot(driver, "appium-landscape-forms")


@pytest.fixture
def no_animations(driver) -> Iterator[None]:
    """Android's "Remove animations"."""
    setting(driver, "global", "animator_duration_scale", "0")
    restart(driver)
    yield
    setting(driver, "global", "animator_duration_scale", "1")
    restart(driver)


def test_remove_animations_reaches_the_survey(driver, form_of, no_animations):
    s = open_form(driver, form_of("Mobile check"))
    # What the jump in the history asks (RecordedSurvey.travelTo): without it, it lands at once.
    assert not s.js("return matchMedia('(prefers-reduced-motion: no-preference)').matches")
