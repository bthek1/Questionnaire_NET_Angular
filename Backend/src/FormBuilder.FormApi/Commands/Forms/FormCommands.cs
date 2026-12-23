using System.Diagnostics;
using System.Security.Claims;
using System.Text.Json;
using FormBuilder.FormApi.Api;
using FormBuilder.FormApi.Data;
using Microsoft.EntityFrameworkCore;

namespace FormBuilder.FormApi.Commands.Forms;

/// <summary>A visitor creates a form of a public type. It belongs to the owner of the type.</summary>
public sealed record CreateForm(Guid FormTypeId, string? Name, JsonElement? Answers, JsonElement? Metrics, Creator By) : ICommand<FormDto>, IAuditedCommand
{
    public ClaimsPrincipal? Editor => (By as Creator.Owner)?.User;
    public string Entity => AuditEntity.Form;
}

public sealed class CreateFormHandler(TenantDbContext db) : ICommandHandler<CreateForm, FormDto>
{
    public async Task<CommandResult<FormDto>> Handle(CreateForm c, CancellationToken ct)
    {
        var allowed = c.By switch
        {
            Creator.Owner owner => db.FormTypes.OwnedBy(owner.User),
            Creator.Visitor visitor => db.FormTypes.PublicIn(visitor.TenantId),
            _ => throw new UnreachableException(),
        };
        if (await FormRules.MissingType(c.FormTypeId, allowed, ct) is { } missing) return missing;

        var form = new Form
        {
            FormTypeId = c.FormTypeId,
            Name = c.Name?.Trim() ?? "",
            AnswersJson = RequestText.Json(c.Answers, "{}"),
            MetricsJson = RequestText.Json(c.Metrics, "{}"),
            CreatedByVisitor = c.By is Creator.Visitor,
        };
        db.Add(form);
        await db.SaveChangesAsync(ct);
        return FormDto.From(await FormRules.WithType(db).SingleAsync(x => x.Id == form.Id, ct));
    }
}

/// <summary>Null means unchanged.</summary>
public sealed record UpdateForm(Guid Id, Guid? FormTypeId, string? Name, JsonElement? Answers, JsonElement? Metrics, ClaimsPrincipal User) : ICommand<FormDto>, IAuditedCommand
{
    public ClaimsPrincipal? Editor => User;
    public string Entity => AuditEntity.Form;
}

public sealed class UpdateFormHandler(TenantDbContext db) : ICommandHandler<UpdateForm, FormDto>
{
    public async Task<CommandResult<FormDto>> Handle(UpdateForm c, CancellationToken ct)
    {
        var form = await db.Forms.OwnedBy(c.User).FirstOrDefaultAsync(x => x.Id == c.Id, ct);
        if (form is null) return new CommandResult<FormDto>.NotFound("Form");
        if (c.FormTypeId is { } typeId && await FormRules.MissingType(typeId, db.FormTypes.OwnedBy(c.User), ct) is { } missing) return missing;

        form.FormTypeId = c.FormTypeId ?? form.FormTypeId;
        form.Name = c.Name?.Trim() ?? form.Name;
        form.AnswersJson = RequestText.Json(c.Answers, form.AnswersJson);
        form.MetricsJson = RequestText.Json(c.Metrics, form.MetricsJson);
        await db.SaveChangesAsync(ct);
        return FormDto.From(await FormRules.WithType(db).SingleAsync(x => x.Id == c.Id, ct));
    }
}

public sealed record DeleteForm(Guid Id, ClaimsPrincipal User) : ICommand<Unit>, IAuditedCommand
{
    public ClaimsPrincipal? Editor => User;
    public string Entity => AuditEntity.Form;
    public Guid? DeletedId => Id;
}

public sealed class DeleteFormHandler(TenantDbContext db) : ICommandHandler<DeleteForm, Unit>
{
    public async Task<CommandResult<Unit>> Handle(DeleteForm c, CancellationToken ct) =>
        await db.Forms.OwnedBy(c.User).Where(x => x.Id == c.Id).ExecuteDeleteAsync(ct) == 0
            ? new CommandResult<Unit>.NotFound("Form")
            : new Unit();
}

/// <summary>
/// A visitor renames the form they created on the public page. The token of an owner's form
/// cannot: its respondent was asked to answer, not to change the owner's list.
/// </summary>
public sealed record RenameFormByToken(Guid Token, string? Name, Guid TenantId, ClaimsPrincipal User) : ICommand<FormDto>, IAuditedCommand
{
    // A visitor also when signed in: the public page acts for the browser, not the account.
    public ClaimsPrincipal? Editor => null;
    public string Entity => AuditEntity.Form;
}

public sealed class RenameFormByTokenHandler(TenantDbContext db) : ICommandHandler<RenameFormByToken, FormDto>
{
    public async Task<CommandResult<FormDto>> Handle(RenameFormByToken c, CancellationToken ct)
    {
        var form = await db.Forms.Include(x => x.FormType).ReachableIn(c.TenantId, c.User)
            .FirstOrDefaultAsync(x => x.ShareToken == c.Token && x.CreatedByVisitor, ct);
        if (form is null) return new CommandResult<FormDto>.NotFound("Form");
        if (form.SubmittedAt is not null) return new CommandResult<FormDto>.Conflict("This form was already submitted.");

        form.Name = c.Name?.Trim() ?? form.Name;
        await db.SaveChangesAsync(ct);
        return FormDto.From(form);
    }
}

public static class FormRules
{
    public static IQueryable<Form> WithType(TenantDbContext db) =>
        db.Forms.AsNoTracking().Include(x => x.FormType);

    // Another owner's type reads as missing.
    public static async Task<CommandResult<FormDto>.Invalid?> MissingType(Guid typeId, IQueryable<FormType> allowed, CancellationToken ct) =>
        await allowed.AnyAsync(x => x.Id == typeId, ct)
            ? null
            : new CommandResult<FormDto>.Invalid("formTypeId", [$"Form type \"{typeId}\" does not exist."]);
}
