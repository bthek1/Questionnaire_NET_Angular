"""Answers given without a connection reach the server later, whatever happens to the app."""

import os
import time
from collections.abc import Callable, Iterator

import pytest
from conftest import PACKAGE, WEB, open_form, open_link, shot
from screen import Screen
from server import fold
from survey import Survey

KILLS = int(os.environ.get("MOBILE_KILLS", "2"))


@pytest.fixture
def network(driver) -> Iterator[Callable[[bool], None]]:
    def switch(on: bool) -> None:
        args = ["connectivity", "airplane-mode", "disable" if on else "enable"]
        driver.execute_script("mobile: shell", {"command": "cmd", "args": args})

    # Android keeps the setting through a restart, so a run that died can have left it on.
    switch(True)
    yield switch
    switch(True)


def answers(server, form) -> dict:
    return fold(server.log(form)) if server.log(form) else {}


def test_answers_survive_a_kill_while_offline(driver, server, form_of, network):
    """`MOBILE_KILLS=20` for the number in issue #32. A form each time, with someone else's answer in between."""
    times = []
    for n in range(KILLS):
        form = form_of("Mobile check")
        s = open_form(driver, form)
        s.wait(lambda: server.log(form))
        network(False)
        s.type("name", f"Offline {n}")
        # Killed at once: nothing gets a chance to clean up.
        driver.terminate_app(PACKAGE)
        assert "name" not in answers(server, form)
        server.answer_as_someone_else(form, "other", "meanwhile")
        network(True)
        driver.activate_app(PACKAGE)
        started = time.monotonic()
        s.wait(lambda: "name" in answers(server, form), seconds=30)
        times.append(time.monotonic() - started)
        print(f"offline: kill {n + 1}, stored after {times[-1]:.1f} s")
        assert answers(server, form) == {"name": f"Offline {n}", "other": "meanwhile"}
        seqs = [c["seq"] for c in server.log(form)]
        assert seqs == list(range(len(seqs)))
    print(f"offline: {KILLS} kills, 0 answers lost; stored {max(times):.1f} s after the start at most")


def test_a_form_closed_offline_is_sent_when_the_network_is_back(driver, server, form_of, network):
    form = form_of("Mobile check")
    s = open_form(driver, form)
    s.wait(lambda: server.log(form))
    network(False)
    s.type("name", "Ann")
    shot(driver, "appium-offline-form")
    driver.back()
    time.sleep(3)
    network(True)
    s.wait(lambda: server.log(form)[-1]["command"] == "CloseForm", seconds=30)
    assert answers(server, form) == {"name": "Ann"}


def test_every_public_form_opens_after_a_start_without_the_network(driver, server, form_of, network):
    """The Feature Showcase, which this phone has never opened."""
    form = form_of("Mobile check showcase")
    path = f"/api/tenants/{form['tenantId']}/forms/by-token/{form['shareToken']}/commands"
    start = {"seq": 0, "command": "StartForm", "at": "2026-01-01T00:00:00Z", "payload": {"data": {}, "pageNo": 0, "formHash": ""}}
    server.call("POST", path, {"commands": [start]})
    server.answer_as_someone_else(form, "text_plain", "from the web")
    # The app syncs at its start. Only changes are loaded, so this is enough.
    driver.terminate_app(PACKAGE)
    driver.activate_app(PACKAGE)
    time.sleep(10)
    driver.terminate_app(PACKAGE)
    network(False)
    driver.activate_app(PACKAGE)

    screen = Screen(driver, WEB).tab("Forms")
    screen.text("Offline. These forms were saved on this phone")
    row = screen.text(form["name"])
    shot(driver, "appium-offline-list")
    row.click()
    s = Survey(driver, WEB).attach()
    s.find(".sd-page")
    assert s.page_title() == "Text & Number Inputs"
    s.wait(lambda: s.js("return arguments[0].value", s.within("text_plain", "input")) == "from the web")
    s.type("text_number", "42")
    shot(driver, "appium-offline-showcase")
    s.attach()
    network(True)
    started = time.monotonic()
    s.wait(lambda: "text_number" in answers(server, form), seconds=60)
    print(f"offline: answer to a saved form stored {time.monotonic() - started:.1f} s after the network was back")
    got = answers(server, form)
    assert (got["text_plain"], got["text_number"]) == ("from the web", 42)
    seqs = [c["seq"] for c in server.log(form)]
    assert seqs == list(range(len(seqs)))


