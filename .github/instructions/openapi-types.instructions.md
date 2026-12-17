---
applyTo: 'Backend/src/FormBuilder.FormApi/Api/**,Backend/src/FormBuilder.AuthApi/*Endpoints.cs,Backend/openapi/**,Frontend/src/app/api/**,Frontend/src/app/types/**'
description: 'Use when changing an API DTO, request record or endpoint, or the frontend API types.'
---

# Generated API types

The OpenAPI documents of the two backend APIs are the single source of the frontend API types.

```
FormApi: Dtos.cs / Requests.cs --just api-types--> Backend/openapi/FormBuilder.FormApi.json --> Frontend/src/app/api/schema.d.ts      --+
AuthApi: *Endpoints.cs records  --just api-types--> Backend/openapi/FormBuilder.AuthApi.json --> Frontend/src/app/api/auth-schema.d.ts --+--> types/index.ts aliases
```

- Never edit `Backend/openapi/*.json`, `schema.d.ts` or `auth-schema.d.ts` by hand. Run `just api-types` after any DTO, request or endpoint change, and commit both files with the change.
- Drift fails in two places: the backend test `ContractTests.Openapi_document_matches_the_committed_file` (each document vs its API) and `just api-types-check` / the `api-types` workflow (each type file vs its document).
- `types/index.ts` holds only aliases: `export type Tag = Schemas['TagDto']` (FormApi), `AuthSchemas['...']` (AuthApi). Services take the request aliases (`CreateTagRequest`), not hand-written payload shapes.
- `dotnet build` does not write the document (`OpenApiGenerateDocumentsOnBuild` is false). Otherwise `dotnet test` would rebuild it and the drift test would always pass.

## Backend rules that keep the document accurate

- Request records: a parameter without a default is `required` in the schema. `[Required]` alone does not do that. Give every optional parameter `= null`, and keep `[Required]` parameters first with no default.
- Query strings: an `[AsParameters]` class with nullable properties, as in `Api/ListQueries.cs`. A record with validation attributes on its parameters makes the document generator throw. `ApiJson.CamelCaseQueryNames` documents the names in camelCase.
- Do not expose `JsonElement` for anything but a JSON object. `ApiJson.DescribeJsonElement` maps it to `{type: object}`, which becomes `Record<string, unknown>` (`--empty-objects-unknown`). Use a typed list or record for anything else, like `List<Guid> FormTypeIds`.
- Return a named record from every endpoint, never an anonymous type.
- `NumberHandling` is `Strict`. Do not loosen it: the Web default turns every int into `integer | string`.
- `ContractTests.Openapi_document_schemas_are_typed_for_generated_clients` fails on an untyped schema, an `integer`/`string` union or an anonymous type.
