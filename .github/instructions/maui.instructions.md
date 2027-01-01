---
applyTo: 'Mobile/**,Frontend/embed/**'
description: 'Use when changing the MAUI mobile app, its Core library, its API clients or the survey bundle it shows.'
---

# Mobile app (MAUI)

Overview, commands and the emulator setup: [Docs/mobile.md](../../Docs/mobile.md). Plan: issue #29.

## Rules

- Run `dotnet` for the app from `Mobile/`. `Mobile/global.json` selects the .NET 11 SDK of the mobile workloads; the root one belongs to the backend.
- The app only signs people in and completes forms and batteries. Never add a screen that creates, edits or deletes; the web app owns those.
- Put logic in `FormBuilder.Mobile.Core` (view models, HTTP, state), never in a page's code-behind. Core has no MAUI reference: a platform service gets an interface in Core (`ISecretStore`, `ISettings`) and its MAUI version in `FormBuilder.Mobile/Services/`.
- View models use CommunityToolkit.Mvvm partial properties (`[ObservableProperty] public partial string X { get; set; }`) and `[RelayCommand]`. Pages bind with `x:DataType` (compiled bindings), take their view model in the constructor, and give every control a test needs an `AutomationId`.
- The app has one source for Android and iOS. Keep platform code in `Platforms/<platform>/` or behind `#if ANDROID` / `#elif IOS`, and give both branches the same behaviour ([what differs](../../Docs/mobile.md#ios)). Linux cannot build the iOS app: only the CI job `ios` can. Change its Xcode and workload versions together.
- One `CookieJar` and one `CookieContainer` for the life of the app. Never create a second `HttpClient` handler with its own cookies, and never log in without `useCookies=true` (the API refuses bearer tokens).
- The session follows the web: change `UserSession` and `SessionHandler` together with `AuthService` and `apiInterceptor`, with the same case in `SessionTests`. A view model that reads `Session.User` calls `connections.Saved(settings, build)` and `await Session.LoadAsync()` first. `UserSession` changes on background threads: bind to it, or read it after an `await`.
- A call whose error text a person sees goes through `ApiConnection.CallAsync` (`ApiError` has the server's text), with the `To...RequestInformation` of the generated client. A form of fields derives from `AccountForm`, with `FormField` for the checks and `FormEntry` on the page.
- Never set `SemanticProperties.Description` on a password field: MAUI then gives accessibility services the password in clear. `FormEntry` uses `Hint`.
- Error text is a `controls:ErrorLabel`, a list row a `controls:ListRow`, and the body of a screen with fields has the style `Body`. Controls are at least 48 dp high. Add a new screen to the tour in `tests/device/test_accessibility.py`, and look at its picture at double text size.
- A request that the survey page sends first goes in `SurveyBridge.Prefetch` too: the web view takes about a second to start.
- A screen that a private form or battery can answer with 404 offers to sign in with `SignInReturn`, and tries again when it shows again.
- A list screen shows what the web shows, to a visitor and to a signed-in user (the own organisation's rows, `IsOwn`): the same texts ("No forms yet.", "Nothing matches these filters.", "Could not load the forms."), statuses (`FormStatuses.Of`, the rule of `formStatus()`) and orders (`FORM_SORTS`). It loads a page at a time as the list scrolls (`RemainingItemsThreshold`), and a new search, filter or order cancels the load still running. A view model reaches the API through `connections.Saved(settings, build)`. A new list derives from `ListViewModel` and `ListPage`, and uses `ListControls`, `ListFooter` and `StatusBadge`.
- Plain `http` only in debug builds and in the measuring build (`-p:Measure=true`): `ServerAddress.Parse(..., allowPlainHttp)` and `UsesCleartextTraffic` in `MainApplication` both follow `DEBUG || MEASURE`. `Timeline.Mark` never logs an answer, a token or an address.
- Never edit `Core/Api/Form/` or `Core/Api/Auth/`: Kiota writes them. A new endpoint goes in the path list of `Mobile/scripts/api.sh`, then run that script.
- The survey bundle (`Frontend/embed/`) imports survey code from the Forms app (`@/survey/...`, `@/lib/...`). Change that code in the Forms app, with its specs, not a copy in `embed/`. It uses `survey-core.fontless.min.css` and a strict Content Security Policy: it loads nothing from outside the app.
- Threads on Android: `HybridWebView` raises `RawMessageReceived` (and runs `InvokeDotNet` targets) on a WebView background thread, so change views only through `Dispatcher.Dispatch`. Network calls, closing a response stream included, must not run on the main thread: Core code uses `ConfigureAwait(false)`, and a stream that a view model closes runs in `Task.Run` (`FormSignals.FirstAsync`).
- The web view never receives a cookie or a token. Every request from it goes through `SurveyBridge` ([Docs/mobile.md](../../Docs/mobile.md#the-survey-bridge)), which passes only the share-token endpoints of the form it opened (`SurveyBridge.Allows`; for a battery, of the current form only). A new request of the survey page needs a line there, a test in `SurveyBridgeTests` and one in the refused list. Keep the message types in `embed/src/app/native.ts` and `SurveyBridge.HandleAsync` the same.
- Links: read every share link with `ShareLinkText.Parse` (Core), and open it through `OpenLinkViewModel`, also one from the phone (`PhoneLinks`, `LinkInbox`). It accepts only the web's respondent paths (`lib/share-links.ts`), so a new respondent path goes in both places with a test in `ShareLinkTextTests`.
- Never read a network stream that stays open with a small buffer: Android's handler holds its last bytes back until more arrive. Wrap it in `EagerStream`, as `FormSignals` does.
- `MainActivity` stays `SingleTask`. Another activity on top (the file picker) must always give the web view an answer, also after a cancel.
- `RecordedSurvey` reaches the server outside `HttpClient` only through `SURVEY_TRANSPORT`. Never call `fetch` or `EventSource` in survey code: in the app they would bypass the bridge. The same goes for `document.hidden`: the app says when a form is hidden (`SurveyBridge.SetVisible`).
- A page that shows a form derives from `SurveyPage`, which does the following. A page that owns a `SurveyBridge` calls `SetVisible` when it leaves the screen or the app stops, and `await CloseAsync()` when it is popped. Its web view needs `HandlerDisconnectPolicy.Manual`, and is disconnected only after `CloseAsync`: until then it still sends its last events.

- Unsent commands: only one side sends the commands of a form, the open page or the `Outbox`. A page with a `SurveyBridge` gives it the `Outbox`, which then leaves the form alone. Never delete an unsent command that the server refused ([Docs/mobile.md](../../Docs/mobile.md#unsent-answers)).
- `CommandMerge` (Core) and `mergeCommands` (`lib/merge-commands.ts`) are one rule in two languages. Change them together, with a case in `testdata/merge-commands.json`.
- `OfflineStore` never throws: a failed read or write sets `Failed`, and the app goes on online. A change of its tables is a new entry in `Migrations`; never edit one that was released.
- What the survey page needs to open (a new GET, or a new field of the form) must also come from `SurveyBridge.SavedAsync`, or the form no longer opens offline. Private forms are never stored.
- `SyncService` starts every sync. Do not call `Outbox.RunAsync` or `Downloader.RunAsync` from a page. A new page gets the sync bar from its style: never set `Shell.TitleView`.
- A request outside `ApiConnection.Http` does not count for `ServerReach`. Code that gives up waiting for the server on its own calls `Reach.Report(true)`.
- `Reach.Patience` is one value for all tests: a test class that changes it is in `PatienceCollection`.
- In a test, never compare a tuple that holds a list with `Assert.Equal`: it compares the lists by reference.

## Tests

- Core: xUnit in `Mobile/tests/FormBuilder.Mobile.Tests/`, with `FakeHandler` for HTTP and `MemoryStore` for secrets. Assert the exact text a user sees.
- A test against real APIs is a `[LiveApiFact]`: skipped unless `MOBILE_API_URL` is set, run by `Mobile/scripts/test-live.sh`. It cleans up what it creates.
- The survey bundle: Vitest specs next to the code in `Frontend/embed/src/`, run by `just mobile-test`.
- An APK for `adb install` (CI, `device.py`) needs `-p:EmbedAssembliesIntoApk=true`: a debug build leaves the assemblies out for fast deployment and cannot start without `dotnet build -t:Run`.
- On a device: `Mobile/scripts/device.py` (commands: [Docs/mobile.md](../../Docs/mobile.md#commands-without-a-recipe); CI runs it on an emulator). A new screen gets a check there, found by visible text. Check every changed screen with a screenshot (`adb exec-out screencap -p`) at phone size, in light and dark mode, and look at the image.
- What `device.py` cannot reach (questions, file picker, keyboard, history) goes in an Appium test in `Mobile/tests/device/`, run by `Mobile/scripts/appium.sh` against the installed app. Answer questions through `Survey` (`survey.py`), touch with positions relative to the element, and never use fixed pixels: CI's screen is 320 x 640. A new question type of the Feature Showcase needs an answer in `showcase.py`.
- No `/dev/kvm` here: use the emulator on another machine through an SSH tunnel ([Docs/mobile.md](../../Docs/mobile.md#the-emulator-on-another-machine)). `just mobile-remote` does it. Do not run `Mobile/scripts/emulator.sh`, which starts one on this machine. Never run `adb kill-server` while the tunnel is open: it stops the server on the other machine. Use the `adb` in `$ANDROID_HOME/platform-tools`, the same version on both machines.
- iOS: `Mobile/tests/ios/` covers only what differs from Android, found by visible text (`phone.py`). A new screen gets a `look(...)` in both tours.
- The key that signs release packages, and its password, never go in the repository, a log or a command line ([Docs/mobile.md](../../Docs/mobile.md#release-packages)).
- After a change: `just mobile-test`, a debug build ([Docs/mobile.md](../../Docs/mobile.md#commands-without-a-recipe)), `Mobile/scripts/api.sh --check`, `just lint`.
