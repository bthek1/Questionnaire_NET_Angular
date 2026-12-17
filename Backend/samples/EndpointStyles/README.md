# Endpoint styles

The same two endpoints, `GET` and `PATCH /battery-types/{id}`, written in the four common .NET endpoint styles. The original is the Minimal API in [BatteryEndpoints.cs](../../src/FormBuilder.FormApi/Api/BatteryEndpoints.cs) (`GetBatteryType` and `UpdateBatteryType`). The context is in [design-patterns-and-packages.md](../../../Docs/design-patterns-and-packages.md).

This project is a teaching sample. It is not in `FormBuilder.slnx`, the API does not map it, and the test suite does not run it. It reuses the API's `TenantDbContext`, `OwnedBy`, `BatteryTypeDto` and `ApiResults`. Every sample keeps the API's contract: the same JSON, problem details, `errors` keys and 404 for another tenant's row.

```bash
dotnet build Backend/samples/EndpointStyles   # checks that every sample compiles
```

## The four styles

| Style | Files | Code lines | Where the parts live |
|---|---|---|---|
| Minimal API (the original) | 1 shared file | about 22 for both endpoints | Lambdas in `MapBatteryTypeEndpoints` |
| [Controller](Controllers/) | 2 | 50 | One class per resource. Routes and response types in attributes. `[ApiController]` validates before the action runs |
| [REPR with FastEndpoints](Repr/) | 3 | 87 | One class per endpoint: `Configure()` and `ExecuteAsync`. One request class per endpoint, and a FluentValidation validator for each |
| [CQRS with a mediator](Cqrs/) | 4 | 132, of which about 45 are the mediator | Thin endpoints that send a query or command. Handlers return an `Outcome`, not HTTP. `LoggingBehavior` wraps every handler |
| [Vertical slices](VerticalSlices/) | 3 | 65 | One static class per feature, holding its route, request, response and handler. Each slice owns its response type |

All four share [BatteryTypeRules.cs](Shared/BatteryTypeRules.cs): the form type check and the PATCH rule (null means unchanged).

## What each one costs here

These are the findings from writing the samples, not general claims.

- **Controller.** MVC has its own JSON options and its own validation key naming. The sample needs `AddJsonOptions(ApiJson.Configure)` and `SystemTextJsonValidationMetadataProvider`; without them, dates and `errors` keys would differ from the rest of the API. The response types are attributes that the compiler does not check against the code. The Minimal API gets them from the `Results<...>` return type instead.
- **REPR.** FastEndpoints validates with FluentValidation, so the `[NotBlank, MaxLength]` attributes become rules in a validator. Its default error body is a list of `{ name, reason }`. The Angular app reads a map from field to messages (`problemMessage` in `api/http.ts`), so `ReprSetup` rebuilds that map. It also has its own JSON options.
- **CQRS.** It is the most code, and in this app it buys one thing: `LoggingBehavior` runs around every handler without any endpoint knowing. Handlers that return an `Outcome` could also run from a RabbitMQ consumer or the CLI. `Mediator.cs` shows that the core of MediatR is a dictionary lookup and a chain of closures. MediatR 13 and later need a commercial licence key; 12.5 is the last Apache-licensed version.
- **Vertical slices.** These are the closest to the current code: a Minimal API with a named handler in its own file. The slice selects only its own columns. One catch: the `AddValidation()` source generator only sees the endpoints of the compilation that calls it, so this assembly calls it again. The generated resolver (`obj/.../ValidatableInfoResolver.g.cs`) lists `UpdateBatteryType.Request`.

## Try them against the dev database

This project references the API, so the API cannot reference it back. To run a style, copy it into the API on a branch:

1. Copy `Shared/`, `EndpointStyleSamples.cs` and the folders of the styles you want into `src/FormBuilder.FormApi/Samples/`. Delete the lines of the other styles from `EndpointStyleSamples.cs`. For REPR, also add the `FastEndpoints` 9.0.0 package to `FormBuilder.FormApi.csproj`.
2. In `Program.cs`, call `builder.Services.AddEndpointStyleSamples();` before `Build()`, and `app.MapEndpointStyleSamples();` after `app.UseCurrentTenant();`.
3. Sign in on the app. With the same cookie, call `GET /api/samples/{controller|repr|cqrs|slices}/battery-types/{id}`, then the `PATCH`.

`just api-types-check` will then report the new routes as drift, which is expected. Do not commit that change.
