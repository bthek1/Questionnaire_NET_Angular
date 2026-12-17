using System.Security.Claims;
using EndpointStyles.Shared;
using FormBuilder.FormApi.Api;
using FormBuilder.FormApi.Data;
using Microsoft.EntityFrameworkCore;

namespace EndpointStyles.Cqrs;

// Handlers know nothing of HTTP. They return an outcome, and the endpoint turns it into a
// status code. That is what lets the same handler run from a queue consumer or a CLI command.
public abstract record Outcome<T>
{
    public sealed record Done(T Value) : Outcome<T>;
    public sealed record Missing : Outcome<T>;
    public sealed record Invalid(string Field, string[] Messages) : Outcome<T>;
}

// The user travels in the request: it decides which rows the handler may see.
public sealed record GetBatteryTypeQuery(Guid Id, ClaimsPrincipal User) : IQuery<Outcome<BatteryTypeDto>>;

public sealed class GetBatteryTypeHandler(TenantDbContext db) : IRequestHandler<GetBatteryTypeQuery, Outcome<BatteryTypeDto>>
{
    public async Task<Outcome<BatteryTypeDto>> Handle(GetBatteryTypeQuery q, CancellationToken ct) =>
        await db.BatteryTypes.AsNoTracking().OwnedBy(q.User).FirstOrDefaultAsync(x => x.Id == q.Id, ct) is { } type
            ? new Outcome<BatteryTypeDto>.Done(BatteryTypeDto.From(type))
            : new Outcome<BatteryTypeDto>.Missing();
}

public sealed record UpdateBatteryTypeCommand(
    Guid Id, string? Title, string? Description, List<Guid>? FormTypeIds, ClaimsPrincipal User) : ICommand<Outcome<BatteryTypeDto>>;

public sealed class UpdateBatteryTypeHandler(TenantDbContext db) : IRequestHandler<UpdateBatteryTypeCommand, Outcome<BatteryTypeDto>>
{
    public async Task<Outcome<BatteryTypeDto>> Handle(UpdateBatteryTypeCommand c, CancellationToken ct)
    {
        var type = await db.BatteryTypes.OwnedBy(c.User).FirstOrDefaultAsync(x => x.Id == c.Id, ct);
        if (type is null) return new Outcome<BatteryTypeDto>.Missing();
        if (await BatteryTypeRules.MissingFormTypes(c.FormTypeIds, c.User, db, ct) is { Length: > 0 } errors)
            return new Outcome<BatteryTypeDto>.Invalid("formTypeIds", errors);

        BatteryTypeRules.Apply(type, c.Title, c.Description, c.FormTypeIds);
        await db.SaveChangesAsync(ct);
        return new Outcome<BatteryTypeDto>.Done(BatteryTypeDto.From(type));
    }
}
