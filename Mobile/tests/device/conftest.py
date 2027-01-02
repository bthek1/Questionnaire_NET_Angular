"""Appium session for the installed app, and what the tests share. Run by Mobile/scripts/appium.sh."""

import os
from collections.abc import Callable, Iterator
from pathlib import Path

import pytest
from appium import webdriver
from appium.options.android import UiAutomator2Options
from screen import Screen
from selenium.common.exceptions import WebDriverException
from server import Server
from survey import NATIVE, Survey

ORIGIN = os.environ.get("MOBILE_ORIGIN", "http://localhost:4200")
PACKAGE = "io.github.bthek1.inform"
PICKER = "com.google.android.documentsui"
SHOTS = Path(__file__).resolve().parents[2] / "test-results/screenshots"
WEB = f"WEBVIEW_{PACKAGE}"


def shot(driver, name: str) -> None:
    driver.switch_to.context(NATIVE)
    SHOTS.mkdir(parents=True, exist_ok=True)
    driver.get_screenshot_as_file(str(SHOTS / f"{name}.png"))


def open_link(driver, form) -> Survey:
    """The survey screen of this form, whatever it says."""
    url = f"formbuilder://o/{form['tenantId']}/take/{form['shareToken']}"
    driver.execute_script("mobile: deepLink", {"url": url, "package": PACKAGE})
    return Survey(driver, WEB).attach()


def open_form(driver, form) -> Survey:
    survey = open_link(driver, form)
    survey.find(".sd-page")
    return survey


def submitted(s: Survey, server, form) -> dict:
    """The stored form, once the submit has reached the server."""
    return s.wait(lambda: (f := server.call("GET", f"/api/forms/{form['id']}"))["submittedAt"] and f)


@pytest.fixture(scope="session")
def driver() -> Iterator[webdriver.Remote]:
    options = UiAutomator2Options()
    options.app_package = PACKAGE
    options.app_wait_activity = "*"
    options.no_reset = True
    options.force_app_launch = True
    options.new_command_timeout = 120
    # The emulator may run on another machine, behind an SSH tunnel (Docs/mobile.md): fixed ports,
    # so that the tunnel can carry them, and the tunnel's own address, or Appium finds them in use.
    if adb_host := os.environ.get("MOBILE_ADB_HOST"):
        options.set_capability("appium:remoteAdbHost", adb_host)
    options.system_port = 8200
    options.set_capability("appium:webviewDevtoolsPort", 8202)
    options.set_capability("appium:chromeOptions", {"androidDevToolsPort": 8201})
    options.set_capability("appium:chromedriverAutodownload", True)
    # Both off, or Appium runs `dumpsys activity cao` at every change of context. In Android 16 that dump
    # and a change of window take the same two locks in opposite order: Android can hang, and then its
    # watchdog kills every app.
    options.set_capability("appium:ensureWebviewsHavePages", False)
    options.set_capability("appium:enableWebviewDetailsCollection", False)
    session = webdriver.Remote("http://127.0.0.1:4723", options=options)
    # A run that failed can leave Android's file picker on top of the app.
    for app in (PICKER, PACKAGE):
        session.terminate_app(app)
    session.activate_app(PACKAGE)
    yield session
    session.quit()


@pytest.fixture(autouse=True)
def native(driver) -> None:
    """Every test starts outside the web view. One that looks for a native text from inside it, after
    the app was stopped, costs Appium its chromedriver: no later test gets into a web view again."""
    driver.switch_to.context(NATIVE)


@pytest.fixture(scope="session")
def server() -> Server:
    return Server(ORIGIN)


@pytest.fixture
def form_of(server: Server) -> Iterator[Callable[[str], dict]]:
    """Deploys a form of a seeded type, and deletes it after the test."""
    made: list[dict] = []

    def deploy(type_title: str) -> dict:
        made.append(server.deploy(type_title))
        return made[-1]

    yield deploy
    for form in made:
        server.call("DELETE", f"/api/forms/{form['id']}")


@pytest.fixture
def screen(driver) -> Iterator[Screen]:
    """Starts and ends signed out."""
    s = Screen(driver, WEB)
    s.sign_out()
    yield s
    driver.switch_to.context(NATIVE)
    # A test that failed can leave a sign-in screen open, or a screen without tabs.
    driver.terminate_app(PACKAGE)
    driver.activate_app(PACKAGE)
    s.sign_out()


@pytest.hookimpl(wrapper=True)
def pytest_runtest_makereport(item, call):
    """A picture of the screen a test failed on, before its fixtures clean up."""
    report = yield
    if report.failed and call.when == "call" and "driver" in item.funcargs:
        try:
            shot(item.funcargs["driver"], f"appium-{item.name}-failed")
        except WebDriverException as e:
            # The driver can be what failed, and an error in a hook ends the whole run.
            print(f"No picture: {e.msg}")
    return report
