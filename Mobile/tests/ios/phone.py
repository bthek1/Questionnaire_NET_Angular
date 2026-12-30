"""The app on an iPhone, found by what accessibility services see. A web view is part of that tree."""

import time
from collections.abc import Callable
from pathlib import Path

from appium import webdriver
from appium.webdriver.common.appiumby import AppiumBy
from selenium.common.exceptions import NoSuchElementException, StaleElementReferenceException, WebDriverException
from selenium.webdriver.remote.webelement import WebElement
from selenium.webdriver.support.ui import WebDriverWait

BUNDLE = "io.github.bthek1.inform"
RESULTS = Path(__file__).resolve().parents[2] / "test-results"

BUTTON = "XCUIElementTypeButton"
FIELD = "XCUIElementTypeTextField"
SECRET = "XCUIElementTypeSecureTextField"


class Phone:
    def __init__(self, driver: webdriver.Remote) -> None:
        self.driver = driver

    def wait(self, condition: Callable[[], object], seconds: float = 30, what: str = ""):
        gone = (NoSuchElementException, StaleElementReferenceException)
        return WebDriverWait(self.driver, seconds, 0.3, ignored_exceptions=gone).until(lambda _: condition(), what)

    def all(self, predicate: str) -> list[WebElement]:
        return self.driver.find_elements(AppiumBy.IOS_PREDICATE, f"visible == 1 AND ({predicate})")

    def find(self, predicate: str, seconds: float = 30) -> WebElement:
        return self.wait(lambda: next(iter(self.all(predicate)), None), seconds, f"Not on screen: {predicate}")

    def text(self, text: str, seconds: float = 30) -> WebElement:
        return self.find(f'label CONTAINS "{text}"', seconds)

    def chosen(self, choice: str) -> WebElement:
        """A picker: its label is its name, and its value the choice."""
        return self.find(f'type == "{BUTTON}" AND value == "{choice}"')

    def shows(self, text: str) -> bool:
        return bool(self.all(f'label CONTAINS "{text}"'))

    def tap(self, predicate: str) -> None:
        """A screen drawn again between finding and tapping gives a stale element; then it looks again."""
        self.wait(lambda: self.find(predicate).click() is None)

    def button(self, label: str) -> None:
        self.tap(f'type == "{BUTTON}" AND label == "{label}"')

    def tab(self, name: str) -> "Phone":
        bar = f'**/XCUIElementTypeTabBar/**/{BUTTON}[`label == "{name}"`]'
        self.wait(lambda: self.driver.find_element(AppiumBy.IOS_CLASS_CHAIN, bar).click() is None, what=f"No tab {name}")
        return self

    def back(self) -> None:
        self.driver.back()

    def scroll_to(self, predicate: str) -> None:
        for _ in range(6):
            if self.all(predicate):
                return
            self.driver.execute_script("mobile: swipe", {"direction": "up"})
        raise AssertionError(f"Not on this page: {predicate}")

    def restart(self) -> None:
        self.driver.terminate_app(BUNDLE)
        try:
            self.driver.activate_app(BUNDLE)
        except WebDriverException as e:
            # The simulator in CI can be too busy to start a process within the 30 s of iOS.
            if "Timed out attempting to launch app" not in str(e):
                raise
            print("the simulator did not start the app in 30 s; once more")
            self.driver.activate_app(BUNDLE)

    def open_link(self, form: dict) -> None:
        url = f"formbuilder://o/{form['tenantId']}/take/{form['shareToken']}"
        self.driver.execute_script("mobile: deepLink", {"url": url, "bundleId": BUNDLE})
        self.form_shown()

    def form_shown(self) -> None:
        """The processes of a web view can take 27 s to start on the simulator in CI, usually 1 to 11."""
        start = time.monotonic()
        self.text("History (", seconds=120)
        print(f"form shown after {time.monotonic() - start:.0f} s")

    def question(self, title: str) -> WebElement:
        return self.find(f'type == "{FIELD}" AND label CONTAINS "{title}"')

    def appearance(self, style: str) -> None:
        self.driver.execute_script("mobile: setAppearance", {"style": style})

    def shot(self, name: str) -> None:
        shots = RESULTS / "screenshots"
        shots.mkdir(parents=True, exist_ok=True)
        self.driver.get_screenshot_as_file(str(shots / f"{name}.png"))

    def evidence(self, name: str) -> None:
        """What was on screen when a test failed: the picture, and the tree its elements come from."""
        try:
            self.shot(name)
            (RESULTS / f"{name}.xml").write_text(self.driver.page_source)
        except WebDriverException as e:
            print(f"No evidence of {name}: {e.msg}")
