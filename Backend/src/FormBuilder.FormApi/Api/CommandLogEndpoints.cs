using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using FormBuilder.FormApi.Commands;
using FormBuilder.FormApi.Data;

namespace FormBuilder.FormApi.Api;

// The change history of owner edits (issue #26). CommandAudit writes it; this only reads.
public sealed class CommandLogQuery : ListQuery
{
    [SortField("at")] public string? Sort { get; init; }

    [AllowedValues(null, AuditEntity.FormType, AuditEntity.BatteryType, AuditEntity.Form, AuditEntity.Battery,
        ErrorMessage = "Entity is one of: form_type, battery_type, form, battery.")]
    public string? Entity { get; init; }

    public Guid? EntityId { get; init; }
    public Guid? UserId { get; init; }
}

/// <summary>Exists: the row is still there, so the page can link to it.</summary>
public record CommandLogDto(
    Guid Id, DateTime At, Guid UserId, string Command, string Entity, Guid EntityId, string Action, string Label,
    Dictionary<string, FieldChange> Changes, bool Exists)
{
    public static CommandLogDto From(CommandLogRow r) => new(
        r.Entry.Id, r.Entry.At, r.Entry.UserId, r.Entry.Command, r.Entry.Entity, r.Entry.EntityId, r.Entry.Action, r.Entry.Label,
        JsonSerializer.Deserialize<Dictionary<string, FieldChange>>(r.Entry.ChangesJson, FieldChange.Json) ?? [], r.Exists);
}

// A class with init properties, not a positional record: EF sorts through a member initializer only.
public sealed class CommandLogRow
{
    public required CommandLogEntry Entry { get; init; }
    public bool Exists { get; init; }
}

public static class CommandLogEndpoints
{
    public static void MapCommandLogEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/command-log", async ([AsParameters] CommandLogQuery query, ClaimsPrincipal user, TenantDbContext db) =>
            await Rows(db, db.CommandLog.AsNoTracking().OwnedBy(user).Filter(query)).Sort(query).ToPageAsync(query, CommandLogDto.From))
            .WithTags("Change history")
            .WithName("ListCommandLog")
            .ProducesValidationProblem();
    }

    public static IQueryable<CommandLogEntry> OwnedBy(this IQueryable<CommandLogEntry> q, ClaimsPrincipal user)
    {
        var id = user.TenantId();
        return q.Where(x => x.TenantId == id);
    }

    private static IQueryable<CommandLogEntry> Filter(this IQueryable<CommandLogEntry> q, CommandLogQuery query)
    {
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = Paging.Contains(query.Search);
            q = q.Where(x => EF.Functions.ILike(x.Label, pattern, @"\"));
        }
        if (query.Entity is { } entity) q = q.Where(x => x.Entity == entity);
        if (query.EntityId is { } entityId) q = q.Where(x => x.EntityId == entityId);
        if (query.UserId is { } userId) q = q.Where(x => x.UserId == userId);
        return q;
    }

    // One SQL query: each row with an EXISTS on its own table.
    private static IQueryable<CommandLogRow> Rows(TenantDbContext db, IQueryable<CommandLogEntry> q) =>
        q.Select(x => new CommandLogRow
        {
            Entry = x,
            Exists = x.Entity == AuditEntity.FormType ? db.FormTypes.Any(t => t.Id == x.EntityId)
                : x.Entity == AuditEntity.BatteryType ? db.BatteryTypes.Any(t => t.Id == x.EntityId)
                : x.Entity == AuditEntity.Form ? db.Forms.Any(t => t.Id == x.EntityId)
                : db.Batteries.Any(t => t.Id == x.EntityId),
        });

    // The ids are version 7, so they break a tie in time order.
    private static IOrderedQueryable<CommandLogRow> Sort(this IQueryable<CommandLogRow> q, CommandLogQuery query)
    {
        var (_, desc) = Paging.Parse(query.Sort ?? "-at");
        return q.SortBy(x => x.Entry.At, desc).ThenSortBy(x => x.Entry.Id, desc);
    }
}
