"""The app as a person uses it: Android's touch, keyboard and file picker, and the web view."""

import json
import statistics
import time

import pytest
from appium.webdriver.common.appiumby import AppiumBy
from conftest import PACKAGE, PICKER, SHOTS, WEB
from selenium.webdriver.common.by import By
from server import fold
from showcase import FILE, PAGES, PNG
from survey import NATIVE, Survey


@pytest.fixture(autouse=True)
def picture_of_failure(driver, request):
    failed = request.session.testsfailed
    yield
    if request.session.testsfailed > failed:
        shot(driver, f"appium-{request.node.name}-failed")


@pytest.fixture
def picture(driver):
    """A picture in Downloads. Android's picker lists it only after a scan, which a push does not do."""
    path = f"/sdcard/Download/{FILE}"
    driver.push_file(path, PNG)
    scan = ["call", "--uri", "content://media", "--method", "scan_file", "--arg", path]
    driver.execute_script("mobile: shell", {"command": "content", "args": scan})
    yield path
    driver.execute_script("mobile: deleteFile", {"remotePath": path})


def shot(driver, name: str) -> None:
    driver.switch_to.context(NATIVE)
    SHOTS.mkdir(parents=True, exist_ok=True)
    driver.get_screenshot_as_file(str(SHOTS / f"{name}.png"))


def open_form(driver, form) -> Survey:
    url = f"formbuilder://o/{form['tenantId']}/take/{form['shareToken']}"
    driver.execute_script("mobile: deepLink", {"url": url, "package": PACKAGE})
    survey = Survey(driver, WEB).attach()
    survey.find(".sd-page")
    return survey


def submitted(s: Survey, server, form) -> dict:
    """The stored form, once the submit has reached the server."""
    return s.wait(lambda: (f := server.call("GET", f"/api/forms/{form['id']}"))["submittedAt"] and f)


def test_list_open_answer_submit(driver, server, form_of):
    form = form_of("Mobile check")
    s = Survey(driver, WEB)
    driver.switch_to.context(NATIVE)
    s.wait(lambda: driver.find_elements(AppiumBy.ACCESSIBILITY_ID, "Forms"))[0].click()
    search = s.wait(lambda: driver.find_elements(By.CLASS_NAME, "android.widget.AutoCompleteTextView"))[0]
    search.send_keys(form["name"])
    s.tap_text(form["name"], skip=1)
    s.attach()
    s.type("name", "Ann")
    s.press("Complete")
    saved = submitted(s, server, form)
    assert saved["answers"]["name"] == "Ann"
    assert fold(server.log(form)) == saved["answers"]


def test_showcase(driver, server, form_of, picture):
    form = form_of("Mobile check showcase")
    s = open_form(driver, form)
    for n, (title, answer) in enumerate(PAGES):
        if n:
            s.next(title)
        assert s.page_title() == title
        started = time.monotonic()
        answer(s)
        print(f"{title}: {time.monotonic() - started:.1f} s")
    s.press("Complete")
    saved = submitted(s, server, form)
    answers = saved["answers"]
    print(json.dumps({k: str(v)[:60] for k, v in answers.items()}))
    assert answers["file_upload"][0]["name"] == FILE
    assert answers["signature"].startswith("data:image/")
    assert fold(server.log(form)) == saved["answers"]


def test_bridge_refuses_an_owner_endpoint(driver, form_of):
    s = open_form(driver, form_of("Mobile check"))
    ask = """const [url, done] = arguments
        const id = 1_000_000 + Math.floor(Math.random() * 1e6)
        window.addEventListener('HybridWebViewMessageReceived', (e) => {
          const answer = JSON.parse(e.detail.message)
          if (answer.type === 'http' && answer.id === id) done(answer)
        })
        window.HybridWebView.SendRawMessage(JSON.stringify({ type: 'http', id, method: 'GET', url }))"""
    for path in ("/api/forms", "/api/auth/tenant", "/api/public/forms"):
        answer = driver.execute_async_script(ask, path)
        assert answer["status"] == 403, path
        assert json.loads(answer["body"])["detail"] == "The app does not pass this request."
    assert s.js("return document.cookie") == ""


