"""The app's own screens, driven as a person would."""

import time

from appium.webdriver.common.appiumby import AppiumBy
from selenium.webdriver.common.by import By
from survey import NATIVE, Survey


class Screen(Survey):
    """The app's own screens."""

    def tab(self, name: str) -> "Screen":
        self.driver.switch_to.context(NATIVE)
        self.tap(lambda: self.driver.find_elements(AppiumBy.ACCESSIBILITY_ID, name))
        return self

    def text(self, text: str):
        return self.first(lambda: self.driver.find_elements(By.XPATH, f'//*[contains(@text, "{text}")]'))

    def shows(self, text: str) -> bool:
        return bool(self.driver.find_elements(By.XPATH, f'//*[contains(@text, "{text}")]'))

    def button(self, text: str) -> None:
        self.tap(lambda: self.driver.find_elements(By.XPATH, f'//android.widget.Button[@text="{text}"]'))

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
        self.tap_below("Sign out")
        self.text("You are not signed in")

    def tap_below(self, text: str) -> None:
        """A button that can be below the fold on a small screen, or with large text."""
        self.driver.execute_script(
            "mobile: scroll", {"strategy": "-android uiautomator", "selector": f'new UiSelector().text("{text}")'}
        )
        # That scroll stops at the first edge of the button. A tap on the edge hits what lies over it.
        for _ in range(5):
            page = self.driver.find_element(By.CLASS_NAME, "android.widget.ScrollView")
            area, button = page.rect, self.text(text).rect
            if button["y"] + button["height"] < area["y"] + area["height"] - 2:
                break
            self.driver.execute_script("mobile: scrollGesture", {"elementId": page.id, "direction": "down", "percent": 0.25})
        # A tap while the page still scrolls only stops it.
        self.wait(lambda: self._place(text) == self._place(text))
        self.button(text)

    def _place(self, text: str) -> dict:
        place = self.text(text).location
        time.sleep(0.3)
        return place
