using System.Diagnostics;
using System.Security.Claims;
using FormBuilder.FormApi.Api;
using FormBuilder.FormApi.Data;
using Microsoft.EntityFrameworkCore;

namespace FormBuilder.FormApi.Commands.Batteries;

/// <summary>Creates the battery plus one form per type id, in order, all or nothing.</summary>
public sealed record CreateBattery(Guid BatteryTypeId, string? Name, Creator By) : ICommand<BatteryDto>, IAuditedCommand
{
    public ClaimsPrincipal? Editor => (By as Creator.Owner)?.User;
    public string Entity => AuditEntity.Battery;
}

public sealed class CreateBatteryHandler(TenantDbContext db) : ICommandHandler<CreateBattery, BatteryDto>
{
    public async Task<CommandResult<BatteryDto>> Handle(CreateBattery c, CancellationToken ct)
    {
        // A visitor may use a battery type whose form types are all public.
        var allowed = c.By switch
        {
            Creator.Owner owner => db.BatteryTypes.OwnedBy(owner.User),
            Creator.Visitor visitor => db.BatteryTypes.PublicIn(visitor.TenantId, db),
            _ => throw new UnreachableException(),
        };
        var byVisitor = c.By is Creator.Visitor;

        var batteryType = await allowed.AsNoTracking().FirstOrDefaultAsync(x => x.Id == c.BatteryTypeId, ct);
        if (batteryType is null)
            return new CommandResult<BatteryDto>.Invalid("batteryTypeId", [$"Battery type \"{c.BatteryTypeId}\" does not exist."]);

        var slotTypeIds = batteryType.FormTypeIds;
        if (byVisitor && slotTypeIds.Count == 0)
            return new CommandResult<BatteryDto>.Invalid("batteryTypeId", ["This battery type has no forms yet."]);
        var errors = await FormTypeChecks.Missing(slotTypeIds, db.FormTypes.Where(x => x.TenantId == batteryType.TenantId), ct);
        if (errors.Length > 0) return new CommandResult<BatteryDto>.Invalid("formTypeIds", errors);

        // An owner's create already runs in the transaction of CommandAudit.
        await using var tx = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        var battery = new Battery { BatteryTypeId = batteryType.Id, Name = c.Name?.Trim() ?? "" };
        db.Add(battery);
        for (var i = 0; i < slotTypeIds.Count; i++)
        {
            db.Add(new Form { FormTypeId = slotTypeIds[i], Battery = battery, BatteryOrder = i, CreatedByVisitor = byVisitor });
        }
        await db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);

        // One SQL query: battery, its type, its slots and each slot's type.
        var created = await db.Batteries.AsNoTracking()
            .Include(x => x.BatteryType)
            .Include(x => x.Forms).ThenInclude(x => x.FormType)
            .SingleAsync(x => x.Id == battery.Id, ct);
        return BatteryDto.From(created);
    }
}

public sealed record DeleteBattery(Guid Id, ClaimsPrincipal User) : ICommand<Unit>, IAuditedCommand
{
    public ClaimsPrincipal? Editor => User;
    public string Entity => AuditEntity.Battery;
    public Guid? DeletedId => Id;
}

public sealed class DeleteBatteryHandler(TenantDbContext db) : ICommandHandler<DeleteBattery, Unit>
{
    public async Task<CommandResult<Unit>> Handle(DeleteBattery c, CancellationToken ct) =>
        await db.Batteries.OwnedBy(c.User).Where(x => x.Id == c.Id).ExecuteDeleteAsync(ct) == 0
            ? new CommandResult<Unit>.NotFound("Battery")
            : new Unit();
}

/// <summary>As RenameFormByToken: only a battery that a visitor created, until it is complete.</summary>
public sealed record RenameBatteryByToken(Guid Token, string? Name, Guid TenantId, ClaimsPrincipal User) : ICommand<BatteryDto>, IAuditedCommand
{
    public ClaimsPrincipal? Editor => null;
    public string Entity => AuditEntity.Battery;
}

public sealed class RenameBatteryByTokenHandler(TenantDbContext db) : ICommandHandler<RenameBatteryByToken, BatteryDto>
{
    public async Task<CommandResult<BatteryDto>> Handle(RenameBatteryByToken c, CancellationToken ct)
    {
        var b = await db.Batteries.Include(x => x.BatteryType).Include(x => x.Forms).ThenInclude(x => x.FormType).ReachableIn(c.TenantId, c.User)
            .FirstOrDefaultAsync(x => x.ShareToken == c.Token && x.Forms.Any(f => f.CreatedByVisitor), ct);
        if (b is null) return new CommandResult<BatteryDto>.NotFound("Battery");
        if (b.Forms.All(f => f.SubmittedAt is not null)) return new CommandResult<BatteryDto>.Conflict("This battery is already complete.");

        b.Name = c.Name?.Trim() ?? b.Name;
        await db.SaveChangesAsync(ct);
        return BatteryDto.From(b);
    }
}
