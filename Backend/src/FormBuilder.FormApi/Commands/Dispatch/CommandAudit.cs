using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using FormBuilder.FormApi.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace FormBuilder.FormApi.Commands;

// The change history of owner edits (issue #26) and visitor writes (issue #31). CommandAudit wraps an audited command in a
// transaction, AuditInterceptor collects what its SaveChanges wrote, and on Done the rows go to
// command_log in the same transaction. No handler writes audit code.

/// <summary>A command whose successful run writes command_log rows.</summary>
public interface IAuditedCommand
{
    /// <summary>The signed-in user who edits. Null: a visitor, such as a create on the public page; the row then has the visitor id.</summary>
    ClaimsPrincipal? Editor { get; }

    /// <summary>The kind of row the command changes (AuditEntity). Changes to other kinds, such as the slots of a new battery, are not logged.</summary>
    string Entity { get; }

    /// <summary>The row of a set-based delete (ExecuteDeleteAsync), which the change tracker never sees.</summary>
    Guid? DeletedId => null;
}

/// <summary>
/// A command that writes its command_log rows itself, in the SQL statement of its change:
/// AppendFormEvents runs every few hundred ms, and SubmitForm must win once under concurrency.
/// </summary>
public interface ISelfLoggedCommand;

public static class AuditEntity
{
    public const string FormType = "form_type";
    public const string BatteryType = "battery_type";
    public const string Form = "form";
    public const string Battery = "battery";

    public static string? Of(Type type) =>
        type == typeof(FormType) ? FormType
        : type == typeof(BatteryType) ? BatteryType
        : type == typeof(Form) ? Form
        : type == typeof(Battery) ? Battery
        : null;

    // Before a set-based delete, while the row is still there.
    public static Task<string?> LabelAsync(TenantDbContext db, string entity, Guid id, CancellationToken ct) => entity switch
    {
        FormType => db.FormTypes.Where(x => x.Id == id).Select(x => x.Title).FirstOrDefaultAsync(ct),
        BatteryType => db.BatteryTypes.Where(x => x.Id == id).Select(x => x.Title).FirstOrDefaultAsync(ct),
        Form => db.Forms.Where(x => x.Id == id).Select(x => x.Name).FirstOrDefaultAsync(ct),
        Battery => db.Batteries.Where(x => x.Id == id).Select(x => x.Name).FirstOrDefaultAsync(ct),
        _ => throw new ArgumentOutOfRangeException(nameof(entity), entity, "Not an audited entity."),
    };
}

/// <summary>
/// One field of a change. From and To hold the values of small fields as text (true or false,
/// ids joined with commas); a large JSON document has only its sizes in bytes; answers and
/// metrics have neither, only their name.
/// </summary>
public sealed record FieldChange(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? From = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? To = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? FromBytes = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ToBytes = null)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
}

public sealed record AuditedChange(string Entity, Guid Id, string Action, string Label, Dictionary<string, FieldChange> Fields);

// Which fields are logged and how. A property that is in none of these lists is logged by name
// only, so a new column can never put its content in the log.
public static class AuditFields
{
    private static readonly HashSet<string> Skipped =
    [
        "Id", "TenantId", "CreatedAt", "UpdatedAt", "ShareToken", "CreatedByVisitor", "BatteryId", "BatteryOrder",
        // Set by the submit and the respondent log, which write their own rows.
        "StartedAt", "SubmittedAt", "EventsMatch", "EventGaps", "FormJsonSnapshot",
    ];

    private static readonly HashSet<string> Values =
        ["Title", "Description", "IsPublic", "Name", "FormTypeId", "FormTypeIds", "BatteryTypeId"];

    private static readonly HashSet<string> Sizes = ["FormJson"];

    // The names of the API, not of the C# properties.
    private static string ApiName(string property) => property switch
    {
        "AnswersJson" => "answers",
        "MetricsJson" => "metrics",
        _ => JsonNamingPolicy.CamelCase.ConvertName(property),
    };

    public static AuditedChange? Read(EntityEntry entry)
    {
        if (AuditEntity.Of(entry.Metadata.ClrType) is not { } entity) return null;
        var action = entry.State switch
        {
            EntityState.Added => CommandLogEntry.Created,
            EntityState.Modified => CommandLogEntry.Updated,
            EntityState.Deleted => CommandLogEntry.Deleted,
            _ => null,
        };
        if (action is null) return null;

        var fields = new Dictionary<string, FieldChange>();
        if (entry.State != EntityState.Deleted)
        {
            foreach (var p in entry.Properties)
            {
                var name = p.Metadata.Name;
                if (Skipped.Contains(name)) continue;
                if (entry.State == EntityState.Modified && (!p.IsModified || SameJson(p))) continue;
                var added = entry.State == EntityState.Added;
                FieldChange? change =
                    Values.Contains(name) ? (added && p.CurrentValue is null ? null : new(added ? null : Text(p.OriginalValue), Text(p.CurrentValue)))
                    : Sizes.Contains(name) ? new(FromBytes: added ? null : Bytes(p.OriginalValue), ToBytes: Bytes(p.CurrentValue))
                    // A new row's answers are not news, and their content never goes into the log.
                    : added ? null
                    : new();
                if (change is not null) fields[ApiName(name)] = change;
            }
            if (entry.State == EntityState.Modified && fields.Count == 0) return null;
        }

        var label = entry.Properties.FirstOrDefault(p => p.Metadata.Name is "Title" or "Name") is { } l
            ? (string?)(entry.State == EntityState.Deleted ? l.OriginalValue : l.CurrentValue) ?? ""
            : "";
        return new(entity, (Guid)entry.Property("Id").CurrentValue!, action, label, fields);
    }

