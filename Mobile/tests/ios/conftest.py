"""Appium session for the app that Mobile/scripts/simulator.sh installed. Run by Mobile/scripts/appium.sh."""

import os
import sys
import urllib.request
from collections.abc import Callable, Iterator
from pathlib import Path

import pytest
from appium import webdriver
from appium.options.ios import XCUITestOptions
from phone import BUNDLE, Phone

# The seeded server and its owner are the same for both platforms.
sys.path.append(str(Path(__file__).resolve().parents[1] / "device"))
from server import Server  # noqa: E402

ORIGIN = os.environ.get("MOBILE_ORIGIN", "http://localhost:4200")


@pytest.fixture(scope="session")
def driver() -> Iterator[webdriver.Remote]:
    options = XCUITestOptions()
    options.udid = os.environ["MOBILE_SIMULATOR"]
    options.bundle_id = BUNDLE
    options.no_reset = True
    # The Mac in CI has stood still for two minutes, and an ended session fails every test after it.
    options.new_command_timeout = 600
    # The first session builds WebDriverAgent with Xcode, which takes minutes.
    options.wda_launch_timeout = 600_000
    options.wda_connection_timeout = 600_000
    options.set_capability("appium:simulatorStartupTimeout", 300_000)
    # The default port of WebDriverAgent is 8100, which is AuthApi's.
    options.wda_local_port = 8105
    # Without it Appium boots the simulator again to show its window: 5 minutes in CI.
    options.set_capability("appium:isHeadless", True)
    # MAUI nests its views deeper than the 50 levels that WebDriverAgent reads by default.
    options.set_capability("appium:settings[snapshotMaxDepth]", 120)
    session = webdriver.Remote("http://127.0.0.1:4723", options=options)
    yield session
    session.quit()


@pytest.fixture
def phone(driver) -> Phone:
    """Each test starts with a new start of the app."""
    p = Phone(driver)
    p.restart()
    return p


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
def network() -> Iterator[Callable[[bool], None]]:
    """The simulator has no airplane mode: the proxy in front of the server plays dead (proxy.mjs)."""

    def switch(on: bool) -> None:
        urllib.request.urlopen(urllib.request.Request(f"{ORIGIN}/{'online' if on else 'offline'}", method="POST"), timeout=10)

    yield switch
    switch(True)


@pytest.fixture
def file_form(server: Server) -> Iterator[dict]:
    """A form that only asks for a file."""
    survey = {"pages": [{"name": "p1", "elements": [{"type": "file", "name": "photo", "title": "Your photo", "storeDataAsText": True}]}]}
    kind = server.call("POST", "/api/form-types", {"title": "Appium file", "formJson": survey, "isPublic": True})
    yield server.form_of(kind["id"])
    server.call("DELETE", f"/api/form-types/{kind['id']}")


@pytest.hookimpl(wrapper=True)
def pytest_runtest_makereport(item, call):
    """Evidence of the screen a test failed on, before its fixtures clean up."""
    report = yield
    if report.failed and call.when == "call" and "phone" in item.funcargs:
        item.funcargs["phone"].evidence(f"ios-{item.name}-failed")
    return report
