"""Signing in: a new account, a private form, staying signed in, and what a visitor gets instead."""

import json
import time
import urllib.request
from collections.abc import Iterator
from datetime import UTC, datetime

import pytest
from appium.webdriver.common.appiumby import AppiumBy
from conftest import ORIGIN, PACKAGE, WEB, open_link, shot, submitted
from selenium.webdriver.common.by import By
from server import EMAIL, PASSWORD, Server, fold
from survey import NATIVE, Survey

NEW_PASSWORD = "a password from appium"


class Screen(Survey):
    """The app's own screens."""

    def tab(self, name: str) -> "Screen":
        self.driver.switch_to.context(NATIVE)
        self.first(lambda: self.driver.find_elements(AppiumBy.ACCESSIBILITY_ID, name)).click()
        return self

    def text(self, text: str):
        return self.first(lambda: self.driver.find_elements(By.XPATH, f'//*[contains(@text, "{text}")]'))

    def shows(self, text: str) -> bool:
        return bool(self.driver.find_elements(By.XPATH, f'//*[contains(@text, "{text}")]'))

    def button(self, text: str) -> None:
        self.first(lambda: self.driver.find_elements(By.XPATH, f'//android.widget.Button[@text="{text}"]')).click()

    def fill(self, label: str, text: str) -> None:
        path = f'//android.widget.TextView[@text="{label}"]/following::android.widget.EditText[1]'
        field = self.first(lambda: self.driver.find_elements(By.XPATH, path))
        field.clear()
        field.send_keys(text)
        self.driver.hide_keyboard()

    def sign_in(self, email: str, password: str) -> None:
        self.fill("Email", email)
        self.fill("Password", password)
        self.button("Sign in")

    def sign_out(self) -> None:
        self.tab("Account")
        self.wait(lambda: self.shows("You are not signed in") or self.shows("Sign out") or self.shows("Change password"))
        if self.shows("You are not signed in"):
            return
        # Below the fold on a small screen.
        self.driver.execute_script(
            "mobile: scroll", {"strategy": "-android uiautomator", "selector": 'new UiSelector().text("Sign out")'}
        )
        # A tap while the page still scrolls only stops it.
        self.wait(lambda: self._place("Sign out") == self._place("Sign out"))
        self.button("Sign out")
        self.text("You are not signed in")

    def _place(self, text: str) -> dict:
        place = self.text(text).location
        time.sleep(0.3)
        return place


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


@pytest.fixture
def private_form(server) -> Iterator[dict]:
    """A form of the seeded organisation that only its users can open."""
    kind = server.private_type()
    yield server.form_of(kind["id"])
    server.call("DELETE", f"/api/form-types/{kind['id']}")


def mail(email: str, kind: str) -> str:
    """The latest email of this kind to the address, from the development mailbox."""
    with urllib.request.urlopen(f"{ORIGIN}/api/auth/dev/mailbox/{email}", timeout=15) as r:
        message = json.load(r)
    assert message["kind"] == kind, message
    return message["secret"]