def completed(server, form) -> dict:
    """The form once it is submitted, with a log that gives the same answers and has no gap."""
    stored = server.call("GET", f"/api/forms/{form['id']}")
    if stored["submittedAt"]:
        log = server.log(form)
        assert fold(log) == stored["answers"]
        assert [c["seq"] for c in log] == list(range(len(log)))
        assert [c["command"] for c in log].count("CompleteForm") == 1
    return stored


def test_forms_completed_offline_are_submitted_once(driver, server, form_of, network):
    """One closed and killed after it, one still on the screen."""
    forms = [form_of("Mobile check") for _ in range(2)]
    screen = Screen(driver, WEB)
    # The app syncs at its start, and both forms are new.
    driver.terminate_app(PACKAGE)
    driver.activate_app(PACKAGE)
    screen.text(forms[1]["name"])
    time.sleep(3)
    network(False)
    for n, form in enumerate(forms):
        s = open_form(driver, form)
        s.type("name", f"Offline {n}")
        s.press("Complete")
        s.find('[data-testid="take-saved"]')
        shot(driver, f"appium-offline-saved-{n}")
        if n == 0:
            driver.terminate_app(PACKAGE)
            driver.activate_app(PACKAGE)
            # It opens as completed, not as a survey.
            open_link(driver, form).find('[data-testid="take-saved"]')
            driver.back()
    assert not any(server.call("GET", f"/api/forms/{f['id']}")["submittedAt"] for f in forms)
    network(True)
    started = time.monotonic()
    s.wait(lambda: all(completed(server, f)["submittedAt"] for f in forms), seconds=30)
    print(f"offline: 2 forms completed offline were submitted {time.monotonic() - started:.1f} s after the network was back")
    assert [completed(server, f)["answers"] for f in forms] == [{"name": "Offline 0"}, {"name": "Offline 1"}]
    s.attach()
    s.find('[data-testid="take-done"]')
    shot(driver, "appium-offline-sent")


def test_a_form_that_others_changed_is_completed_again(driver, server, form_of, network):
    form = form_of("Mobile check")
    s = open_form(driver, form)
    s.wait(lambda: server.log(form))
    network(False)
    s.type("name", "Ann")
    s.press("Complete")
    s.find('[data-testid="take-saved"]')
    server.answer_as_someone_else(form, "other", "meanwhile")
    network(True)
    s.find('[data-testid="take-review"]')
    shot(driver, "appium-offline-review")
    assert not server.call("GET", f"/api/forms/{form['id']}")["submittedAt"]
    s.attach()
    s.press("Complete")
    s.find('[data-testid="take-done"]')
    assert completed(server, form)["answers"] == {"name": "Ann", "other": "meanwhile"}


def test_answers_to_a_submitted_form_can_be_read_and_deleted(driver, server, form_of, network):
    # Forms that earlier tests deleted would fill the page.
    driver.execute_script("mobile: shell", {"command": "pm", "args": ["clear", PACKAGE]})
    driver.activate_app(PACKAGE)
    form = form_of("Mobile check")
    s = open_form(driver, form)
    s.wait(lambda: server.log(form))
    network(False)
    s.type("name", "Too late")
    s.press("Complete")
    s.find('[data-testid="take-saved"]')
    driver.back()
    path = f"/api/tenants/{form['tenantId']}/forms/by-token/{form['shareToken']}/submit"
    server.call("PATCH", path, {"answers": {"name": "First"}, "metrics": {}})
    network(True)
    screen = Screen(driver, WEB).tab("Open link")
    s.wait(lambda: screen.shows("needs attention") or screen.shows("need attention"), seconds=30)
    screen.tap(lambda: driver.find_elements("xpath", '//*[contains(@text, "attention")]'))
    screen.text("Someone else submitted this form.").click()
    screen.text("Too late")
    shot(driver, "appium-could-not-send")
    screen.button("Delete these answers")
    screen.tap(lambda: driver.find_elements("xpath", '//android.widget.Button[translate(@text, "delt", "DELT")="DELETE"]'))
    s.wait(lambda: not screen.shows("Someone else submitted this form."))
    assert server.call("GET", f"/api/forms/{form['id']}")["answers"] == {"name": "First"}
