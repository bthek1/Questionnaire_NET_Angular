---
description: "Add a screen to the MAUI mobile app: view model, page, navigation and tests"
argument-hint: "What the screen shows, e.g. the answers of a submitted form"
agent: "agent"
---

Add a screen to the mobile app: **$args**

Rules are in [maui.instructions.md](../instructions/maui.instructions.md), the parts of the app in [Docs/mobile.md](../../Docs/mobile.md). The app signs people in and completes forms and batteries. Stop if the screen creates, edits or deletes something: the web app owns that.

## Steps

1. **Endpoint**: if the app does not call it yet, add its path to `Mobile/scripts/api.sh` and run that script.

2. **View model** in `Mobile/src/FormBuilder.Mobile.Core/<area>/`, with its xUnit tests in `Mobile/tests/FormBuilder.Mobile.Tests/`:
   - A list derives from `ListViewModel`, a screen with fields from `AccountForm`. Another one follows [BatteryViewModel.cs](../../Mobile/src/FormBuilder.Mobile.Core/Batteries/BatteryViewModel.cs).
   - Reach the API with `connections.Saved(settings, build)`. Use the same texts as the page of the web app.
   - Test loading, the loaded state, "not found", no connection, and each command with `FakeHandler`.

3. **Page** in `Mobile/src/FormBuilder.Mobile/Pages/`: `x:DataType`, the view model in the constructor, an `AutomationId` on each control, `ErrorLabel` for errors, `ListRow` for rows, the style `Body` around fields, and headings with `SubHeadline`. No logic in the code-behind.

4. **Register and navigate**: the page and its view model in `MauiProgram.cs`, its route in `AppShell.xaml.cs`, and a method in `INavigator` and `ShellNavigator`.

5. **Tests on a device**:
   - Add a `look(...)` to the tours of [tests/device/test_accessibility.py](../../Mobile/tests/device/test_accessibility.py) and [tests/ios/test_ios.py](../../Mobile/tests/ios/test_ios.py).
   - Add an Appium test in `Mobile/tests/device/` when the screen is part of a flow.

6. **Docs**: a row in the table "What the app does" in [Docs/mobile.md](../../Docs/mobile.md).

7. **Verify**: run `just mobile-test`, `just lint` and `just build`, then with an emulator the device check ([Docs/mobile.md](../../Docs/mobile.md#commands-without-a-recipe)) and `Mobile/scripts/appium.sh -k every_screen`, under the test lock. Look at the pictures of the new screen in light, dark and large text. Fix every error.
