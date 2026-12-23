using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using FormBuilder.FormApi.Commands;
using FormBuilder.FormApi.Data;

namespace FormBuilder.FormApi.Api;

// The change history (issue #26): owner edits, visitor writes and respondent commands (issue #31).
// CommandAudit, AppendFormEvents and SubmitForm write it; this only reads.
public sealed class CommandLogQuery : ListQuery
{
    [SortField("at")] public string? Sort { get; init; }

    [AllowedValues(null, AuditEntity.FormType, AuditEntity.BatteryType, AuditEntity.Form, AuditEntity.Battery,
        ErrorMessage = "Entity is one of: form_type, battery_type, form, battery.")]
    public string? Entity { get; init; }

    public Guid? EntityId { get; init; }
    public Guid? UserId { get; init; }

    [AllowedValues(null, CommandLogKind.Owner, CommandLogKind.Visitor, CommandLogKind.Respondent,
        ErrorMessage = "Kind is one of: owner, visitor, respondent.")]
    public string? Kind { get; init; }
}

/// <summary>Who wrote a row: a user of the tenant, a visitor on the public page, or a respondent's answer log.</summary>
public static class CommandLogKind
{
    public const string Owner = "owner";
    public const string Visitor = "visitor";
    public const string Respondent = "respondent";
}

/// <summary>
/// Exists: the row is still there, so the page can link to it. UserId is null for a visitor or a
/// respondent; Visitor is then the short code of the browser (VisitorIdentity.Code), never the raw
/// id. A respondent row never carries its payload: that holds the answers.
/// </summary>
public record CommandLogDto(
    Guid Id, DateTime At, Guid? UserId, string? Visitor, string Command, string Entity, Guid EntityId, string Action, string Label,
    Dictionary<string, FieldChange> Changes, bool Exists)
{
    public static CommandLogDto From(CommandLogRow r) => new(
        r.Entry.Id, r.Entry.At, r.Entry.UserId, VisitorIdentity.Code(r.Entry.TenantId, r.Entry.VisitorId), r.Entry.Command,
        r.Entry.Entity, r.Entry.EntityId, r.Entry.Action, r.Entry.Label,
        JsonSerializer.Deserialize<Dictionary<string, FieldChange>>(r.Entry.ChangesJson, FieldChange.Json) ?? [], r.Exists);
}

// A class with init properties, not a positional record: EF sorts through a member initializer only.
public sealed class CommandLogRow
{
    public required CommandLogEntry Entry { get; init; }
    public bool Exists { get; init; }
}

[ApiController]
[Route("api/command-log")]
[Tags("Change history")]
public sealed class CommandLogController : ControllerBase
{
    [HttpGet]
    [EndpointName("ListCommandLog")]
    [ProducesValidationProblem]
    public async Task<Ok<PagedDto<CommandLogDto>>> List([FromQuery] CommandLogQuery query, TenantDbContext db) =>
        TypedResults.Ok(await CommandLogQueries.Rows(db, db.CommandLog.AsNoTracking().OwnedBy(User).Filter(query)).Sort(query).ToPageAsync(query, CommandLogDto.From));
}

public static class CommandLogQueries
{
    public static IQueryable<CommandLogEntry> OwnedBy(this IQueryable<CommandLogEntry> q, ClaimsPrincipal user)
    {
        var id = user.TenantId();
        return q.Where(x => x.TenantId == id);
    }

    public static IQueryable<CommandLogEntry> Filter(this IQueryable<CommandLogEntry> q, CommandLogQuery query)
    {
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = Paging.Contains(query.Search);
            q = q.Where(x => EF.Functions.ILike(x.Label, pattern, @"\"));
        }
        if (query.Entity is { } entity) q = q.Where(x => x.Entity == entity);
        if (query.EntityId is { } entityId) q = q.Where(x => x.EntityId == entityId);
        if (query.UserId is { } userId) q = q.Where(x => x.UserId == userId);
        // Owner edits by default: the respondent rows outnumber them by far.
        q = (query.Kind ?? CommandLogKind.Owner) switch
        {
            CommandLogKind.Visitor => q.Where(x => x.UserId == null && x.Seq == null),
            CommandLogKind.Respondent => q.Where(x => x.Seq != null),
            _ => q.Where(x => x.UserId != null),
        };
        return q;
    }

    // One SQL query: each row with an EXISTS on its own table.
    public static IQueryable<CommandLogRow> Rows(TenantDbContext db, IQueryable<CommandLogEntry> q) =>
        q.Select(x => new CommandLogRow
        {
            Entry = x,
            Exists = x.Entity == AuditEntity.FormType ? db.FormTypes.Any(t => t.Id == x.EntityId)
                : x.Entity == AuditEntity.BatteryType ? db.BatteryTypes.Any(t => t.Id == x.EntityId)
                : x.Entity == AuditEntity.Form ? db.Forms.Any(t => t.Id == x.EntityId)
                : db.Batteries.Any(t => t.Id == x.EntityId),
        });

    // The ids are version 7, so they break a tie in time order.
    public static IOrderedQueryable<CommandLogRow> Sort(this IQueryable<CommandLogRow> q, CommandLogQuery query)
    {
        var (_, desc) = Paging.Parse(query.Sort ?? "-at");
        return q.SortBy(x => x.Entry.At, desc).ThenSortBy(x => x.Entry.Id, desc);
    }
}