def test_keyboard_does_not_cover_the_field(driver, form_of):
    s = open_form(driver, form_of("Mobile check showcase"))
    field = s.within("text_datalist", "input")
    full = s.js("return innerHeight")
    # Low on the screen, where the keyboard comes.
    s.js("arguments[0].scrollIntoView({block: 'end'})", field)
    s.touch(field, [(0.3, 0.5)], scroll=False)
    s.wait(lambda: s.js("return innerHeight") < full - 100)
    box = s.wait(
        lambda: (
            (b := s.js("const b = arguments[0].getBoundingClientRect(); return [b.top, b.bottom, innerHeight]", field))
            and 0 <= b[0]
            and b[1] <= b[2]
            and b
        )
    )
    print("field", box, "of", full)
    shot(driver, "appium-keyboard")
    driver.hide_keyboard()


def test_link_while_the_file_picker_is_open(driver, form_of):
    s = open_form(driver, form_of("Mobile check showcase"))
    s.go_to("File & Signature")
    choose = lambda: s.click(s.within("file_upload", "label.sd-file__choose-btn"))
    choose()
    driver.switch_to.context(NATIVE)
    s.wait(lambda: driver.current_package == PICKER)
    # Leaving without a file must not block the button.
    driver.back()
    s.wait(lambda: driver.current_package == PACKAGE)
    s.attach()
    choose()
    driver.switch_to.context(NATIVE)
    s.wait(lambda: driver.current_package == PICKER)
    s = open_form(driver, form_of("Mobile check"))
    assert s.question("name")


def test_list_of_one_organisation(driver, server, form_of):
    form = form_of("Mobile check")
    s = Survey(driver, WEB)
    driver.switch_to.context(NATIVE)
    driver.execute_script("mobile: deepLink", {"url": f"formbuilder://o/{form['tenantId']}/forms", "package": PACKAGE})
    s.wait(lambda: driver.find_elements(By.XPATH, f'//*[@text="The public forms of organisation {form["tenantId"]}."]'))
    s.wait(lambda: driver.find_elements(By.XPATH, f'//*[@text="{form["name"]}"]'))
    shot(driver, "appium-organisation-forms")
    s.tap_text("See the public batteries")
    s.wait(lambda: driver.find_elements(By.XPATH, f'//*[@text="The public batteries of organisation {form["tenantId"]}."]'))
    shot(driver, "appium-organisation-batteries")


def test_live_updates_arrive_within_a_second(driver, server, form_of):
    form = form_of("Mobile check")
    s = open_form(driver, form)
    field = s.within("name", "input")
    s.wait(lambda: server.log(form))
    times = []
    # More than 20: an event across the 1 KB buffer of the stream's reader once came 15 s late.
    for n in range(40):
        server.answer_as_someone_else(form, "name", f"Live {n}")
        stored = time.monotonic()
        while s.js("return arguments[0].value", field) != f"Live {n}":
            assert time.monotonic() - stored < 10, f"answer {n} is not on screen"
        times.append(time.monotonic() - stored)
    p95 = statistics.quantiles(times, n=20)[-1]
    print(f"live updates: p50 {statistics.median(times) * 1000:.0f} ms, p95 {p95 * 1000:.0f} ms, from stored to shown")
    assert p95 < 1


def test_jump_back(driver, server, form_of):
    form = form_of("Mobile check")
    s = open_form(driver, form)
    changes = lambda: [c["payload"]["value"] for c in server.log(form) if c["command"] == "ChangeAnswer"]
    s.type("name", "Ann")
    s.wait(lambda: changes() == ["Ann"])
    s.type("name", "ie")
    s.wait(lambda: changes() == ["Ann", "Annie"])
    s.click(
        s.wait(lambda: next((b for b in driver.find_elements(By.CSS_SELECTOR, "button") if b.text.startswith("History")), None))
    )
    rows = lambda: [r for r in driver.find_elements(By.CSS_SELECTOR, '[data-testid="history-row"]') if "Ann" in r.text]
    s.wait(lambda: len(rows()) == 2)
    s.click(rows()[1])
    s.wait(lambda: s.js("return arguments[0].value", s.within("name", "input")) == "Ann")
    s.find('[data-testid="history-viewing"]')
    shot(driver, "appium-jump-back")
    s.attach()
    s.type("name", "a")
    s.wait(lambda: changes() == ["Ann", "Annie", "Anna"])
    assert [c["command"] for c in server.log(form)].count("JumpTo") == 1
    s.press("Complete")
    assert submitted(s, server, form)["answers"]["name"] == "Anna"
