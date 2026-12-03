---
applyTo: "Frontend/**"
---

# Angular app conventions (`Frontend/`)

Angular 22, standalone components, zoneless change detection, signals. It talks to the .NET API in `Backend/` over `/api`.

## Toolchain

- Node 24 from `Frontend/.nvmrc`, pnpm 10.33.2 through corepack. Run scripts with `just fe <script>`: the recipe calls `nvm use` and `corepack pnpm`, and passes arguments quoted. The usual recipes are `just fe-dev`, `just build`, `just lint`, `just test` and `just test-e2e`.
- Unit tests: Vitest through `ng test`, files `*.spec.ts` next to the code. Globals are on. `vi.mock` module mocking is not available in the Angular builder: provide fakes through `TestBed` providers instead.
- Page specs: `renderPage(Page, inputs, rendererHosts)` from `src/app/testing/page.ts` renders a page with the real services over `HttpTestingController` and a stub `SurveyRenderer`. Answer requests with `respond(method, url, body)` (a number body is an error status), call `settle()` after DOM events, and emit survey completion with `survey()!.complete.emit(answers)`. Fixtures live in `src/app/testing/fixtures.ts`. Do not use `fixture.whenStable()`: it waits for every open HTTP request.
- Run some specs with `just fe test '--include=src/app/pages/**/*.spec.ts'`.
- Controlled components such as `VisualEditor` emit a new object and expect the parent to pass it back. In a spec, subscribe to the output and call `setInput` with each emitted value, so edits build on each other.
- A cleared builder field sets its key to `undefined`, and `JSON.stringify` drops it on save. Assert on `JSON.parse(JSON.stringify(json))`, not on the raw object.
- Scope DOM queries to a `data-testid` container. The survey settings panel also holds `select` elements, so a bare `querySelector('select')` finds the wrong one.
- `survey/survey-renderer.spec.ts` is the only spec that renders the real `survey-angular-ui`. jsdom has no `ResizeObserver`, so that spec stubs it.
- `src/app/testing/` and `src/app/api/testing.ts` are excluded from `tsconfig.app.json`, because they use Vitest globals.
- `ng build` checks templates strictly; plain `tsc` does not. Run `just build` before e2e after template edits, or the dev server shows an error overlay that blocks clicks.
- E2E: Playwright in `Frontend/e2e/`. Use only URLs, roles, visible text and `data-testid`s. Zoneless Angular renders after a click on the next tick, so wait for the element you expect before acting on a broad locator such as `getByRole('textbox').first()`.

## Structure

| Folder | Holds |
|---|---|
| `src/app/api/` | `HttpClient` services returning `Observable`s, `apiInterceptor` (Bearer token, error mapping), `API_BASE_URL` |
| `src/app/lib/` | Framework-free modules: `utils.ts` (`cn`), `surveyPatch.ts`, `metrics.ts`, `visualEditor.ts`, `format.ts`, and `mutation.ts` for writes |
| `src/app/ui/` | Primitives as attribute directives: `button[appButton]`, `input[appInput]`, `textarea[appTextarea]`, `label[appLabel]`. See [ui-primitives.instructions.md](ui-primitives.instructions.md) |
| `src/app/survey/` | `SurveyRenderer` on `survey-angular-ui`. See [surveyjs.instructions.md](surveyjs.instructions.md) |
| `src/app/builder/` | The questionnaire builder: `TypeEditor` (JSON and visual modes, preview), `VisualEditor`, `ElementEditor`, `SurveySettings` |
| `src/app/pages/<area>/` | One lazy route component per page, registered in `app.routes.ts` |
| `src/app/testing/` | Spec helpers and fixtures |

## Patterns

- Read data with `rxResource({ params, stream })` over a service call. Check `hasValue()` before `value()`: `value()` throws in the error state. Show the loading state only when `isLoading() && !hasValue()`, because `reload()` also sets `isLoading`.
- Write with `mutation(fn)` from `lib/mutation.ts`, then call `.reload()` on the resources the change affects.
- Route params and query params arrive as signal inputs (`id = input.required<string>()`) through `withComponentInputBinding()`.
- Form state that starts from loaded data uses `linkedSignal(() => loaded()?.field ?? '')`.
- To give a child a fresh instance when a key changes, render it in `@for (x of [item]; track x.key)`.
- Pass a caller's classes with plain `class="..."`. The primitives merge them with `cn()`.
- Component hosts are inline by default. A component placed in a `space-y-*` parent needs `host: { class: 'block' }`, or the spacing margins do nothing.
- Dates: `localDate()` and `localDateTime()` from `lib/format.ts` (browser locale), not `DatePipe`.
- Icons: `@lucide/angular` (`lucide-angular` does not support Angular 22).
- The builder never rebuilds the survey JSON. Every edit goes through `patchSurveyJson` or `spliceJsonArray`, so unknown properties survive.
