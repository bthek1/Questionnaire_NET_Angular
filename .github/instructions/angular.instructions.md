---
applyTo: "FrontendAngular/**"
---

# Angular app conventions (`FrontendAngular/`)

Angular 22 port of the React app in `Frontend/` (milestone "Angular frontend"). Same URLs, same `/api` contract.

## Toolchain

- Node 24 from `FrontendAngular/.nvmrc`. Run everything through `just ng <script>` (`just ng-dev`, `just ng-build`, `just ng-test`, `just ng-lint`). The recipes call `nvm use` and `corepack pnpm`.
- Unit tests: Vitest through `ng test`, files `*.spec.ts` next to the code. Globals are on. `vi.mock` module mocking is not available in the Angular builder: provide fakes through `TestBed` providers instead.
- Page specs: `renderPage(Page, inputs, rendererHosts)` from `src/app/testing/page.ts` renders a page with the real services over `HttpTestingController` and a stub `SurveyRenderer`. Answer requests with `respond(method, url, body)` (a number body is an error status), call `settle()` after DOM events, and emit survey completion with `survey()!.complete.emit(answers)`. Fixtures live in `src/app/testing/fixtures.ts`. Do not use `fixture.whenStable()`: it waits for every open HTTP request.
- Run one spec with `just ng test --watch=false '--include=src/app/pages/**/*.spec.ts'`. Keep the `--include=` form quoted: the recipe passes arguments unquoted, so the shell would expand the glob.
- `src/app/testing/` and `src/app/api/testing.ts` are excluded from `tsconfig.app.json`, because they use Vitest globals.
- Component hosts are inline by default. A component placed in a `space-y-*` parent needs `host: { class: 'block' }`, or the spacing margins do nothing.
- Behaviour contract: the Playwright parity suite in `Frontend/e2e/`, run with `just e2e angular`. Keep the React page's visible text, roles and `data-testid`s so the same specs pass.

## Structure

| Folder | Holds |
|---|---|
| `src/app/api/` | `HttpClient` services returning `Observable`s, `apiInterceptor` (Bearer token, error mapping), `API_BASE_URL` |
| `src/app/lib/` | Framework-free modules. `utils.ts`, `surveyPatch.ts` and `metrics.ts` are copied unchanged from React. `mutation.ts` replaces `useMutation` |
| `src/app/ui/` | Primitives as attribute directives: `button[appButton]`, `input[appInput]`, `textarea[appTextarea]`, `label[appLabel]` |
| `src/app/survey/` | `SurveyRenderer` on `survey-angular-ui` |
| `src/app/pages/<area>/` | One lazy route component per page, registered in `app.routes.ts` |

## Patterns

- Read data with `rxResource({ params, stream })` over a service call. Check `hasValue()` before `value()`: `value()` throws in the error state. Show the loading skeleton only when `isLoading() && !hasValue()`, because `reload()` also sets `isLoading`.
- Write with `mutation(fn)` from `lib/mutation.ts`, then call `.reload()` on the resources the change affects. This replaces `invalidateQueries`.
- Route params arrive as signal inputs (`id = input.required<string>()`) through `withComponentInputBinding()`.
- Pass a caller's classes with plain `class="..."`. The primitives merge them with `cn()`, so Tailwind conflicts resolve the same way as in React.
- Dates: `localDate()` from `lib/format.ts` (browser locale, same as the React pages), not `DatePipe`.
- Icons: `@lucide/angular` (`lucide-angular` does not support Angular 22).
