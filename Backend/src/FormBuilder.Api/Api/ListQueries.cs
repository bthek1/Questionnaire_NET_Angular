using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Api;

// The query strings of the list endpoints. Apply Filter and Sort after VisibleTo or
// OwnedBy, so Total never counts a row the caller may not see.
//
// Properties, not record parameters: the OpenAPI generator throws on a validation attribute
// on a constructor parameter of an [AsParameters] type. Nullable, because binding ignores a
// property's default value and would make the parameter required.

public abstract class ListQuery
{
    [Range(1, Paging.MaxPage)] public int? Page { get; init; }
    [Range(1, Paging.MaxSize)] public int? PageSize { get; init; }
    [MaxLength(255)] public string? Search { get; init; }
}

public sealed class FormListQuery : ListQuery
{
    [SortField("createdAt", "updatedAt", "submittedAt", "name", "typeTitle")] public string? Sort { get; init; }
    public Guid? FormTypeId { get; init; }
    [StatusFilter] public string? Status { get; init; }
    public bool? IsPublic { get; init; }
}

public sealed class BatteryListQuery : ListQuery
{
    [SortField("createdAt", "updatedAt", "name", "typeTitle")] public string? Sort { get; init; }
    public Guid? BatteryTypeId { get; init; }
    [StatusFilter] public string? Status { get; init; }
}

// Form types and battery types.
public sealed class TypeListQuery : ListQuery
{
    [SortField("createdAt", "updatedAt", "title")] public string? Sort { get; init; }
}

public static class ListQueries
{
    public static IQueryable<Form> Filter(this IQueryable<Form> q, FormListQuery query)
    {
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = Paging.Contains(query.Search);
            q = q.Where(x => EF.Functions.ILike(x.Name, pattern, @"\") || EF.Functions.ILike(x.FormType.Title, pattern, @"\"));
        }
        if (query.FormTypeId is { } typeId) q = q.Where(x => x.FormTypeId == typeId);
        if (query.IsPublic is { } isPublic) q = q.Where(x => x.IsPublic == isPublic);
        return query.Status switch
        {
            ListStatus.Pending => q.Where(x => x.SubmittedAt == null && x.StartedAt == null),
            ListStatus.InProgress => q.Where(x => x.SubmittedAt == null && x.StartedAt != null),
            ListStatus.Submitted => q.Where(x => x.SubmittedAt != null),
            _ => q,
        };
    }

    // Every Sort ends with the id: rows with equal keys would otherwise repeat on one page and
    // be missing from another. The ids are random, so newest first comes before them.
    public static IOrderedQueryable<Form> Sort(this IQueryable<Form> q, FormListQuery query)
    {
        var (field, desc) = Paging.Parse(query.Sort);
        return (field switch
        {
            "updatedAt" => q.SortBy(x => x.UpdatedAt, desc),
            // Forms that are not submitted come last in both directions.
            "submittedAt" => q.OrderBy(x => x.SubmittedAt == null).ThenSortBy(x => x.SubmittedAt, desc),
            "name" => q.SortBy(x => x.Name.ToLower(), desc),
            "typeTitle" => q.SortBy(x => x.FormType.Title.ToLower(), desc),
            _ => q.SortBy(x => x.CreatedAt, desc),
        }).ThenByDescending(x => x.CreatedAt).ThenBy(x => x.Id);
    }

    public static IQueryable<Battery> Filter(this IQueryable<Battery> q, BatteryListQuery query)
    {
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = Paging.Contains(query.Search);
            q = q.Where(x => EF.Functions.ILike(x.Name, pattern, @"\") || EF.Functions.ILike(x.BatteryType.Title, pattern, @"\"));
        }
        if (query.BatteryTypeId is { } typeId) q = q.Where(x => x.BatteryTypeId == typeId);
        // As batteryStatus in form-status.ts: submitted needs every slot, and a battery
        // without slots is pending.
        return query.Status switch
        {
            ListStatus.Pending => q.Where(x => x.Forms.All(f => f.StartedAt == null && f.SubmittedAt == null)),
            ListStatus.InProgress => q.Where(x => x.Forms.Any(f => f.StartedAt != null || f.SubmittedAt != null)
                && x.Forms.Any(f => f.SubmittedAt == null)),
            ListStatus.Submitted => q.Where(x => x.Forms.Any() && x.Forms.All(f => f.SubmittedAt != null)),
            _ => q,
        };
    }

    public static IOrderedQueryable<Battery> Sort(this IQueryable<Battery> q, BatteryListQuery query)
    {
        var (field, desc) = Paging.Parse(query.Sort);
        return (field switch
        {
            "updatedAt" => q.SortBy(x => x.UpdatedAt, desc),
            "name" => q.SortBy(x => x.Name.ToLower(), desc),
            "typeTitle" => q.SortBy(x => x.BatteryType.Title.ToLower(), desc),
            _ => q.SortBy(x => x.CreatedAt, desc),
        }).ThenByDescending(x => x.CreatedAt).ThenBy(x => x.Id);
    }

    public static IQueryable<FormType> Filter(this IQueryable<FormType> q, TypeListQuery query)
    {
        if (string.IsNullOrWhiteSpace(query.Search)) return q;
        var pattern = Paging.Contains(query.Search);
        return q.Where(x => EF.Functions.ILike(x.Title, pattern, @"\"));
    }

    public static IOrderedQueryable<FormType> Sort(this IQueryable<FormType> q, TypeListQuery query)
    {
        var (field, desc) = Paging.Parse(query.Sort);
        return (field switch
        {
            "updatedAt" => q.SortBy(x => x.UpdatedAt, desc),
            "title" => q.SortBy(x => x.Title.ToLower(), desc),
            _ => q.SortBy(x => x.CreatedAt, desc),
        }).ThenByDescending(x => x.CreatedAt).ThenBy(x => x.Id);
    }

    public static IQueryable<BatteryType> Filter(this IQueryable<BatteryType> q, TypeListQuery query)
    {
        if (string.IsNullOrWhiteSpace(query.Search)) return q;
        var pattern = Paging.Contains(query.Search);
        return q.Where(x => EF.Functions.ILike(x.Title, pattern, @"\"));
    }

    public static IOrderedQueryable<BatteryType> Sort(this IQueryable<BatteryType> q, TypeListQuery query)
    {
        var (field, desc) = Paging.Parse(query.Sort);
        return (field switch
        {
            "updatedAt" => q.SortBy(x => x.UpdatedAt, desc),
            "title" => q.SortBy(x => x.Title.ToLower(), desc),
            _ => q.SortBy(x => x.CreatedAt, desc),
        }).ThenByDescending(x => x.CreatedAt).ThenBy(x => x.Id);
    }
}
