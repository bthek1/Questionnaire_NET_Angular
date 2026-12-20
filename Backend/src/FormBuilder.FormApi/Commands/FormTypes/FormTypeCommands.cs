using System.Security.Claims;
using System.Text.Json;
using FormBuilder.FormApi.Api;
using FormBuilder.FormApi.Data;
using Microsoft.EntityFrameworkCore;

namespace FormBuilder.FormApi.Commands.FormTypes;

public sealed record CreateFormType(string Title, JsonElement? FormJson, bool? IsPublic, ClaimsPrincipal User) : ICommand<FormTypeDto>, IAuditedCommand
{
    public ClaimsPrincipal? Editor => User;
    public string Entity => AuditEntity.FormType;
}

public sealed class CreateFormTypeHandler(TenantDbContext db) : ICommandHandler<CreateFormType, FormTypeDto>
{
    public async Task<CommandResult<FormTypeDto>> Handle(CreateFormType c, CancellationToken ct)
    {
        var type = new FormType
        {
            Title = c.Title.Trim(),
            FormJson = RequestText.Json(c.FormJson, "{}"),
            IsPublic = c.IsPublic ?? true,
            TenantId = c.User.TenantId(),
        };
        db.Add(type);
        await db.SaveChangesAsync(ct);
        return FormTypeDto.From(type);
    }
}

/// <summary>Null means unchanged.</summary>
public sealed record UpdateFormType(Guid Id, string? Title, JsonElement? FormJson, bool? IsPublic, ClaimsPrincipal User) : ICommand<FormTypeDto>, IAuditedCommand
{
    public ClaimsPrincipal? Editor => User;
    public string Entity => AuditEntity.FormType;
}

public sealed class UpdateFormTypeHandler(TenantDbContext db) : ICommandHandler<UpdateFormType, FormTypeDto>
{
    public async Task<CommandResult<FormTypeDto>> Handle(UpdateFormType c, CancellationToken ct)
    {
        var type = await db.FormTypes.OwnedBy(c.User).FirstOrDefaultAsync(x => x.Id == c.Id, ct);
        if (type is null) return new CommandResult<FormTypeDto>.NotFound("Form type");

        if (c.Title is not null) type.Title = c.Title.Trim();
        type.FormJson = RequestText.Json(c.FormJson, type.FormJson);
        type.IsPublic = c.IsPublic ?? type.IsPublic;
        await db.SaveChangesAsync(ct);
        return FormTypeDto.From(type);
    }
}

public sealed record DeleteFormType(Guid Id, ClaimsPrincipal User) : ICommand<Unit>, IAuditedCommand
{
    public ClaimsPrincipal? Editor => User;
    public string Entity => AuditEntity.FormType;
    public Guid? DeletedId => Id;
}

public sealed class DeleteFormTypeHandler(TenantDbContext db) : ICommandHandler<DeleteFormType, Unit>
{
    public async Task<CommandResult<Unit>> Handle(DeleteFormType c, CancellationToken ct) =>
        await db.FormTypes.OwnedBy(c.User).Where(x => x.Id == c.Id).ExecuteDeleteAsync(ct) == 0
            ? new CommandResult<Unit>.NotFound("Form type")
            : new Unit();
}
