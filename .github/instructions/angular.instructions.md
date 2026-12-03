---
applyTo: "FrontendAngular/**"
---

# Angular app conventions (`FrontendAngular/`)

Angular 22 port of the React app in `Frontend/` (milestone "Angular frontend"). Same URLs, same `/api` contract.

## Toolchain

- Node 24 from `FrontendAngular/.nvmrc`. Run everything through `just ng <script>` (`just ng-dev`, `just ng-build`, `just ng-test`, `just ng-lint`). The recipes call `nvm use` and `corepack pnpm`.
- Unit tests: Vitest through `ng test`, files `*.spec.ts` next to the code. Globals are on. `vi.mock` module mocking is not available in the Angular builder: provide fakes through `TestBed` providers instead.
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
