"""A survey on screen, answered through the web view as a person would."""

import time
from collections.abc import Callable

from appium import webdriver
from selenium.common.exceptions import StaleElementReferenceException, TimeoutException, NoSuchWindowException, WebDriverException
from selenium.webdriver.common.actions.action_builder import ActionBuilder
from selenium.webdriver.common.actions.pointer_input import PointerInput
from selenium.webdriver.common.by import By
from selenium.webdriver.common.keys import Keys
from selenium.webdriver.remote.webelement import WebElement
from selenium.webdriver.support.ui import WebDriverWait

NATIVE = "NATIVE_APP"


class Survey:
    def __init__(self, driver: webdriver.Remote, web: str) -> None:
        self.driver, self.web = driver, web

    def wait(self, condition, seconds: float = 20):
        return WebDriverWait(self.driver, seconds, 0.2).until(lambda _: condition())

    def attach(self) -> "Survey":
        """To the web view that is on screen now."""
        self.driver.switch_to.context(NATIVE)
        self.wait(lambda: self.web in self.driver.contexts)
        self.wait(self._enter_web)
        # A form left a moment ago can still have its page open while it sends its last events.
        self.wait(self._visible_window)
        return self

    def _enter_web(self) -> bool:
        """The web view exists before its page does, and chromedriver cannot connect without a page."""
        try:
            self.driver.switch_to.context(self.web)
        except WebDriverException as e:
            print(f"No page in the web view yet: {(e.msg or '').splitlines()[:1]}")
            return False
        return True

    def _visible_window(self) -> bool:
        for handle in self.driver.window_handles:
            try:
                self.driver.switch_to.window(handle)
                if self.js("return document.visibilityState === 'visible' && !!document.querySelector('app-embed')"):
                    return True
            except NoSuchWindowException:
                # It closed since the list was made.
                continue
        return False

    def js(self, script: str, *args):
        return self.driver.execute_script(script, *args)

    def first(self, find: Callable[[], list], index: int = 0) -> WebElement:
        """Waits until `find` gives an element at this position."""
        return self.wait(lambda: found[index] if len(found := find()) > index else None)

    def find(self, css: str) -> WebElement:
        return self.first(lambda: self.driver.find_elements(By.CSS_SELECTOR, css))

    def question(self, name: str) -> WebElement:
        return self.find(f'[data-name="{name}"]')

    def within(self, name: str, css: str, index: int = 0) -> WebElement:
        return self.first(lambda: self.question(name).find_elements(By.CSS_SELECTOR, css), index)

    def click(self, element: WebElement) -> None:
        self.js("arguments[0].scrollIntoView({block: 'center'})", element)
        element.click()

    def type(self, name: str, text: str, css: str = "input, textarea", index: int = 0) -> None:
        field = self.within(name, css, index)
        self.click(field)
        field.send_keys(text + Keys.TAB)

    def set(self, name: str, value: str, css: str = "input", index: int = 0) -> None:
        """For date, time, colour and range fields, whose picker is Android's and not in the page."""
        field = self.within(name, css, index)
        self.js(
            """const [field, value] = arguments
            field.focus()
            Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set.call(field, value)
            for (const type of ['input', 'change']) field.dispatchEvent(new Event(type, { bubbles: true }))
            field.blur()""",
            field,
            value,
        )

    def choose(self, name: str, *texts: str) -> None:
        for text in texts:
            label = f'.//label[normalize-space(.)="{text}"]'
            self.click(self.first(lambda path=label: self.question(name).find_elements(By.XPATH, path)))

    def switch(self, name: str, text: str = "Yes") -> None:
        labels = lambda: self.question(name).find_elements(By.CSS_SELECTOR, ".sd-boolean__label")
        self.click(self.first(lambda: [label for label in labels() if label.text.strip() == text]))

    def rate(self, name: str, item: int) -> None:
        """Taps the item at this position, counted from 0. A long scale is a dropdown on a phone."""
        if dropdowns := self.question(name).find_elements(By.CSS_SELECTOR, ".sd-dropdown"):
            self.click(dropdowns[0])
            self.first(self._list_items, item).click()
            self.wait(self._closed)
        else:
            self.click(self.within(name, "label", item))

    def pick(self, name: str, *texts: str, css: str = ".sd-dropdown, .sd-tagbox", index: int = 0) -> None:
        """From the list that a dropdown or tag box opens over the page."""
        self.click(self.within(name, css, index))
        for text in texts:
            self.first(lambda wanted=text: [i for i in self._list_items() if i.text.strip() == wanted]).click()
        self.wait(self._closed)

    def _list_items(self) -> list[WebElement]:
        # Every dropdown keeps its closed list in the page.
        return self.js("return [...document.querySelectorAll('.sv-popup .sv-list__item')].filter(i => i.offsetParent)")

    def _closed(self) -> bool:
        """A tag box stays open after a choice, until OK, its last button."""
        return self.js(
            """const open = [...document.querySelectorAll('.sv-popup__container')].filter(p => p.offsetParent)
            for (const popup of open) [...popup.querySelectorAll('.sv-popup__body-footer button')].at(-1)?.click()
            return open.length === 0"""
        )

    def page_title(self) -> str:
        return self.find(".sd-page__title").text.strip()

    def next(self, title: str) -> None:
        self.press("Next")
        try:
            self.wait(lambda: self.page_title() == title)
        except TimeoutException:
            errors = [e.text for e in self.driver.find_elements(By.CSS_SELECTOR, ".sd-question__erbox")]
            raise AssertionError(f"still on {self.page_title()!r}, not {title!r}; errors: {errors}") from None

    def go_to(self, title: str) -> None:
        """Past pages without an answer."""
        while (page := self.page_title()) != title:
            self.press("Next")
            self.wait(lambda: self.page_title() != page)

    def press(self, button: str) -> None:
        """Complete, Next and Previous of the survey."""
        self.click(self.find(f'input[type="button"][value="{button}"]'))

    def open_history(self) -> None:
        buttons = lambda: self.driver.find_elements(By.CSS_SELECTOR, "button")
        self.click(self.wait(lambda: next((b for b in buttons() if b.text.startswith("History")), None)))

    def top(self) -> tuple[float, float, float]:
        """Where the page is on the screen, and the pixels of one CSS pixel."""
        self.driver.switch_to.context(NATIVE)
        view = self.driver.find_element(By.CLASS_NAME, "android.webkit.WebView").rect
        self.driver.switch_to.context(self.web)
        return view["x"], view["y"], self.js("return devicePixelRatio")

    def on_screen(self, element: WebElement, scroll: bool) -> tuple[int, int, int, int]:
        """Left, top, width and height in screen pixels, for a real touch."""
        if scroll:
            self.js("arguments[0].scrollIntoView({block: 'center'})", element)
        time.sleep(0.5)
        box = self.js("const b = arguments[0].getBoundingClientRect(); return [b.x, b.y, b.width, b.height]", element)
        x, y, ratio = self.top()
        return round(x + box[0] * ratio), round(y + box[1] * ratio), round(box[2] * ratio), round(box[3] * ratio)

    def native(self, action):
        """Runs `action` on the native screen, for Android's own pickers. After a failure it stays
        there: behind another app the page is paused, and a command to it would hang."""
        self.driver.switch_to.context(NATIVE)
        result = action(self.driver)
        self.driver.switch_to.context(self.web)
        return result

    def tap_native(self, text: str) -> None:
        self.native(lambda _: self.tap_text(text))

    def tap_text(self, text: str, skip: int = 0) -> None:
        """On the native screen: the element with this text, after `skip` others."""
        self.tap(lambda: self.driver.find_elements(By.XPATH, f'//*[@text="{text}"]')[skip:])

    def tap(self, find: Callable[[], list]) -> None:
        """The first element `find` gives. A screen drawn again meanwhile replaces it, and then
        nothing was tapped, so it is looked up again."""

        def tapped() -> bool:
            found = find()
            try:
                return bool(found) and found[0].click() is None
            except StaleElementReferenceException:
                return False

        self.wait(tapped)

    def touch(self, element: WebElement, path: list[tuple[float, float]], hold: float = 0.05, scroll: bool = True) -> None:
        """A finger along `path`, in fractions of the width and height of the element."""
        x, y, width, height = self.on_screen(element, scroll)
        finger = PointerInput("touch", "finger")
        actions = ActionBuilder(self.driver, mouse=finger, duration=60)
        points = [(round(x + fx * width), round(y + fy * height)) for fx, fy in path]
        actions.pointer_action.move_to_location(*points[0]).pointer_down().pause(hold)
        for point in points[1:]:
            actions.pointer_action.move_to_location(*point)
        actions.pointer_action.pause(0.1).pointer_up()
        self.native(lambda _: actions.perform())
