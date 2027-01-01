using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using FormBuilder.FormApi.Data;

namespace FormBuilder.FormApi.Api;

// What a visitor sees without a link: the public forms and batteries of every tenant, in one list.
// Each row holds its tenant id, because the links to open or rename it need it. Never the tenant's name.
[ApiController]
[Route("api/public")]
[Tags("Public")]
[AllowAnonymous]
[EnableRateLimiting(VisitorLimits.EveryTenantPolicy)]
[ProducesProblem(StatusCodes.Status429TooManyRequests)]
public sealed class PublicListsController : ControllerBase
{
    [HttpGet("forms")]
    [EndpointName("ListAllPublicForms")]
    [ProducesValidationProblem]
    public async Task<Ok<PagedDto<FormDto>>> Forms([FromQuery] FormListQuery query, EveryTenant tenants, CancellationToken ct) =>
        TypedResults.Ok(await PageAsync(tenants, query, Order(query), FormDto.ForVisitor,
            (tenant, db) => db.Forms.PublicIn(tenant).Filter(query),
            q => WithoutJson(q.Sort(query)), ct));

    [HttpGet("batteries")]
    [EndpointName("ListAllPublicBatteries")]
    [ProducesValidationProblem]
    public async Task<Ok<PagedDto<BatteryDto>>> Batteries([FromQuery] BatteryListQuery query, EveryTenant tenants, CancellationToken ct) =>
        TypedResults.Ok(await PageAsync(tenants, query, Order(query), BatteryDto.ForVisitor,
            (tenant, db) => db.Batteries.PublicIn(tenant).Filter(query),
            q => WithoutJson(q.Sort(query)), ct));

    [HttpGet("forms/counts")]
    [EndpointName("CountAllPublicForms")]
    public async Task<Ok<List<FormCountDto>>> FormCounts(EveryTenant tenants, CancellationToken ct) =>
        ByTitle(await tenants.ReadAsync((tenant, db) => FormQueries.Counts(db.FormTypes.PublicIn(tenant), db).ToListAsync(ct), ct), x => x.Title);

    [HttpGet("form-types/options")]
    [EndpointName("ListAllPublicFormTypeOptions")]
    public async Task<Ok<List<TypeOptionDto>>> FormTypeOptions(EveryTenant tenants, CancellationToken ct) =>
        ByTitle(await tenants.ReadAsync((tenant, db) => FormTypeQueries.Options(db.FormTypes.PublicIn(tenant)).ToListAsync(ct), ct), x => x.Title);

    [HttpGet("battery-types/options")]
    [EndpointName("ListAllPublicBatteryTypeOptions")]
    public async Task<Ok<List<TypeOptionDto>>> BatteryTypeOptions(EveryTenant tenants, CancellationToken ct) =>
        ByTitle(await tenants.ReadAsync((tenant, db) => BatteryTypeQueries.PublicOptions(tenant, db).ToListAsync(ct), ct), x => x.Title);

    private static Ok<List<T>> ByTitle<T>(List<List<T>> lists, Func<T, string> title) =>
        TypedResults.Ok(lists.SelectMany(x => x).OrderBy(title, StringComparer.OrdinalIgnoreCase).ToList());

    // Every row of the page is among the first page * pageSize rows of its own tenant.
    private static async Task<PagedDto<TDto>> PageAsync<T, TDto>(
        EveryTenant tenants, ListQuery query, IComparer<T> order, Func<T, TDto> map,
        Func<Guid, TenantDbContext, IQueryable<T>> matching, Func<IQueryable<T>, IQueryable<T>> sorted, CancellationToken ct)
    {
        var (page, size) = (query.Page ?? 1, query.PageSize ?? Paging.DefaultSize);
        var results = await tenants.ReadAsync(async (tenant, db) =>
        {
            var q = matching(tenant, db);
            return (Total: await q.CountAsync(ct), Rows: await sorted(q).Take(page * size).ToListAsync(ct));
        }, ct);
        var rows = Merge(results.Select(x => x.Rows), order, (page - 1) * size, size);
        return new(rows.Select(map).ToList(), results.Sum(x => x.Total), page, size);
    }

    // Keeps the order of each list. Sorting all rows again could repeat or lose a row between two
    // pages, because PostgreSQL and .NET do not order every text the same.
    private static List<T> Merge<T>(IEnumerable<List<T>> lists, IComparer<T> order, int skip, int take)
    {
        var heads = new PriorityQueue<(List<T> Rows, int Index), T>(order);
        foreach (var rows in lists.Where(x => x.Count > 0)) heads.Enqueue((rows, 0), rows[0]);
        var page = new List<T>();
        while (page.Count < take && heads.TryDequeue(out var head, out var row))
        {
            if (skip > 0) skip--;
            else page.Add(row);
            if (++head.Index < head.Rows.Count) heads.Enqueue(head, head.Rows[head.Index]);
        }
        return page;
    }

