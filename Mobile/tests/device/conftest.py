"""Appium session for the installed app, and what the tests share. Run by Mobile/scripts/appium.sh."""

import os
from collections.abc import Callable, Iterator
from pathlib import Path

import pytest
from appium import webdriver
from appium.options.android import UiAutomator2Options
from server import Server

ORIGIN = os.environ.get("MOBILE_ORIGIN", "http://localhost:4200")
PACKAGE = "io.github.bthek1.inform"
PICKER = "com.google.android.documentsui"
SHOTS = Path(__file__).resolve().parents[2] / "test-results/screenshots"
WEB = f"WEBVIEW_{PACKAGE}"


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
    session = webdriver.Remote("http://127.0.0.1:4723", options=options)
    # A run that failed can leave Android's file picker on top of the app.
    for app in (PICKER, PACKAGE):
        session.terminate_app(app)
    session.activate_app(PACKAGE)
    yield session
    session.quit()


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
