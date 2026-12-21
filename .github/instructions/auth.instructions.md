---
applyTo: 'Backend/src/FormBuilder.FormApi/Api/**,Backend/src/FormBuilder.AuthApi/**,Backend/src/FormBuilder.FormApi/Program.cs,Backend/tests/FormBuilder.Tests/**,Frontend/forms/src/app/app.routes.ts,Frontend/forms/src/app/api/**,Frontend/forms/src/app/lib/auth-guard.ts,Frontend/forms/src/app/pages/account/**,Frontend/auth/**,Frontend/shared/api/**,Frontend/shared/lib/sign-in.ts,Frontend/forms/src/app/pages/instances/**,Frontend/e2e/**'
description: 'Use when adding or changing an endpoint, a query over owner data, a route, or a test that needs a session.'
---

# Auth and ownership

Owners sign in with ASP.NET Core Identity and the cookie `session`, which reaches only `/api/auth`. Every other endpoint knows the user from a 5-minute access token in the cookie `access` ([Access tokens](../../Backend/README.md#access-tokens), issue #23). The owner of a row is a tenant (an organisation), and every user of the tenant has the same rights ([Tenants](../../Backend/README.md#tenants), issue #21). Respondents have no account; the share token is their key. Each tenant has a public page, and its lists hold only the blanked `ForVisitor` DTOs ([Public pages](../../Backend/README.md#public-pages), issue #22). Background: [Backend/README.md](../../Backend/README.md#authentication). History: issue #16.

## A new endpoint

- It needs a signed-in user by default (fallback policy in `AuthSetup.cs` of AuthApi and `Api/AccessTokenAuth.cs` of FormApi). Do nothing for an owner endpoint.
- Its URL decides which API serves it and how the user is known: under `/api/auth/` AuthApi and the session, anywhere else FormApi and the access token. FormApi has no session cookie, token header or `UserManager`; use the claims (`user.TenantId()`, `user.May(...)`).
- Make it public only with `[AllowAnonymous]` on the action or its controller, and add its `"METHOD /route"` to the list in `EndpointAuthTests.cs`. That test fails for any anonymous endpoint not in the list.
- If it is an owner endpoint, `EndpointAuthTests` counts it: raise the owner count (27). An endpoint that takes the id of a row goes into `OwnershipTests.A_user_of_another_tenant_gets_404_for_every_row_of_the_owner`; a list gets a test that another tenant sees none of its rows (as `CommandLogTests.Another_tenants_row_is_not_found_and_not_logged`).
- A public endpoint is under `/api/tenants/{tenant}/`: it is an action of a `Public...Controller` with `[Route("api/tenants/{tenant:guid}/...")]` and `[AllowAnonymous]`, and takes `CurrentTenant tenant`. Raise the count (16) in `EndpointAuthTests.Every_endpoint_that_names_a_tenant_answers_404_for_an_unknown_one`. An owner endpoint never has a tenant in its URL. No public endpoint returns the name of a tenant, only its id. A public list over all tenants goes in `Api/Controllers/PublicListsController.cs` with `EveryTenant`, and keeps its concurrency limit. A public list returns `FormDto.ForVisitor` or `BatteryDto.ForVisitor` to everyone, also to the tenant's own users. Never return `From` there: it holds the answers. The share token of an unsubmitted form is in the visitor list, so it is not a secret: an endpoint that takes a token returns no submitted answers to anyone but the owner (`user.IsIn(tenant.Id)`). A new secret field must be blanked in `ForVisitor`. An anonymous endpoint that writes needs `[EnableRateLimiting(VisitorLimits.WritePolicy)]` and `[ProducesProblem(StatusCodes.Status429TooManyRequests)]`. See [Visitor access](../../Backend/README.md#visitor-access).
- An endpoint that takes a share token starts from `.ReachableIn(tenant.Id, user)`, never from a bare `db.Forms` or `db.Batteries`: a token works only under the URL of its own tenant, and the token of a private type only for its users. Add the endpoint to `PrivateFormTypeTests.Every_share_token_endpoint_of_a_private_form_answers_404_to_outsiders` and to `TenantUrlTests.Every_share_token_endpoint_answers_404_under_another_tenant`.
- A visitor or a user of another tenant changes answers only through a share token, never by id. A rename by token works only on rows that were created on the public page (`CreatedByVisitor`).
- The `visitor` cookie is not a session. It only marks which browser caused a form event ([Visitor signature](../../Backend/README.md#visitor-signature)). Never use it to allow or refuse a request, and never return its value.

- An endpoint about accounts, organisations, permissions or email addresses goes in `Backend/src/FormBuilder.AuthApi/`, under `/api/auth/`. Every other endpoint goes in `Backend/src/FormBuilder.FormApi/Api/`, never under `/api/auth/` (the proxy would send it to AuthApi). FormApi must not reference AuthApi or Identity: `BoundaryTests` fails. Shared code goes in `FormBuilder.Common`.
- A right that belongs to no tenant is a permission: add a name to `AppClaims`, give it in `TenantClaims`, and check it with `user.May(...)`.

## A query over owner data

- A public list filters with `.PublicIn(tenant.Id)`. Apply it before the query's `Filter`, so `total` never counts a hidden row.
- Take `TenantDbContext` for forms, types, batteries and events, and `RegistryDbContext` for the list of tenants. Users and organisation names are on the auth side (`AuthDbContext`, its own database), which form code must not use ([Two APIs](../../Backend/README.md#two-apis)). Never join them ([Database contexts](../../Backend/README.md#database-contexts)). Take `TenantDbContext` (or the `CommandDispatcher`) as an action parameter, never in the controller's constructor or through another service: the 503 for a tenant without a database looks at the action's parameters (`Controllers_take_their_services_as_action_parameters`).
- Filter with `.OwnedBy(User)` (`Api/Ownership.cs`); `User` is the `ClaimsPrincipal` of `ControllerBase`. Forms go through their type, batteries through their battery type.
- Another tenant's row must answer exactly like a missing one: `ApiResults.NotFound(...)` or "does not exist" validation. Never 403.
- A request that names another row (a type id, a battery type id) must check that row with `OwnedBy` too, or with `PublicIn` on the public page ([Visitor writes](../../Backend/README.md#visitor-writes)).
- Set `TenantId = user.TenantId()` on create. Never read a tenant from the body or the query. The tenant in a public URL says where to look and gives no rights.
- Nothing belongs to one user. Do not filter by user id.
- Do not add a global query filter: the share-token endpoints serve respondents, who have no user.

## Backend tests

- `ApiTest.Client` is signed in as `PostgresFixture.OwnerId`, a user of `PostgresFixture.TenantId`; `Anonymous` has no session. `Seed(...)` gives form types and battery types the fixture tenant.
- A user of another tenant: `await SignedInClient("other@example.com")`. A second user of the fixture tenant: `await ColleagueClient()`. A derived host (`Fx.Factory.WithWebHostBuilder`): wrap it in `Fx.OwnerClient(host)`. A host with other permissions (`Broker:Admins`) must start the session itself: `LogIn` on that host.
- A private type: `NewType()` with `IsPublic = false`. A rule about who may reach a form needs both outsiders, a visitor and another tenant (`Outsiders()` in `PrivateFormTypeTests.cs`).
- `Db()` is the `TenantDbContext` of the fixture tenant, `Db(id)` of another one, `Catalog()` the `RegistryDbContext` (tenant ids and old share links), `AuthDb()` the `AuthDbContext` with the users.
- Types of another tenant in the same database, as after a wrong connection: `AddStray(...)`. Every owner query must hide them.

- Break each access rule once in a scratch copy and check that a test fails. The visitor rules were checked this way in issue #17.

## Frontend

- Owner routes get `canActivate: [authGuard]` (`lib/auth-guard.ts`). Public routes (`forms`, `batteries`, `o/:tenant/*`, old share links) get none and go on the public list in `app.routes.spec.ts`. The sign-in pages are the auth app (`Frontend/auth/`); in Forms, `login`, `register`, `forgot-password` and `reset-password` only run `leaveForAuthApp`. In the auth app, `login` and `register` get `guestGuard`, which loads `/form-types` for a signed-in user. A list page that serves both `/forms` and `/o/:tenant/forms` looks at `visitor()`: true with a `tenant` input, also for a signed-in user, and without a session. `/forms/new` and `/batteries/new` have two routes each; `canMatch: [signedOut]` picks the one of the visitor. Public calls go through `PublicService`. Add a case to `app.routes.spec.ts`.
- `AuthService.user()` is the session. Do not read cookies; both are HttpOnly. `AuthService.renew()` gets a new access token; `apiInterceptor` calls it on a 401 with the type `/problems/session-expired`, so a page never handles that itself.
- Any `returnUrl` goes through `safeReturnUrl` (`shared/lib/sign-in.ts`): a Forms path only, never another site or `/auth/...`. The auth app follows it with `FullPageNavigation.assign`, not the router.
- Specs that render guarded routes load a user first: flush `POST /api/auth/token` with `{ user }` (see `landOn` in `app.routes.spec.ts`). Leave out `expiresAt`, or the service starts its renewal timer.

## E2E

- The `setup` project (`e2e/auth.setup.ts`) signs in `E2E_OWNER` and saves `test-results/.auth/owner.json`. Every spec starts signed in, in the browser and in `request`.
- The access token in that file expires after 5 minutes, and the suite runs longer. The browser renews it by itself. For `request`, seed through `post`, `get` and `Cleanup` from `e2e/helpers.ts`, which call `renewToken`; a direct `request.patch(...)` must come after one of them in the same test.
- A signed-out spec: `test.use({ storageState: { cookies: [], origins: [] } })`, and seed through `playwright.request.newContext({ storageState: OWNER_STATE })`. `publicPage()` and `publicApi()` in `e2e/helpers.ts` give the URLs of the owner's public page; `auth.setup.ts` saves the tenant id for them.
- `tenant.spec.ts` needs a second user in the tenant of `e2e-owner`, and registering cannot join a tenant. Create it once per database, after the first run made `e2e-owner`: `just net-create-user e2e-colleague@example.com e2e-owner@example.com`, with the password from `e2e/helpers.ts`.
- Use the fixed accounts (`e2e-owner`, `e2e-colleague`, `e2e-other`, `e2e-reset`), not new ones per run: there is no delete-user endpoint, and the suite runs against the dev database.
- Reset and confirmation codes come from `GET /api/auth/dev/mailbox/{email}` (Development with `Auth:DevMailbox`).
