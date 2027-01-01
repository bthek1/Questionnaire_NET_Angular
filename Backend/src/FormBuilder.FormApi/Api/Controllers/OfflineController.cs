using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;
using FormBuilder.FormApi.Data;

namespace FormBuilder.FormApi.Api;

// Every open public form, for a phone that keeps them for when it has no connection (issue #32).
// Anyone can read all of this one form at a time (GetFormByToken, ListRespondentCommandsByToken).
[ApiController]
[Route("api/public/offline")]
[Tags("Public")]
[AllowAnonymous]
[EnableRateLimiting(VisitorLimits.EveryTenantPolicy)]
[ProducesProblem(StatusCodes.Status429TooManyRequests)]
public sealed class OfflineController : ControllerBase
{
    // All of them, so that a form that is missing here was submitted, deleted or made private, and
    // the phone can remove its copy. Not so for a tenant in UnreadTenants, whose database did not answer.
    [HttpGet]
    [EndpointName("GetOfflineManifest")]
    [ProducesResponseType(StatusCodes.Status304NotModified)]
    public async Task<Results<Ok<OfflineManifestDto>, StatusCodeHttpResult>> Manifest(EveryTenant tenants, CancellationToken ct)
    {
        var (read, unread) = await tenants.TryReadAsync(async (tenant, db) =>
        {
            var open = db.Forms.PublicIn(tenant).Where(x => x.SubmittedAt == null);
            var forms = await open.Select(x => new OfflineFormDto(x.ShareToken, tenant, x.FormTypeId, x.Name, x.CreatedAt, x.StartedAt,
                db.RespondentLog.Where(e => e.EntityId == x.Id).Max(e => e.Seq))).ToListAsync(ct);
            var types = await db.FormTypes.PublicIn(tenant).Where(t => open.Any(x => x.FormTypeId == t.Id))
                .Select(t => new OfflineTypeDto(t.Id, tenant, t.Title, t.UpdatedAt)).ToListAsync(ct);
            return (Forms: forms, Types: types);
        }, null, ct);
        // In a fixed order: the same forms must give the same ETag.
        var manifest = new OfflineManifestDto(
            [.. read.SelectMany(x => x.Types).OrderBy(x => x.Id)],
            [.. read.SelectMany(x => x.Forms).OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Token)],
            [.. unread.Order()]);

