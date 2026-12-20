using System.Security.Claims;
using FormBuilder.FormApi.Api;
using FormBuilder.FormApi.Data;
using Microsoft.EntityFrameworkCore;

namespace FormBuilder.FormApi.Commands.BatteryTypes;

// A battery type may list only the caller's own form types.

public sealed record CreateBatteryType(string Title, string? Description, List<Guid>? FormTypeIds, ClaimsPrincipal User)
    : ICommand<BatteryTypeDto>, IAuditedCommand
{
    public ClaimsPrincipal? Editor => User;
    public string Entity => AuditEntity.BatteryType;
}

public sealed class CreateBatteryTypeHandler(TenantDbContext db) : ICommandHandler<CreateBatteryType, BatteryTypeDto>
{
    public async Task<CommandResult<BatteryTypeDto>> Handle(CreateBatteryType c, CancellationToken ct)
    {
        if (c.FormTypeIds is not null && await FormTypeChecks.Missing(c.FormTypeIds, db.FormTypes.OwnedBy(c.User), ct) is { Length: > 0 } errors)
            return new CommandResult<BatteryTypeDto>.Invalid("formTypeIds", errors);

        var type = new BatteryType
        {
            Title = c.Title.Trim(),
            Description = RequestText.BlankToNull(c.Description),
            FormTypeIds = c.FormTypeIds ?? [],
            TenantId = c.User.TenantId(),
        };
        db.Add(type);
        await db.SaveChangesAsync(ct);
        return BatteryTypeDto.From(type);
    }
}

/// <summary>Null means unchanged; a blank Description clears it.</summary>
public sealed record UpdateBatteryType(Guid Id, string? Title, string? Description, List<Guid>? FormTypeIds, ClaimsPrincipal User)
    : ICommand<BatteryTypeDto>, IAuditedCommand
{
    public ClaimsPrincipal? Editor => User;
    public string Entity => AuditEntity.BatteryType;
}

public sealed class UpdateBatteryTypeHandler(TenantDbContext db) : ICommandHandler<UpdateBatteryType, BatteryTypeDto>
{
    public async Task<CommandResult<BatteryTypeDto>> Handle(UpdateBatteryType c, CancellationToken ct)
    {
        var type = await db.BatteryTypes.OwnedBy(c.User).FirstOrDefaultAsync(x => x.Id == c.Id, ct);
        if (type is null) return new CommandResult<BatteryTypeDto>.NotFound("Battery type");
        if (c.FormTypeIds is not null && await FormTypeChecks.Missing(c.FormTypeIds, db.FormTypes.OwnedBy(c.User), ct) is { Length: > 0 } errors)
            return new CommandResult<BatteryTypeDto>.Invalid("formTypeIds", errors);

        if (c.Title is not null) type.Title = c.Title.Trim();
        if (c.Description is not null) type.Description = RequestText.BlankToNull(c.Description);
        if (c.FormTypeIds is not null) type.FormTypeIds = c.FormTypeIds;
        await db.SaveChangesAsync(ct);
        return BatteryTypeDto.From(type);
    }
}

public sealed record DeleteBatteryType(Guid Id, ClaimsPrincipal User) : ICommand<Unit>, IAuditedCommand
{
    public ClaimsPrincipal? Editor => User;
    public string Entity => AuditEntity.BatteryType;
    public Guid? DeletedId => Id;
}

public sealed class DeleteBatteryTypeHandler(TenantDbContext db) : ICommandHandler<DeleteBatteryType, Unit>
{
    public async Task<CommandResult<Unit>> Handle(DeleteBatteryType c, CancellationToken ct) =>
        await db.BatteryTypes.OwnedBy(c.User).Where(x => x.Id == c.Id).ExecuteDeleteAsync(ct) == 0
            ? new CommandResult<Unit>.NotFound("Battery type")
            : new Unit();
}
