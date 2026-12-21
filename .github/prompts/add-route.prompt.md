---
description: "Scaffold a new lazy Angular page route and its page spec"
argument-hint: "Route path, e.g. /forms/:id/summary or /settings"
agent: "agent"
---

Scaffold a new Angular page for the route: **$args**

Conventions are in [angular.instructions.md](../instructions/angular.instructions.md).

## Steps

1. **Create the page** at `Frontend/forms/src/app/pages/<area>/<name>.page.ts`, a standalone component with no selector. Follow [battery-types/edit.page.ts](../../Frontend/forms/src/app/pages/battery-types/edit.page.ts):
   - Route params and query params are signal inputs: `readonly id = input.required<string>()`.
   - Read data with `rxResource({ params, stream })` over a service from `forms/src/app/api/`. Show the loading state only when `isLoading() && !hasValue()`. Check `hasValue()` before `value()`.
   - Write with `mutation(fn)` from `@shared/lib/mutation`, then `.reload()` the affected resources.
   - Forms use Signal Forms: `form(model, schema, { submission: { action } })`, `<form [formRoot]="form">` and `[formField]` on each control. Never read `$any($event.target)`.
   - Style with the `ui/` directives (`appButton`, `appInput`, `appLabel`) and `var(--color-*)` tokens.
   - Keep the template inline up to 50 lines; move a longer one to `<name>.page.html` with `templateUrl`.
   - Build respondent URLs with `ShareLinks` (`lib/share-links.ts`). Do not use `window` or the global `document`.

2. **Register the route** in [app.routes.ts](../../Frontend/forms/src/app/app.routes.ts), in `shellRoutes` (rendered in `AppShell`) above the `**` route. A step of signing in is a page of the auth app instead ([auth/src/app/app.routes.ts](../../Frontend/auth/src/app/app.routes.ts)), and its Forms path joins `authAppRoutes`:
   ```ts
   {
     path: 'area/:id/name',
     canActivate: [authGuard],
     loadComponent: () => import('./pages/area/name.page').then((m) => m.NamePage),
   },
   ```

   - Every page needs `authGuard` unless visitors without an account may open it. For a public page, put it under `o/:tenant`, leave the guard out and add the path to the public list in [app.routes.spec.ts](../../Frontend/forms/src/app/app.routes.spec.ts); that spec fails for an unguarded route that is not listed. A public page may call only public endpoints ([auth.instructions.md](../instructions/auth.instructions.md)).

3. **Add a nav link** only if the page is top level: an owner page in `ownerLinks` in `layouts/app-shell.ts`, a public page in `links` there.

4. **Write the spec** next to the page (`<name>.page.spec.ts`) with `renderPage` from `forms/src/app/testing/page.ts`. Follow [batteries.spec.ts](../../Frontend/forms/src/app/pages/batteries/batteries.spec.ts). Cover:
   - the loading state (`http.match(() => true)` to drop open requests)
   - the error or not-found state (`respond('GET', url, 404)`)
   - the loaded state
   - each write: the request body, the reload, and navigation (`navigate` spy)

5. **Add an e2e step** in `Frontend/e2e/` if the page is part of a user flow. For a public page, use a browser with no session (`visitor()` in [shared-forms.spec.ts](../../Frontend/e2e/shared-forms.spec.ts)). Use only URLs, roles, visible text and `data-testid`s.

6. **Verify**: run `just lint`, `just build` and `just test '--include=forms/src/app/pages/**/*.spec.ts'` (`just test-auth` for a page of the auth app), and fix every error. A full `just test` can be OOM-killed; see [AGENTS.md](../../AGENTS.md#testing).