    // jsonb comes back reformatted ({"a": 1}), so the same document sent again differs as text.
    private static bool SameJson(PropertyEntry p) =>
        p.Metadata.GetColumnType() == "jsonb" && p.OriginalValue is string a && p.CurrentValue is string b
        && JsonNode.DeepEquals(JsonNode.Parse(a), JsonNode.Parse(b));

    private static string? Text(object? value) => value switch
    {
        null => null,
        bool b => b ? "true" : "false",
        IEnumerable<Guid> ids => string.Join(",", ids),
        _ => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture),
    };

    private static int Bytes(object? value) => value is string s ? Encoding.UTF8.GetByteCount(s) : 0;
}

/// <summary>What the SaveChanges calls of the running audited command wrote. One per request scope.</summary>
public sealed class AuditCollector
{
    private List<AuditedChange>? _changes;

    public bool Active => _changes is not null;

    public void Start() => _changes = [];

    public List<AuditedChange> Stop()
    {
        var changes = _changes ?? [];
        _changes = null;
        return changes;
    }

    // A row changed twice in one command is logged once, with the latest values: the first
    // change of a create stays "created".
    public void Add(AuditedChange change)
    {
        if (_changes is null) return;
        var i = _changes.FindIndex(c => c.Entity == change.Entity && c.Id == change.Id);
        if (i < 0) _changes.Add(change);
        else _changes[i] = change with { Action = _changes[i].Action == CommandLogEntry.Created ? CommandLogEntry.Created : change.Action };
    }
}

/// <summary>Collects the tracked changes of every SaveChanges while an audited command runs.</summary>
public sealed class AuditInterceptor(AuditCollector collector) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Collect(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Collect(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private void Collect(DbContext? context)
    {
        if (!collector.Active || context is null) return;
        context.ChangeTracker.DetectChanges();
        foreach (var entry in context.ChangeTracker.Entries())
        {
            if (AuditFields.Read(entry) is { } change) collector.Add(change);
        }
    }
}

/// <summary>
/// Runs an audited command in a transaction. On Done it adds a command_log row for each changed
/// row of the command's entity and commits; on any other outcome, or an exception, it rolls back.
/// Registered after CommandLogging, so the duration includes the audit.
/// </summary>
public sealed class CommandAudit<TCommand, T>(IServiceProvider services) : ICommandBehavior<TCommand, T>
    where TCommand : ICommand<T>
{
    public async Task<CommandResult<T>> Handle(TCommand command, Func<Task<CommandResult<T>>> next, CancellationToken ct)
    {
        if (command is not IAuditedCommand audited) return await next();
        var user = audited.Editor;

        // Resolved here, so a command that is not audited never opens the tenant database for it.
        var db = services.GetRequiredService<TenantDbContext>();
        var collector = services.GetRequiredService<AuditCollector>();
        var time = services.GetRequiredService<TimeProvider>();

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var deleted = audited.DeletedId is { } id
            ? new AuditedChange(audited.Entity, id, CommandLogEntry.Deleted, await AuditEntity.LabelAsync(db, audited.Entity, id, ct) ?? "", [])
            : null;

        collector.Start();
        CommandResult<T> result;
        List<AuditedChange> changes;
        try
        {
            result = await next();
        }
        finally
        {
            changes = collector.Stop();
        }
        if (result is not CommandResult<T>.Done) return result;

        if (deleted is not null) changes.Add(deleted);
        var at = time.GetUtcNowMicros();
        // A visitor's tenant comes from the URL of the public page.
        Guid? userId = user is null ? null : Guid.Parse(user.FindFirst(AccessToken.UserId)!.Value);
        var visitorId = user is null ? services.GetRequiredService<VisitorIdentity>().GetOrCreate() : null;
        var tenantId = user?.TenantId() ?? services.GetRequiredService<CurrentTenant>().Id;
        var rows = changes.Where(c => c.Entity == audited.Entity).Select(c => new CommandLogEntry
        {
            TenantId = tenantId,
            At = at,
            UserId = userId,
            VisitorId = visitorId,
            Command = typeof(TCommand).Name,
            Entity = c.Entity,
            EntityId = c.Id,
            Action = c.Action,
            Label = c.Label,
            ChangesJson = JsonSerializer.Serialize(c.Fields, FieldChange.Json),
        }).ToList();
        if (rows.Count > 0)
        {
            db.CommandLog.AddRange(rows);
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return result;
    }
}
