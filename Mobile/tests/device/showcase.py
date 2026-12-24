"""An answer to every question of the Feature Showcase (Docs/SurveyJS), page by page."""

from survey import Survey

# One transparent pixel; the question takes at most 40 KB.
PNG = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="
FILE = "inform-test.png"


def text_inputs(s: Survey) -> None:
    s.type("text_plain", "Hello")
    s.type("text_number", "42")
    s.type("text_email", "ada@example.com")
    s.set("text_datetime_local", "2026-12-24T10:30")
    s.set("text_time", "10:30")
    s.type("text_tel", "0400000000")
    s.type("text_url", "https://example.com")
    s.type("text_password", "secret")
    s.set("text_range", "70")
    s.set("text_color", "#20b2aa")
    s.set("text_month", "2026-12")
    s.type("text_datalist", "Other")


def masks(s: Survey) -> None:
    s.type("mask_phone", "0412345678")
    s.type("mask_currency", "1250")
    s.type("mask_date", "24122026")
    s.type("valid_postcode", "3000")
    s.type("valid_username", "ada42")
    s.set("stay_start", "2026-12-24")
    s.set("stay_end", "2026-12-26")
    s.choose("valid_count", "Red", "Blue")


def long_text(s: Survey) -> None:
    s.type("comment_basic", "A longer text")
    s.type("comment_limited", "Short")
    s.type("multipletext_name", "Ada")
    s.type("multipletext_name", "Lovelace", index=1)


def single_choice(s: Survey) -> None:
    s.choose("radio_yes_no", "Yes")
    s.choose("radio_custom", "Option B")
    s.pick("dropdown_basic", "Australia")
    s.pick("dropdown_region", "Victoria")
    s.switch("boolean_basic")
    s.click(s.within("imagepicker_basic", ".sd-imagepicker__item label"))


def multi_choice(s: Survey) -> None:
    s.choose("checkbox_symptoms", "Fatigue", "Insomnia")
    s.pick("tagbox_goals", "Improve sleep", "Manage pain")
    s.choose("top_goal", "Manage pain")
    s.choose("checkbox_limits", "Morning")
    # A long press picks an item up; two rows down is two heights of an item.
    s.touch(s.within("ranking_priorities", ".sv-ranking-item"), [(0.5, 0.5), (0.5, 1.5), (0.5, 2.6)], hold=1)
    s.click(s.within("imagepicker_multi", ".sd-imagepicker__item label"))
    s.click(s.within("imagepicker_multi", ".sd-imagepicker__item label", 1))


def ratings(s: Survey) -> None:
    for name in ("rating_numeric", "rating_stars", "rating_smileys", "rating_labels"):
        s.rate(name, 3)
    s.touch(s.within("slider_pain", ".sd-slider-container__slider"), [(0.5, 0.5)])
    s.touch(s.within("slider_range", ".sd-slider-container__slider"), [(0.2, 0.5)])


def matrices(s: Survey) -> None:
    for row in range(4):
        s.click(s.within("matrix_wellbeing", "tbody label", row * 5 + 3))
    s.pick("matrixdropdown_goals", "High")
    s.type("matrixdropdown_goals", "40", "input[type=number]")
    s.type("matrixdynamic_medications", "Aspirin", "input[type=text]")
    s.type("matrix_budget", "3", "input[type=number]")


def panels(s: Survey) -> None:
    s.type("ec_name", "Grace")
    s.type("ec_relationship", "Friend")
    s.type("ec_phone", "0400000001")
    s.set("appt_date", "2026-12-28")
    s.type("appt_provider", "Dr Hopper")
    s.type("appt_notes", "Bring the results")


def conditional(s: Survey) -> None:
    s.switch("has_chronic_condition")
    s.choose("chronic_conditions", "Hypertension")
    s.choose("smoke_status", "Yes")
    s.type("cigarettes_per_day", "5")


def advanced(s: Survey) -> None:
    s.switch("has_consent")
    s.set("contact_time", "14:00")
    s.pick("contact_method", "Phone")
    s.choose("plan", "Standard")
    s.type("home_address", "1 Test St")
    s.switch("same_address")
    s.rate("urgency", 4)
    s.type("shared_note_a", "Shared")


def quiz(s: Survey) -> None:
    s.choose("quiz_heart", "4")
    s.pick("quiz_vitamin", "Vitamin D")
    s.choose("quiz_organs", "Liver", "Kidney")


def metrics(s: Survey) -> None:
    s.set("birth_date", "1990-05-01")
    s.type("height_cm", "180")
    s.type("weight_kg", "100")
    s.wait(lambda: "30.9 (Above usual range)" in s.question("bmi_live").text)


def display(s: Survey) -> None:
    s.rate("rating_for_expression", 8)


def files(s: Survey) -> None:
    s.click(s.within("file_upload", "label.sd-file__choose-btn"))
    s.tap_native(FILE)
    s.wait(lambda: FILE in s.question("file_upload").text)
    s.touch(s.within("signature", "canvas"), [(0.1, 0.5), (0.3, 0.2), (0.5, 0.8), (0.7, 0.2), (0.9, 0.6)])


PAGES = [
    ("Text & Number Inputs", text_inputs),
    ("Masks & Validation", masks),
    ("Long Text & Multi-Text", long_text),
    ("Single-Choice Questions", single_choice),
    ("Multi-Choice Questions", multi_choice),
    ("Rating & Scale Questions", ratings),
    ("Matrix / Grid Questions", matrices),
    ("Panels (Grouping & Repeating)", panels),
    ("Conditional Logic", conditional),
    ("Advanced Logic", advanced),
    ("Bonus Quiz", quiz),
    ("Metrics & Scores", metrics),
    ("Display & Calculated Elements", display),
    ("File & Signature", files),
    ("Summary", lambda s: None),
]
