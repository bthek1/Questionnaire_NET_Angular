---
applyTo: 'Backend/src/FormBuilder.FormApi/Api/**,Backend/src/FormBuilder.AuthApi/*Controller.cs,Backend/src/FormBuilder.AuthApi/AuthEndpoints.cs,Backend/src/FormBuilder.Common/ApiControllers.cs,Backend/src/FormBuilder.Common/ApiJson.cs,Backend/openapi/**,Frontend/forms/src/app/api/**,Frontend/forms/src/app/types/**,Frontend/shared/api/**,Mobile/scripts/api.sh'
description: 'Use when changing an API DTO, request record or endpoint, or the API types of the web or mobile app.'
---

# Generated API types

The OpenAPI documents of the two backend APIs are the single source of the API types of both clients, the web apps and the mobile app.

```
FormApi: Dtos.cs / Requests.cs --just api-types--> Backend/openapi/FormBuilder.FormApi.json --> Frontend/forms/src/app/api/schema.d.ts      --+
AuthApi: *Controller.cs records --just api-types--> Backend/openapi/FormBuilder.AuthApi.json --> Frontend/shared/api/auth-schema.d.ts --+--> shared/api/auth-types.ts (re-exported by types/index.ts)
both documents ---just api-types (Mobile/scripts/api.sh, Kiota)--> Mobile/src/FormBuilder.Mobile.Core/Api/{Form,Auth}/
```

- An API change updates both clients in the same step: `just api-types` writes the types of both. Then change the Angular service and, when the mobile app uses the endpoint, its view model. A new endpoint for the app goes in the path list of `Mobile/scripts/api.sh` first.
- An installed app is older than the API. Add fields and endpoints; do not rename or remove one that the mobile app uses while installed apps still call it.

- Never edit `Backend/openapi/*.json`, `schema.d.ts`, `auth-schema.d.ts` or the clients in `Mobile/.../Api/` by hand. Run `just api-types` after any DTO, request or endpoint change, and commit all changed files together.
- Drift fails in two places: the backend test `ContractTests.Openapi_document_matches_the_committed_file` (each document vs its API) and `just api-types-check` / the `api-types` workflow (the types of both clients vs the documents).
- `types/index.ts` holds only aliases: `export type Tag = Schemas['TagDto']` (FormApi), `AuthSchemas['...']` (AuthApi). Services take the request aliases (`CreateTagRequest`), not hand-written payload shapes.
- `dotnet build` does not write the document (`OpenApiGenerateDocumentsOnBuild` is false). Otherwise `dotnet test` would rebuild it and the drift test would always pass.

## Backend rules that keep the document accurate

- Request records: a parameter without a default is `required` in the schema. `[Required]` alone does not do that. Give every optional parameter `= null`, and keep `[Required]` parameters first with no default.
- Endpoints are controller actions (issue #25). Give each one `[EndpointName("...")]`, the operation id that `schema.d.ts` keys on, and return `TypedResults` in a `Results<...>` union (or one result type such as `Ok<T>`), never `ActionResult<T>` or the helpers of `ControllerBase`. The document reads the responses from that return type.
- A status the return type cannot show gets an attribute from `ApiControllers.cs`: `[ProducesProblem(404)]` for the unknown tenant of a public controller, `[ProducesProblem(429)]` with a rate limit, `[ProducesValidationProblem]` for a body or query with validation attributes. A route that is not for the app gets `[ApiExplorerSettings(IgnoreApi = true)]`.
- A controller with a body has `[Consumes("application/json")]`. `ApiJson.SortDocument` sorts paths, tags and responses, so the order of controllers and attributes never changes the generated types.
- Query strings: a class with nullable properties, bound with `[FromQuery]`, as in `Api/ListQueries.cs`. `ApiJson.CamelCaseQueryNames` documents the names in camelCase.
- Do not expose `JsonElement` for anything but a JSON object. `ApiJson.DescribeJsonElement` maps it to `{type: object}`, which becomes `Record<string, unknown>` (`--empty-objects-unknown`). Use a typed list or record for anything else, like `List<Guid> FormTypeIds`.
- Return a named record from every endpoint, never an anonymous type.
- `NumberHandling` is `Strict`. Do not loosen it: the Web default turns every int into `integer | string`.
- `ContractTests.Openapi_document_schemas_are_typed_for_generated_clients` fails on an untyped schema, an `integer`/`string` union or an anonymous type.