    // The same orders as ListQueries.Sort.
    private static Comparer<Form> Order(FormListQuery query)
    {
        var (field, desc) = Paging.Parse(query.Sort);
        return Order<Form>(field switch
        {
            "updatedAt" => x => x.UpdatedAt,
            "submittedAt" => x => x.SubmittedAt,
            "name" => x => x.Name.ToLowerInvariant(),
            "typeTitle" => x => x.FormType.Title.ToLowerInvariant(),
            _ => x => x.CreatedAt,
        }, desc, x => x.CreatedAt, x => x.Id);
    }

    private static Comparer<Battery> Order(BatteryListQuery query)
    {
        var (field, desc) = Paging.Parse(query.Sort);
        return Order<Battery>(field switch
        {
            "updatedAt" => x => x.UpdatedAt,
            "name" => x => x.Name.ToLowerInvariant(),
            "typeTitle" => x => x.BatteryType.Title.ToLowerInvariant(),
            _ => x => x.CreatedAt,
        }, desc, x => x.CreatedAt, x => x.Id);
    }

    private static Comparer<T> Order<T>(Func<T, IComparable?> key, bool desc, Func<T, DateTime> created, Func<T, Guid> id) =>
        Comparer<T>.Create((a, b) =>
        {
            var result = (key(a), key(b)) switch
            {
                (null, null) => 0,
                // Missing values come last in both directions.
                (null, _) => 1,
                (_, null) => -1,
                (string x, string y) => desc ? string.CompareOrdinal(y, x) : string.CompareOrdinal(x, y),
                var (x, y) => desc ? y.CompareTo(x) : x.CompareTo(y),
            };
            if (result == 0) result = created(b).CompareTo(created(a));
            return result != 0 ? result : id(a).CompareTo(id(b));
        });

    // Only the columns of a list row: a deep page reads many rows, and ForVisitor blanks the JSON.
    private static IQueryable<Form> WithoutJson(IQueryable<Form> q) => q.Select(x => new Form
    {
        Id = x.Id,
        FormTypeId = x.FormTypeId,
        FormType = new FormType
        {
            Id = x.FormTypeId, Title = x.FormType.Title, TenantId = x.FormType.TenantId, IsPublic = x.FormType.IsPublic,
            CreatedAt = x.FormType.CreatedAt, UpdatedAt = x.FormType.UpdatedAt,
        },
        Name = x.Name,
        ShareToken = x.ShareToken,
        StartedAt = x.StartedAt,
        SubmittedAt = x.SubmittedAt,
        CreatedAt = x.CreatedAt,
        UpdatedAt = x.UpdatedAt,
    });

    private static IQueryable<Battery> WithoutJson(IQueryable<Battery> q) => q.Select(x => new Battery
    {
        Id = x.Id,
        BatteryTypeId = x.BatteryTypeId,
        BatteryType = new BatteryType { Id = x.BatteryTypeId, Title = x.BatteryType.Title, TenantId = x.BatteryType.TenantId },
        Name = x.Name,
        Forms = x.Forms.Select(f => new Form
        {
            Id = f.Id, BatteryOrder = f.BatteryOrder, StartedAt = f.StartedAt, SubmittedAt = f.SubmittedAt,
            FormType = new FormType { Title = f.FormType.Title, IsPublic = f.FormType.IsPublic },
        }).ToList(),
        CreatedAt = x.CreatedAt,
        UpdatedAt = x.UpdatedAt,
    });
}

// Reads from the database of every tenant, one after the other, so a request holds one connection.
public sealed class EveryTenant(IServiceScopeFactory scopes, ILogger<EveryTenant> log)
{
    public async Task<List<T>> ReadAsync<T>(Func<Guid, TenantDbContext, Task<T>> read, CancellationToken ct) =>
        (await TryReadAsync(read, null, ct)).Results;

    // Also says which databases did not answer. `where` leaves out tenants before connecting.
    public async Task<(List<T> Results, List<Guid> Unread)> TryReadAsync<T>(
        Func<Guid, TenantDbContext, Task<T>> read, Func<Guid, bool>? where, CancellationToken ct)
    {
        var results = new List<T>();
        var unread = new List<Guid>();
        foreach (var tenant in await Database.TenantIdsAsync(scopes, ct))
        {
            if (where?.Invoke(tenant) == false) continue;
            try
            {
                await using var scope = scopes.CreateTenantScope(tenant);
                results.Add(await read(tenant, scope.GetBackgroundDb()));
            }
            // One broken database must not hide the rows of the others.
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                log.LogWarning("Left {Database} out of a public list: {Reason}", Database.TenantName(tenant), e.Message);
                unread.Add(tenant);
            }
        }
        return (results, unread);
    }
}
