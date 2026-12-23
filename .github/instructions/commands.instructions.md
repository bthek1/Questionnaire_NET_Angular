---
applyTo: "Backend/src/FormBuilder.FormApi/Commands/**,Backend/src/FormBuilder.FormApi/Api/**"
description: "Use when adding or changing a write of FormApi: a command, its handler, or an endpoint that dispatches one."
---

# Write commands

Every write of FormApi is a command and a handler. The design, the pieces and the tests are in [Backend/README.md](../../Backend/README.md#write-commands). To add one, use [add-command.prompt.md](../prompts/add-command.prompt.md).

## Rules

- **An endpoint never writes.** It builds a command, calls `commands.Send(...)` and maps the result with `ToHttp`, `ToHttpOrProblem`, `ToHttpOrInvalid` or `OrThrow`. `EndpointWriteTests` fails on any EF Core write in `Api/`.
- **Reads stay in the endpoints.** Do not add query objects or a query dispatcher.
- **Keep the endpoint's `Results<...>` union.** OpenAPI and `schema.d.ts` are built from it. Changing a write must leave `just api-types-check` without a diff, unless the contract is meant to change.
- **A handler knows nothing of HTTP.** It returns a `CommandResult<T>`. Its `NotFound`, `Conflict`, `BadRequest` and `Invalid` texts are what the frontend shows: keep them exact, and keep the order of the checks, because the order decides which problem a request gets.
- **Scope in the handler.** Load rows with `OwnedBy(user)`, `PublicIn(tenant)` or `ReachableIn(tenant, user)` ([auth.instructions.md](auth.instructions.md)). A command carries the caller: the `ClaimsPrincipal`, the tenant id, or a `Creator`.
- **Side effects in order.** Commit, then `IFormSignals.Publish` ([live-updates.instructions.md](live-updates.instructions.md)). An outbox row goes in the same statement as the change ([messaging.instructions.md](messaging.instructions.md)). A handler opens its own transaction or row lock, except that an audited command already runs in the transaction of `CommandAudit`: join it when `db.Database.CurrentTransaction` is set (see `CreateBattery`).
- **No cancellation token from the endpoint.** A write that has started finishes when the browser goes away.
- **Do not register a handler.** `CommandModule` (`Commands/Dispatch/CommandModule.cs`) finds every `ICommandHandler<,>` by scanning. Write exactly one per command; `CommandTests` checks it.
- **Every write is audited.** Implement `IAuditedCommand` (`Editor`, `Entity`, and `DeletedId` for an `ExecuteDeleteAsync`). `Editor` is null for a write that a visitor makes on the public page; the row then gets `visitor_id`. `CommandLogTests.Every_command_writes_a_row` fails otherwise. Only the hot paths `AppendRespondentCommands` and `SubmitForm` (`ISelfLoggedCommand`) write their rows in their own SQL statement. Never write to `command_log` from any other handler, and never put answers or metrics in a value: add a new field to `AuditFields.Values` only when it is small and holds no respondent data ([Backend/README.md](../../Backend/README.md#change-history)).
- **Cross-cutting code is a behaviour** (`ICommandBehavior<TCommand, T>`, registered with `RegisterGeneric` in `CommandModule`, the outermost first), not code in each handler.
- **Do not add MediatR.** Version 13 and later need a commercial licence key. The dispatcher is about 50 lines in `Commands/Dispatch/CommandDispatcher.cs`.
