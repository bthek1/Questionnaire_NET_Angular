---
applyTo: "Frontend/**"
---

# Angular app conventions (`Frontend/`)

Angular 22, standalone components, zoneless change detection, signals. It talks to the .NET API in `Backend/` over `/api`.

## Toolchain

- Node 24 from `Frontend/.nvmrc`, pnpm 10.33.2 through corepack. Run scripts with `just fe <script>`: the recipe calls `nvm use` and `corepack pnpm`, and passes arguments quoted. The usual recipes are `just fe-dev` (both dev servers), `just build` (both apps), `just lint`, `just test` (Forms), `just test-auth` and `just test-e2e`.
- Two apps in one Angular workspace (issue #28): `forms` (`forms/src/`, served at `/`) and `auth` (`auth/src/`, served under `/auth/`: sign in, register, forgot and reset password). Code both use is in `shared/` (`@shared/*`). `@/` is the Forms app; `auth/` and `shared/` never import it, and `forms/` never imports `auth/` (ESLint). A page goes in Forms unless it is a step of signing in. Move code to `shared/` only when both apps use it.
- Moving between the apps is a page load (`FullPageNavigation` in `shared/lib/sign-in.ts`), never the router. Forms reaches sign-in by navigating to `/login` (and `/register`, `/forgot-password`, `/reset-password`): `leaveForAuthApp` loads the same path under `/auth`.
- Unit tests: Vitest through `ng test`, files `*.spec.ts` next to the code. Globals are on. `vi.mock` module mocking is not available in the Angular builder: provide fakes through `TestBed` providers instead.
- Page specs: `renderPage(Page, inputs, rendererHosts)` from `forms/src/app/testing/page.ts` renders a page with the real services over `HttpTestingController` and a stub `SurveyRenderer`. Answer requests with `respond(method, url, body)` (a number body is an error status), call `settle()` after DOM events, and emit survey completion with `survey()!.complete.emit(answers)`. Fixtures live in `forms/src/app/testing/fixtures.ts`. Do not use `fixture.whenStable()`: it waits for every open HTTP request.
- Run some specs with `just fe test '--include=forms/src/app/pages/**/*.spec.ts'`.
- `VisualEditor` binds its JSON through `surveyJson = model.required<Json>()`. Each edit sets the model, so edits build on each other without a round trip through the parent. In a spec, set the initial value with `setInput`, then record edits with `componentInstance.surveyJson.subscribe(...)`.
- A cleared builder field sets its key to `undefined`, and `JSON.stringify` drops it on save. Assert on `JSON.parse(JSON.stringify(json))`, not on the raw object.
- To show a file from `Docs/`, import it: `import url from '.../Docs/x.svg' with { loader: 'file' }` (types in `forms/src/svg.d.ts`). Angular rejects an `assets` folder outside `Frontend/`, and a copy in `public/` goes out of date.
- Scope DOM queries to a `data-testid` container. The survey settings panel also holds `select` elements, so a bare `querySelector('select')` finds the wrong one.
- `survey/survey-renderer.spec.ts` is the only spec that renders the real `survey-angular-ui`. jsdom has no `ResizeObserver`, so that spec stubs it.
- `forms/src/app/testing/` and `forms/src/app/api/testing.ts` are excluded from `tsconfig.app.json`, because they use Vitest globals.
- `ng build` checks templates strictly; plain `tsc` does not. Run `just build` before e2e after template edits, or the dev server shows an error overlay that blocks clicks.
- E2E: Playwright in `Frontend/e2e/`. Use only URLs, roles, visible text and `data-testid`s. Zoneless Angular renders after a click on the next tick, so wait for the element you expect before acting on a broad locator such as `getByRole('textbox').first()`.

## Structure

| Folder | Holds |
|---|---|
| `shared/` | Both apps: `api/auth.service.ts`, `api/auth-types.ts`, `api/auth-schema.d.ts`, `api/http.ts` (`API_BASE_URL`, `problemMessage`, `asError`, `problemInterceptor`), `ui/button.ts`, `ui/fields.ts`, `lib/utils.ts` (`cn`), `lib/mutation.ts`, `lib/sign-in.ts`, `styles/theme.css` |
| `auth/src/app/` | The auth app: `AuthLayout` (its root), `app.routes.ts` (`guestGuard`), `pages/`, `testing.ts` (`renderPage`) |
| `forms/src/app/api/` | Forms `HttpClient` services returning `Observable`s, `apiInterceptor` (error mapping, token renewal, sign-in on a 401) |
| `forms/src/app/lib/` | Framework-free modules: `survey-patch.ts`, `metrics.ts`, `element-props.ts`, `format.ts`. Also `share-links.ts`, the `ShareLinks` injectable for respondent URLs |
| `forms/src/app/ui/` | Forms components on the shared primitives (`button[appButton]`, `input[appInput]`, `textarea[appTextarea]`, `label[appLabel]` are in `shared/ui/`). See [ui-primitives.instructions.md](ui-primitives.instructions.md) |
| `forms/src/app/survey/` | `SurveyRenderer` on `survey-angular-ui`. See [surveyjs.instructions.md](surveyjs.instructions.md) |
| `forms/src/app/builder/` | The form builder: `TypeEditor` (JSON and visual modes, preview), `VisualEditor`, `ElementEditor`, `SurveySettings` |
| `forms/src/app/pages/<area>/` | One lazy route component per page, registered in `app.routes.ts` |
| `forms/src/app/layouts/` | `AppShell`, the layout route around every Forms page |
| `forms/src/app/testing/` | Spec helpers and fixtures |

## Patterns

- Read data with `rxResource({ params, stream })` over a service call. Check `hasValue()` before `value()`: `value()` throws in the error state. Show the loading state only when `isLoading() && !hasValue()`, because `reload()` also sets `isLoading`.
- Read a paged list with `pagedList(fetch, sorts)` from `lib/paged-list.ts`, not `rxResource`. It keeps the rows on screen while the next page loads, holds page, order and filters in the URL, and leaves a page that no longer exists. Draw it with `LIST_CONTROLS` as in `pages/batteries/list.page.html`: error, loading, no matches, empty, then the rows and `app-pager`. A list answers at most 100 rows, so never count or filter its rows in the browser. A filter of one list only goes in the `filters` argument (a pattern per query name, as `HISTORY_FILTERS` in `lib/command-log.ts`); it is kept in the URL, sent to the API, and cleared by Clear filters.
- Write with `mutation(fn)` from `@shared/lib/mutation`, then call `.reload()` on the resources the change affects.
- Route params and query params arrive as signal inputs (`id = input.required<string>()`) through `withComponentInputBinding()`.
- Page forms use Signal Forms (`@angular/forms/signals`): `form(model, schema, { submission: { action } })`, `<form [formRoot]="form">`, and `[formField]="form.x"` on each control. Validation lives in the schema, and the action runs only when the form is valid. Never write `(input)="x.set($any($event.target).value)"`.
- State seeded from an input uses `linkedSignal`, not `ngOnInit`. Form state that starts from loaded data uses a `linkedSignal` model: `model = linkedSignal(() => ({ title: loaded()?.title ?? '' }))`, then `form(this.model, ...)`.
- `[formField]` sets native `required` and `maxlength` from the schema. Do not add them by hand. It listens for `input`, not `change`, so specs dispatch `input` on a `select`.
- `required()` accepts whitespace. For a required text field, use `validate(p.x, ({ value }) => value().trim() ? undefined : { kind: 'required', message })`.
- Builder fields are not Signal Forms, because the builder must patch only the key a field owns. Pass the value through a template reference, so handlers take a `string` or `boolean`, never an `Event`: `#f (input)="setText('title', f.value)"`.
- Action controls that are not form state (the "add a form type" select in the battery type editor) read their value through a template reference: `#sel (change)="add(sel.value)"`.
- To give a child a fresh instance when a key changes, render it in `@for (x of [item]; track x.key)`.
- Pass a caller's classes with plain `class="..."`. The primitives merge them with `cn()`.
- Keep a template inline up to 50 lines. Move a longer one to a `.html` file next to the component (`templateUrl`).
- Do not touch `window` or the global `document` in components. Inject `DOCUMENT`, and build respondent URLs with `ShareLinks`.
- One component per file.
- Component hosts are inline by default. A component placed in a `space-y-*` parent needs `host: { class: 'block' }`, or the spacing margins do nothing.
- Dates: `localDate()` and `localDateTime()` from `lib/format.ts` (browser locale), not `DatePipe`.
- Icons: `@lucide/angular` (`lucide-angular` does not support Angular 22).
- The builder never rebuilds the survey JSON. Every edit goes through `patchSurveyJson` or `spliceJsonArray`, so unknown properties survive.
