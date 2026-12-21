---
description: "Add an API endpoint as a controller action: route, operation id, auth, tenant scope, command or query, and tests"
argument-hint: "Method, route and what it does, e.g. GET /api/forms/{id}/summary returns the answer counts"
agent: "agent"
---

Add an endpoint: **$args**

Endpoints are controller actions (issue #25). Conventions: [Backend/README.md](../../Backend/README.md#api-conventions), [auth.instructions.md](../instructions/auth.instructions.md), [openapi-types.instructions.md](../instructions/openapi-types.instructions.md).

## Steps

1. **Which API**: a URL under `/api/auth/` goes to `Backend/src/FormBuilder.AuthApi/` (accounts, organisations, permissions, email). Every other URL goes to `Backend/src/FormBuilder.FormApi/Api/Controllers/`.

2. **Controller**: add the action to the controller of its route prefix, or add a controller. Owner and public routes are separate controllers, because each has one prefix and one auth rule:
   ```csharp
   [ApiController]
   [Route("api/forms")]
   [Tags("Forms")]
   [Consumes("application/json")]
   public sealed class FormsController : ControllerBase
   {
       [HttpGet("{id:guid}/summary")]
       [EndpointName("GetFormSummary")]
       [ProducesProblem(StatusCodes.Status404NotFound)]
       public async Task<Results<Ok<FormSummaryDto>, ProblemHttpResult>> Summary(Guid id, TenantDbContext db) =>
           await db.Forms.AsNoTracking().OwnedBy(User).FirstOrDefaultAsync(x => x.Id == id) is { } form
               ? TypedResults.Ok(FormSummaryDto.From(form))
               : ApiResults.NotFound("Form");
   }
   ```
   - `[EndpointName]` is the operation id. Return `TypedResults` (and `ApiResults` for problems) in a `Results<...>` union. Never `ActionResult<T>`, `NotFound()` or `Problem()` of `ControllerBase`.
   - Services are action parameters (`TenantDbContext db`, `CommandDispatcher commands`), never constructor parameters: `UseCurrentTenant` reads them to answer 503 for a tenant without a database.
   - A query string is a `[FromQuery]` class from `Api/ListQueries.cs`, or a simple parameter. Add `[ProducesValidationProblem]` when it or the body has validation attributes.
   - A DTO is a named record in `Api/Dtos.cs`, a body a record in `Api/Requests.cs`.

3. **Auth and tenant**: an owner action needs nothing and filters with `.OwnedBy(User)`. A public one is on a `Public...Controller` with `[Route("api/tenants/{tenant:guid}/...")]`, `[AllowAnonymous]`, `[ProducesProblem(StatusCodes.Status404NotFound)]`, takes `CurrentTenant tenant` and filters with `PublicIn` or `ReachableIn`. An anonymous write adds `[EnableRateLimiting(VisitorLimits.WritePolicy)]` and `[ProducesProblem(StatusCodes.Status429TooManyRequests)]`. Follow every rule in [auth.instructions.md](../instructions/auth.instructions.md).

4. **Writes**: an action never writes. Build a command and send it: [add-command.prompt.md](add-command.prompt.md).

5. **Tests** in `Backend/tests/FormBuilder.Tests/`, in the file of the resource: the success case, each problem with `AssertProblem` or `Errors` on the exact text, and another tenant's row (404). Update the counts and lists in `EndpointAuthTests` (owner count, anonymous list, tenant count) and, for a share-token endpoint, `PrivateFormTypeTests` and `TenantUrlTests`. `TenantDatabaseTests` counts the endpoints under `/api/form*`, `/api/batter*` and `/api/tenants/`: raise its count for one of those.

6. **Types**: run `just api-types`, then change the Angular service, its spec and the e2e seeds ([openapi-types.instructions.md](../instructions/openapi-types.instructions.md)).

7. **Verify**: run `just net-test`, `just api-types-check`, `just lint`, `just build` and `just test '--include=forms/src/app/{lib,api,ui,survey,builder}/**/*.spec.ts' '--include=forms/src/app/*.spec.ts'` (a full `just test` can be OOM-killed; see [AGENTS.md](../../AGENTS.md#testing)), and fix every error.
