"""Signing in: a new account, a private form, staying signed in, and what a visitor gets instead."""

import json
import urllib.request
from collections.abc import Iterator
from datetime import UTC, datetime

import pytest
from conftest import ORIGIN, PACKAGE, open_link, shot, submitted
from server import EMAIL, PASSWORD, Server, fold
from survey import NATIVE

NEW_PASSWORD = "a password from appium"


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
