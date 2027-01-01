"""The server as the tests see it: the owner of the seeded types (Mobile/scripts/seed.sh)."""

import json
import time
import urllib.error
import urllib.request
from datetime import UTC, datetime
from http.cookiejar import CookieJar
from typing import Any

EMAIL = "mobile-check@example.com"
PASSWORD = "mobile check password"


class Server:
    def __init__(self, origin: str, email: str = EMAIL, password: str = PASSWORD) -> None:
        self.origin = origin
        self._http = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(CookieJar()))
        self.call("POST", "/api/auth/login?useCookies=true", {"email": email, "password": password})
        self.call("POST", "/api/auth/token")

    def call(self, method: str, path: str, body: Any = None, renew: bool = True, tries: int = 30) -> Any:
        data = None if body is None else json.dumps(body).encode()
        request = urllib.request.Request(self.origin + path, data, {"Content-Type": "application/json", "x-test": "1"}, method=method)
        try:
            with self._http.open(request, timeout=60) as response:
                text = response.read()
        except urllib.error.HTTPError as e:
            # A new organisation's database is not ready yet.
            if e.code == 503 and tries > 1:
                time.sleep(1)
                return self.call(method, path, body, renew, tries - 1)
            # The access token lasts 5 minutes.
            if e.code == 401 and renew:
                self.call("POST", "/api/auth/token", renew=False)
                return self.call(method, path, body, renew=False)
            raise
        return json.loads(text) if text else None

    def deploy(self, type_title: str) -> dict:
        """A new form of the newest type with this title."""
        types = self.call("GET", f"/api/form-types?search={type_title.replace(' ', '%20')}&pageSize=100")["items"]
        newest = max((t for t in types if t["title"] == type_title), key=lambda t: t["createdAt"])
        return self.form_of(newest["id"])

    def form_of(self, type_id: str) -> dict:
        return self.call("POST", "/api/forms", {"formTypeId": type_id, "name": f"Appium {datetime.now(UTC):%H%M%S%f}"})

    def battery(self) -> dict:
        """A battery of the two seeded forms. The caller deletes it."""
        kinds = self.call("GET", "/api/battery-types?search=Mobile%20check&pageSize=100")["items"]
        kind = next(k for k in kinds if k["title"] == "Mobile check battery")
        return self.call("POST", "/api/batteries", {"batteryTypeId": kind["id"], "name": f"Appium {datetime.now(UTC):%H%M%S%f}"})

    def private_type(self) -> dict:
        """A form type that only the users of its organisation see. The caller deletes it."""
        survey = {"pages": [{"name": "p1", "elements": [{"type": "text", "name": "name", "title": "Your name"}]}]}
        return self.call("POST", "/api/form-types", {"title": "Appium private", "formJson": survey, "isPublic": False})

    def log(self, form: dict) -> list[dict]:
        return self.call("GET", f"/api/forms/{form['id']}/commands")

    def answer_as_someone_else(self, form: dict, name: str, value: str) -> None:
        """Another person with the same share link. A 409 means the app stored that seq first."""
        path = f"/api/tenants/{form['tenantId']}/forms/by-token/{form['shareToken']}/commands"
        for _ in range(5):
            command = {
                "seq": self.log(form)[-1]["seq"] + 1,
                "command": "ChangeAnswer",
                "at": datetime.now(UTC).isoformat(),
                "payload": {"name": name, "value": value, "title": name},
            }
            try:
                self.call("POST", path, {"commands": [command]})
                return
            except urllib.error.HTTPError as e:
                if e.code != 409:
                    raise
        raise AssertionError("409 five times")


def fold(commands: list[dict]) -> dict:
    """The answers a log ends in. Only for a log without jumps; the real fold is respondent-commands.ts."""
    assert not any(c["command"] == "JumpTo" for c in commands)
    data = dict(commands[0]["payload"]["data"])
    for payload in (c["payload"] for c in commands if c["command"] == "ChangeAnswer"):
        if payload.get("value") in (None, "", [], {}):
            data.pop(payload["name"], None)
        else:
            data[payload["name"]] = payload["value"]
    return data
