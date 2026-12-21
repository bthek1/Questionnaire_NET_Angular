---
description: "Add a write to FormApi as a command, its handler and the endpoint that dispatches it, with tests"
argument-hint: "Command name and route, e.g. ArchiveForm PATCH /api/forms/{id}/archive"
agent: "agent"
---

Add a write command: **$args**

Follow [commands.instructions.md](../instructions/commands.instructions.md). The pieces are described in [Backend/README.md](../../Backend/README.md#write-commands).

## Steps

1. **Request**: if the endpoint takes a body, add a request record to `Backend/src/FormBuilder.FormApi/Api/Requests.cs` with its `[Required]`, `[MaxLength]` and `[NotBlank]` attributes. `[ApiController]` checks it before the action runs.

2. **Command and handler**: in `Backend/src/FormBuilder.FormApi/Commands/<Model>/`, next to the other commands of the model (`FormCommands.cs`, `BatteryCommands.cs`, ...), or in its own file when it is large (`SubmitForm.cs`):
   ```csharp
   public sealed record ArchiveForm(Guid Id, ClaimsPrincipal User) : ICommand<FormDto>;

   public sealed class ArchiveFormHandler(TenantDbContext db) : ICommandHandler<ArchiveForm, FormDto>
   {
       public async Task<CommandResult<FormDto>> Handle(ArchiveForm c, CancellationToken ct)
       {
           var form = await db.Forms.OwnedBy(c.User).FirstOrDefaultAsync(x => x.Id == c.Id, ct);
           if (form is null) return new CommandResult<FormDto>.NotFound("Form");
           // ... change it
           await db.SaveChangesAsync(ct);
           return FormDto.From(form);
       }
   }
   ```
   - An owner write implements `IAuditedCommand` too, so it appears in the change history:
     ```csharp
     public sealed record ArchiveForm(Guid Id, ClaimsPrincipal User) : ICommand<FormDto>, IAuditedCommand
     {
         public ClaimsPrincipal? Editor => User;
         public string Entity => AuditEntity.Form;
     }
     ```
     A set-based delete adds `public Guid? DeletedId => Id;`. A write that only visitors make goes on `VisitorCommands` in `CommandLogTests` instead.
   - A command that returns nothing is an `ICommand<Unit>`; return `new Unit()`.
   - A write that the owner and the public page both make takes a `Creator`.
   - Signals go after the commit; an outbox row goes in the same SQL statement.

3. **Register** the handler in `AddCommands()` (`Commands/Dispatch/CommandSetup.cs`).

4. **Endpoint**: an action in the controller of the route (`Api/Controllers/FormsController.cs`; see [add-endpoint.prompt.md](add-endpoint.prompt.md)). It takes `CommandDispatcher commands`, not `TenantDbContext`, and maps the result into its union:
   ```csharp
   [HttpPatch("{id:guid}/archive")]
   [EndpointName("ArchiveForm")]
   [ProducesProblem(StatusCodes.Status404NotFound)]
   public async Task<Results<Ok<FormDto>, ProblemHttpResult>> Archive(Guid id, CommandDispatcher commands) =>
       (await commands.Send(new ArchiveForm(id, User))).ToHttpOrProblem(TypedResults.Ok);
   ```
   - `ToHttp` for `Results<TOk, ProblemHttpResult, ValidationProblem>`, `ToHttpOrProblem` without a validation problem, `ToHttpOrInvalid` without other problems, `OrThrow` for a command that cannot fail.
   - A new public or anonymous endpoint follows [auth.instructions.md](../instructions/auth.instructions.md): a `Public...Controller` under `api/tenants/{tenant:guid}/`, `[AllowAnonymous]`, `[EnableRateLimiting(...)]`, and the counts in `EndpointAuthTests`.

5. **Tests** in `Backend/tests/FormBuilder.Tests/`, in the file of the resource: the success case, every `CommandResult` case the handler returns with `AssertProblem` or `Errors` on the exact text, and another tenant's row (404). For an audited command, assert its `command_log` row in `CommandLogTests.cs` (exact `changes`, and no row on failure). A new route changes the API: run `just api-types`, then change the Angular service, its spec and the e2e seeds ([openapi-types.instructions.md](../instructions/openapi-types.instructions.md)).

6. **Verify**: run `just net-test` (`CommandTests` checks the registration and `EndpointWriteTests` that the endpoint does not write), `just api-types-check`, `just lint`, `just build` and `just test '--include=forms/src/app/{lib,api,ui,survey,builder}/**/*.spec.ts' '--include=forms/src/app/*.spec.ts'` (a full `just test` can be OOM-killed; see [AGENTS.md](../../AGENTS.md#testing)), and fix every error.