def test_sign_up_private_form_restart_reset_sign_out(driver, screen, private_form):
    email = f"appium-{datetime.now(UTC):%Y%m%d%H%M%S}@example.com"
    screen.button("Create an account")
    screen.fill("Email", email)
    screen.fill("Password", "short")
    screen.button("Create account")
    screen.text("Use at least 12 characters.")
    screen.fill("Password", "short but longer")
    # What an accessibility service reads: the names of the fields, never the password.
    source = driver.page_source
    assert 'hint="Password"' in source and "short but longer" not in source
    screen.button("Create account")
    screen.text("Email not confirmed.")

    # The organisation of the new account is set up during the first request for its list.
    screen.tab("Forms").text("No forms yet.")
    user = Server(ORIGIN, email, "short but longer")
    kind = user.private_type()
    password = "short but longer"
    try:
        form = user.form_of(kind["id"])
        screen.tab("Batteries").text("No batteries yet.")
        # Another start of the app: still signed in, and the list has the new form.
        driver.terminate_app(PACKAGE)
        driver.activate_app(PACKAGE)
        screen.text(form["name"])
        screen.text("Private")
        shot(driver, "appium-own-forms")
        screen.tap_text(form["name"])
        screen.attach()
        screen.type("name", "Ann")
        screen.press("Complete")
        saved = submitted(screen, user, form)
        assert saved["answers"] == {"name": "Ann"} == fold(user.log(form))

        # Another organisation's private form is as good as missing, and there is no more to sign in to.
        s = open_link(driver, private_form)
        assert "Form not found." in s.find('[data-testid="take-not-found"]').text
        assert "ign in" not in s.find('[data-testid="take-not-found"]').text
        driver.switch_to.context(NATIVE)
        driver.back()

        screen.tab("Account").button("Send confirmation email")
        screen.text("Confirmation email sent.")
        with urllib.request.urlopen(mail(email, "Confirmation link"), timeout=15) as r:
            assert r.status == 200
        screen.tab("Forms").tab("Account").text("Email confirmed.")
        shot(driver, "appium-account")
        screen.sign_out()

        screen.button("Sign in")
        screen.button("Forgot password?")
        screen.fill("Email", email)
        screen.button("Send code")
        screen.text("a reset code is on its way.")
        screen.button("Enter the code")
        screen.fill("Reset code", mail(email, "Password reset code"))
        screen.fill("New password", NEW_PASSWORD)
        shot(driver, "appium-reset-password")
        screen.button("Change password")
        screen.text("Your password is changed.")
        password = NEW_PASSWORD
        screen.button("Sign in")
        screen.fill("Password", NEW_PASSWORD)
        screen.button("Sign in")
        screen.text("Email confirmed.")
    finally:
        Server(ORIGIN, email, password).call("DELETE", f"/api/form-types/{kind['id']}")


def test_sign_in_returns_to_the_private_form(driver, screen, server, private_form):
    s = open_link(driver, private_form)
    hint = s.find('[data-testid="take-not-found"]')
    assert "If it belongs to your organisation, sign in to open it." in hint.text
    shot(driver, "appium-private-not-found")
    s.attach()
    s.click(s.find('[data-testid="take-not-found"] button'))
    driver.switch_to.context(NATIVE)
    screen.sign_in(EMAIL, "not the password")
    screen.text("Wrong email or password.")
    shot(driver, "appium-sign-in-failed")
    screen.fill("Password", PASSWORD)
    screen.button("Sign in")

    s.attach()
    s.type("name", "Bo")
    s.wait(lambda: [c["payload"]["value"] for c in server.log(private_form) if c["command"] == "ChangeAnswer"] == ["Bo"])
    # Signing out closes the form first, with its last events.
    screen.sign_out()
    assert server.log(private_form)[-1]["command"] == "CloseForm"
    assert open_link(driver, private_form).find('[data-testid="take-not-found"]')


def test_an_own_battery_opens_from_the_list(driver, screen, server):
    kinds = server.call("GET", "/api/battery-types?search=Mobile%20check&pageSize=100")["items"]
    kind = next(k for k in kinds if k["title"] == "Mobile check battery")
    name = f"Appium {datetime.now(UTC):%H%M%S%f}"
    battery = server.call("POST", "/api/batteries", {"batteryTypeId": kind["id"], "name": name})
    try:
        shot(driver, "appium-signed-out")
        screen.button("Sign in")
        screen.sign_in(EMAIL, PASSWORD)
        screen.text("Email not confirmed.")
        shot(driver, "appium-signed-in")
        screen.tab("Batteries").text(name)
        assert not screen.shows("open the link you were sent")
        shot(driver, "appium-own-batteries")
        screen.tap_text(name)
        screen.text("Survey 1 of 2")
        screen.attach()
        screen.type("name", "Di")
        shot(driver, "appium-own-battery")
        driver.back()
        # The same list, with the rows of everyone: these do not open.
        screen.tab("Batteries").text(name)
        screen.tap_text("Your organisation")
        screen.tap_text("All organisations")
        screen.text("open the link you were sent")
    finally:
        server.call("DELETE", f"/api/batteries/{battery['id']}")