        var tag = new EntityTagHeaderValue($"\"{Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(manifest)))}\"");
        Response.GetTypedHeaders().ETag = tag;
        // Weak, because a proxy that compresses the answer makes the tag weak.
        return Request.GetTypedHeaders().IfNoneMatch.Any(x => x.Compare(tag, useStrongComparison: false))
            ? TypedResults.StatusCode(StatusCodes.Status304NotModified)
            : TypedResults.Ok(manifest);
    }

    // Only reads; a POST, because the list is too long for a URL. The small ones come first, and
    // Later names what did not fit. What is in neither is gone, or its tenant is in UnreadTenants.
    [HttpPost("content")]
    [EndpointName("GetOfflineContent")]
    [Consumes("application/json")]
    [ProducesValidationProblem]
    public async Task<Ok<OfflineContentDto>> Content(OfflineContentRequest req, EveryTenant tenants, VisitorIdentity visitor, CancellationToken ct)
    {
        var budget = new Budget();
        var types = req.Types!.ToLookup(x => x.Tenant!.Value, x => x.Id!.Value);
        var forms = req.Forms!.DistinctBy(x => x.Token).ToLookup(x => x.Tenant!.Value);
        var (read, unread) = await tenants.TryReadAsync(async (tenant, db) =>
        {
            var part = new OfflineContentDto([], [], [], []);
            await ReadTypesAsync(tenant, db, [.. types[tenant]], budget, part, ct);
            await ReadFormsAsync(tenant, db, forms[tenant].ToDictionary(x => x.Token!.Value, x => x.After ?? -1), budget, part, visitor.Current, ct);
            return part;
        }, tenant => types.Contains(tenant) || forms.Contains(tenant), ct);
        return TypedResults.Ok(new OfflineContentDto(
            [.. read.SelectMany(x => x.Types)], [.. read.SelectMany(x => x.Forms)], [.. read.SelectMany(x => x.Later)], unread));
    }

    private static async Task ReadTypesAsync(Guid tenant, TenantDbContext db, Guid[] ids, Budget budget, OfflineContentDto part, CancellationToken ct)
    {
        if (ids.Length == 0) return;
        var sizes = await db.Database.SqlQuery<TypeSize>($"""
            SELECT id, octet_length(form_json::text) AS bytes FROM form_types WHERE id = ANY({ids}) AND is_public
            """).ToListAsync(ct);
        var fits = sizes.OrderBy(x => x.Bytes).ToLookup(x => budget.Take(x.Bytes), x => x.Id);
        part.Later.AddRange(fits[false]);
        var chosen = fits[true].ToArray();
        part.Types.AddRange((await db.FormTypes.AsNoTracking().PublicIn(tenant).Where(x => chosen.Contains(x.Id)).ToListAsync(ct))
            .Select(x => new OfflineTypeContentDto(x.Id, x.UpdatedAt, ApiJson.Parse(x.FormJson))));
    }

    private static async Task ReadFormsAsync(
        Guid tenant, TenantDbContext db, Dictionary<Guid, int> after, Budget budget, OfflineContentDto part, Guid? caller, CancellationToken ct)
    {
        if (after.Count == 0) return;
        var open = await db.Forms.PublicIn(tenant).Where(x => x.SubmittedAt == null && after.Keys.Contains(x.ShareToken))
            .ToDictionaryAsync(x => x.Id, x => x.ShareToken, ct);
        var (ids, seqs) = (open.Keys.ToArray(), open.Values.Select(token => after[token]).ToArray());
        // The sizes first: one log can hold 50 MB.
        var sizes = await db.Database.SqlQuery<CommandSize>($"""
            SELECT c.id, c.entity_id AS form_id, octet_length(c.payload_json::text) + {CommandBytes} AS bytes
            FROM unnest({ids}, {seqs}) AS a(form_id, after)
            JOIN command_log c ON c.entity_id = a.form_id AND c.seq > a.after
            ORDER BY c.seq
            """).ToListAsync(ct);

        var chosen = new List<Guid>();
        var complete = new Dictionary<Guid, bool>();
        foreach (var form in open.Keys.GroupJoin(sizes, id => id, x => x.FormId, (id, log) => (Id: id, Log: log.ToList(), Bytes: log.Sum(x => (long)x.Bytes))).OrderBy(x => x.Bytes))
        {
            // Too large for any answer: in parts, each time from where the phone is.
            var isPart = budget.IsUnused && form.Bytes > Budget.Bytes;
            var log = isPart ? form.Log.TakeWhile(x => budget.Take(x.Bytes)).ToList() : form.Log;
            if (!isPart && !budget.Take(form.Bytes))
            {
                part.Later.Add(open[form.Id]);
                continue;
            }
            chosen.AddRange(log.Select(x => x.Id));
            complete[form.Id] = log.Count == form.Log.Count;
        }
        var commands = (await db.RespondentLog.AsNoTracking().Where(x => chosen.Contains(x.Id)).OrderBy(x => x.Seq).ToListAsync(ct)).ToLookup(x => x.EntityId);
        part.Forms.AddRange(complete.Select(x => new OfflineFormContentDto(
            open[x.Key], [.. commands[x.Key].Select(e => RespondentCommandDto.ForRespondent(e, caller))], x.Value)));
    }

    // A command without its payload, about.
    private const int CommandBytes = 120;

    private sealed record TypeSize(Guid Id, int Bytes);

    private sealed record CommandSize(Guid Id, Guid FormId, int Bytes);

    // The first one always fits, or a phone would ask for it for ever.
    private sealed class Budget
    {
        public const int Bytes = 4 * 1024 * 1024;
        private long _used;

        public bool IsUnused => _used == 0;

        public bool Take(long bytes)
        {
            if (_used > 0 && _used + bytes > Bytes) return false;
            _used += bytes;
            return true;
        }
    }
}
