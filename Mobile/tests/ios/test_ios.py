"""What can differ from Android: the HTTP stack, the live stream, cookies and keychain, links, the
file picker, and how every screen looks. The rest of the app is the same code, tested on Android."""

import time

import pytest
from phone import BUNDLE, BUTTON, FIELD, SECRET
from server import EMAIL, PASSWORD, fold


def submitted(phone, server, form) -> dict:
    """The stored form, once the submit has reached the server."""
    return phone.wait(lambda: (f := server.call("GET", f"/api/forms/{form['id']}"))["submittedAt"] and f)


def test_both_apis_and_the_live_stream_answer(phone):
    phone.tab("Server").button("Check connection")
    phone.wait(lambda: len(phone.all('label == "ok"')) == 2, what="Not two times ok")
    phone.button("Check live updates")
    phone.text("Live updates: seq")


def test_list_open_live_update_submit(phone, server, form_of):
    form = form_of("Mobile check")
    phone.restart()
    phone.tap(f'label CONTAINS "{form["name"]}"')
    phone.form_shown()
    phone.question("Your name")
    phone.wait(lambda: server.log(form), what="StartForm is not stored")
    server.answer_as_someone_else(form, "name", "Live")
    stored = time.monotonic()
    phone.wait(lambda: phone.question("Your name").get_attribute("value") == "Live", what="No live answer")
    seconds = time.monotonic() - stored
    print(f"live update: {seconds * 1000:.0f} ms from stored to shown")
    # The page also loads every 30 s, so a broken stream would only look slow.
    assert seconds < 10
    field = phone.question("Your name")
    field.click()
    field.clear()
    field.send_keys("Ann\n")
    phone.shot("ios-survey-answered")
    phone.button("Complete")
    saved = submitted(phone, server, form)
    assert saved["answers"]["name"] == "Ann"
    assert fold(server.log(form)) == saved["answers"]


@pytest.mark.parametrize("running", [True, False], ids=["running", "closed"])
def test_a_link_opens_the_form(phone, server, form_of, running):
    form = form_of("Mobile check")
    if not running:
        phone.driver.terminate_app(BUNDLE)
    phone.open_link(form)
    phone.question("Your name")
    phone.wait(lambda: server.log(form), what="The form did not start")


def test_a_form_completed_offline_is_sent_later(phone, server, form_of, network):
    """The store with its key in the keychain, a start without the server, and the outbox."""
    form = form_of("Mobile check")
    phone.restart()
    phone.text("Up to date, ", seconds=60)
    network(False)
    phone.restart()
    phone.text("These forms were saved on this phone", seconds=60)
    phone.tap(f'label CONTAINS "{form["name"]}"')
    phone.form_shown()
    phone.question("Your name").send_keys("Offline\n")
    phone.button("Complete")
    phone.text("It will be sent when you are online.", seconds=60)
    phone.text("1 form waiting")
    phone.shot("ios-offline-saved")
    # Only the encrypted file is left of it.
    phone.restart()
    phone.text("Waiting to send", seconds=60)
    phone.shot("ios-offline-list")
    assert not server.call("GET", f"/api/forms/{form['id']}")["submittedAt"]
    network(True)
    saved = submitted(phone, server, form)
    assert saved["answers"] == {"name": "Offline"}
    assert fold(server.log(form)) == saved["answers"]


def sign_in(phone) -> None:
    phone.tab("Account")
    phone.wait(lambda: phone.shows("You are not signed in") or phone.shows(EMAIL))
    if phone.shows(EMAIL):
        return
    phone.button("Sign in")
    phone.text("Forgot password?")
    phone.find(f'type == "{FIELD}"').send_keys(EMAIL)
    phone.find(f'type == "{SECRET}"').send_keys(PASSWORD + "\n")
    phone.button("Sign in")
    phone.text(EMAIL)


def sign_out(phone) -> None:
    phone.tab("Account")
    out = f'type == "{BUTTON}" AND label == "Sign out"'
    phone.text(EMAIL)
    phone.scroll_to(out)
    phone.tap(out)
    phone.text("You are not signed in")


def start_signed_out(phone) -> None:
    """A test that failed can leave its session in the keychain."""
    phone.tab("Account")
    phone.wait(lambda: phone.shows("You are not signed in") or phone.shows(EMAIL))
    if phone.shows(EMAIL):
        sign_out(phone)


def test_signed_in_after_a_restart_until_signed_out(phone):
    """The cookies are in the keychain, and the app's HTTP stack sends them again."""
    sign_in(phone)
    phone.restart()
    phone.tab("Account").text(EMAIL)
    phone.tab("Forms").chosen("Your organisation")
    sign_out(phone)
    phone.restart()
    phone.tab("Account").text("You are not signed in")


def test_a_photo_answers_a_file_question(phone, server, file_form):
    phone.open_link(file_form)
    phone.tap('label CONTAINS "Select File" OR label CONTAINS "Choose File"')
    phone.button("Photo Library")
    # A new simulator has sample photos.
    phone.tap('type == "XCUIElementTypeImage" AND (name BEGINSWITH "PXGGridLayout" OR label BEGINSWITH "Photo")')
    phone.button("Done")
    phone.text("History (1)")
    phone.shot("ios-file")
    phone.button("Complete")
    saved = submitted(phone, server, file_form)
    photo = saved["answers"]["photo"][0]
    print(f"photo: {len(photo['content']) / 1e6:.1f} MB as text")
    assert photo["type"].startswith("image/")
    assert photo["content"].startswith("data:image/")
    # The server took the photo as a change too, not only with the submit.
    assert fold(server.log(file_form)) == saved["answers"]


@pytest.mark.parametrize("style", ["light", "dark"])
def test_every_screen(phone, form_of, style):
    """Pictures for people, and no button without a name."""
    unnamed: list[str] = []

    def look(name: str) -> None:
        # Past the animation that brought the screen.
        time.sleep(1)
        phone.shot(f"ios-{style}-{name}")
        unnamed.extend(f"{name}: {b.rect}" for b in phone.all(f'type == "{BUTTON}" AND accessible == 1') if not (b.get_attribute("label") or "").strip())

    form = form_of("Mobile check showcase")
    start_signed_out(phone)
    phone.appearance(style)
    try:
        phone.restart()
        phone.text(form["name"])
        look("forms")
        phone.tab("Batteries").text("open the link you were sent")
        look("batteries")
        phone.tab("Open link").text("Paste the link")
        look("open-link")
        phone.tab("Server").text("Check connection")
        look("server")
        phone.tab("Account").text("You are not signed in")
        look("signed-out")
        phone.button("Create an account")
        phone.find(f'type == "{SECRET}"')
        look("register")
        phone.back()
        phone.button("Sign in")
        phone.text("Forgot password?")
        look("sign-in")
        phone.button("Forgot password?")
        phone.text("Send code")
        look("forgot-password")
        phone.restart()
        sign_in(phone)
        look("account")
        phone.tab("Forms").chosen("Your organisation")
        look("own-forms")
        # iOS reads the title and the status as one button: "Forms, Up to date, 06:20".
        phone.tap(f'type == "{BUTTON}" AND label BEGINSWITH "Forms, "')
        phone.text("Forms on this phone")
        look("sync")
        phone.back()
        phone.open_link(form)
        look("survey")
        phone.restart()
        sign_out(phone)
    finally:
        phone.appearance("light")
    assert not unnamed, "\n".join(unnamed)
