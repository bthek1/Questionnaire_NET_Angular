---
applyTo: 'Backend/src/FormBuilder.Api/Api/**,Backend/src/FormBuilder.Api/Auth/**,Backend/src/FormBuilder.Api/Program.cs,Backend/tests/FormBuilder.Api.Tests/**,Frontend/src/app/app.routes.ts,Frontend/src/app/api/**,Frontend/src/app/lib/auth-guard.ts,Frontend/src/app/pages/auth/**,Frontend/src/app/pages/instances/**,Frontend/e2e/**'
description: 'Use when adding or changing an endpoint, a query over owner data, a route, or a test that needs a session.'
---

# Auth and ownership

Owners sign in with ASP.NET Core Identity and a cookie. The owner of a row is a tenant (an organisation), and every user of the tenant has the same rights ([Tenants](../../Backend/README.md#tenants), issue #21). Respondents have no account; the share token is their key. Visitors without a token see only the blanked `ForVisitor` DTOs. Background: [Backend/README.md](../../Backend/README.md#authentication). History: issue #16.

## A new endpoint

- It needs a signed-in user by default (fallback policy in `Auth/AuthSetup.cs`). Do nothing for an owner endpoint.
- Make it public only with `.AllowAnonymous()`, and add its `"METHOD /route"` to the list in `EndpointAuthTests.cs`. That test fails for any anonymous endpoint not in the list.
- If it is an owner endpoint, `EndpointAuthTests` counts it: raise the owner count (21) and add it to `OwnershipTests.A_user_of_another_tenant_gets_404_for_every_row_of_the_owner`.
- There is no separate public API. An endpoint that serves owners and visitors checks `user.IsVisitor()` and returns `FormDto.ForVisitor` or `BatteryDto.ForVisitor` to anyone who is not the owner. Never return `From` there: it holds the answers. The share token of an unsubmitted form is in the visitor list, so it is not a secret: an endpoint that takes a token returns no submitted answers to anyone but the owner (`FormType.IsOwnedBy(user)`). A new secret field must be blanked in `ForVisitor`. An anonymous endpoint that writes needs `.RequireRateLimiting(...)`. See [Visitor access](../../Backend/README.md#visitor-access).
- An endpoint that takes a share token starts from `.ReachableBy(user)`, never from a bare `db.Forms` or `db.Batteries`: the token of a private type works only for its tenant. Add the endpoint to `PrivateFormTypeTests.Every_share_token_endpoint_of_a_private_form_answers_404_to_outsiders`.
- A visitor or a user of another tenant changes answers only through a share token, never by id. A rename by token works only on rows that someone outside the tenant created (`CreatedByVisitor`).
- The `visitor` cookie is not a session. It only marks which browser caused a form event ([Visitor signature](../../Backend/README.md#visitor-signature)). Never use it to allow or refuse a request, and never return its value.

## A query over owner data

- A list that visitors may read filters with `.VisibleTo(user)`. Apply it before the query's `Filter`, so `total` never counts a hidden row.
- Take `TenantDbContext` for forms, types, batteries and events, and `CatalogDbContext` for users and tenants. Never join them ([Database contexts](../../Backend/README.md#database-contexts)).
- Take `ClaimsPrincipal user` as a handler parameter and filter with `.OwnedBy(user)` (`Api/Ownership.cs`). Forms go through their type, batteries through their battery type.
- Another tenant's row must answer exactly like a missing one: `ApiResults.NotFound(...)` or "does not exist" validation. Never 403.
- A request that names another row (a type id, a battery type id) must check that row with `OwnedBy` too. Creating a form or battery uses `UsableBy`, which also allows the public types of other tenants ([Visitor writes](../../Backend/README.md#visitor-writes)).
- Set `TenantId = user.TenantId()` on create. Never read a tenant from the body, the route or the query.
- Nothing belongs to one user. Do not filter by user id.
- Do not add a global query filter: the share-token endpoints serve respondents, who have no user.

## Backend tests

- `ApiTest.Client` is signed in as `PostgresFixture.OwnerId`, a user of `PostgresFixture.TenantId`; `Anonymous` has no session. `Seed(...)` gives form types and battery types the fixture tenant.
- A user of another tenant: `await SignedInClient("other@example.com")`. A second user of the fixture tenant: `await ColleagueClient()`. A derived host (`Fx.Factory.WithWebHostBuilder`): wrap it in `Fx.OwnerClient(host)`.
- A private type: `NewType()` with `IsPublic = false`. A rule about who may reach a form needs both outsiders, a visitor and another tenant (`Outsiders()` in `PrivateFormTypeTests.cs`).
- `Db()` is the `TenantDbContext`, `Catalog()` the `CatalogDbContext`. `Fx.NewDb()` has the whole schema, for migration tests.
- Rows with no owner: add them with `Db()` directly, because `Seed` stamps the tenant.

- Break each access rule once in a scratch copy and check that a test fails. The visitor rules were checked this way in issue #17.

## Frontend

- Owner routes get `canActivate: [authGuard]` (`lib/auth-guard.ts`). Public routes (the form and battery lists, take pages, login, reset) get none and go on the public list in `app.routes.spec.ts`; `login` and `register` get `guestGuard`, A URL with one page for owners and another for visitors has two routes; `canMatch: [signedIn]` on the first picks the owner's. A page that serves both reads `AuthService.user()`. Add a case to `app.routes.spec.ts`.
- `AuthService.user()` is the session. Do not read cookies; the session cookie is HttpOnly.
- Any `returnUrl` goes through `safeReturnUrl`.
- Specs that render guarded routes load a user first: flush `/api/auth/me` (see `landOn` in `app.routes.spec.ts`).

## E2E

- The `setup` project (`e2e/auth.setup.ts`) signs in `E2E_OWNER` and saves `test-results/.auth/owner.json`. Every spec starts signed in, in the browser and in `request`.
- A signed-out spec: `test.use({ storageState: { cookies: [], origins: [] } })`, and seed through `playwright.request.newContext({ storageState: OWNER_STATE })`.
- `tenant.spec.ts` needs a second user in the tenant of `e2e-owner`, and registering cannot join a tenant. Create it once per database, after the first run made `e2e-owner`: `just net-create-user e2e-colleague@example.com e2e-owner@example.com`, with the password from `e2e/helpers.ts`.
- Use the fixed accounts (`e2e-owner`, `e2e-colleague`, `e2e-other`, `e2e-reset`), not new ones per run: there is no delete-user endpoint, and the suite runs against the dev database.
- Reset and confirmation codes come from `GET /api/dev/mailbox/{email}` (Development with `Auth:DevMailbox`).
