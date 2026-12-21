using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;

namespace FormBuilder.FormApi.Api;

// Total counts every row that matches, not only this page.
public record PagedDto<T>(List<T> Items, int Total, int Page, int PageSize);

public static class Paging
{
    public const int DefaultSize = 25;
    public const int MaxSize = 100;
    // Keeps (page - 1) * pageSize inside an int.
    public const int MaxPage = 1_000_000;

    public static async Task<PagedDto<TDto>> ToPageAsync<T, TDto>(
        this IOrderedQueryable<T> q, ListQuery query, Func<T, TDto> map)
    {
        var page = query.Page ?? 1;
        var pageSize = query.PageSize ?? DefaultSize;
        var total = await q.CountAsync();
        var rows = await q.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        return new(rows.Select(map).ToList(), total, page, pageSize);
    }

    // "-name" means descending. The default is newest first.
    public static (string Field, bool Descending) Parse(string? sort) => sort switch
    {
        null => ("createdAt", true),
        ['-', .. var field] => (field, true),
        _ => (sort, false),
    };

    public static IOrderedQueryable<T> SortBy<T, TKey>(
        this IQueryable<T> q, Expression<Func<T, TKey>> key, bool descending) =>
        descending ? q.OrderByDescending(key) : q.OrderBy(key);

    public static IOrderedQueryable<T> ThenSortBy<T, TKey>(
        this IOrderedQueryable<T> q, Expression<Func<T, TKey>> key, bool descending) =>
        descending ? q.ThenByDescending(key) : q.ThenBy(key);

    // For ILIKE with "\" as the escape character: the text matches anywhere, as plain characters.
    public static string Contains(string search) =>
        $"%{search.Trim().Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_")}%";
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
public sealed class SortFieldAttribute(params string[] fields) : ValidationAttribute
{
    public override bool IsValid(object? value) =>
        value is null || value is string sort && fields.Contains(Paging.Parse(sort).Field);

    public override string FormatErrorMessage(string name) =>
        $"Sort by one of: {string.Join(", ", fields)}. Put \"-\" in front for descending order.";
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
public sealed class StatusFilterAttribute : ValidationAttribute
{
    public override bool IsValid(object? value) =>
        value is null or ListStatus.Pending or ListStatus.InProgress or ListStatus.Submitted;

    public override string FormatErrorMessage(string name) =>
        $"Status is one of: {ListStatus.Pending}, {ListStatus.InProgress}, {ListStatus.Submitted}.";
}

// The same names and rules as Frontend/forms/src/app/lib/form-status.ts.
public static class ListStatus
{
    public const string Pending = "pending";
    public const string InProgress = "in_progress";
    public const string Submitted = "submitted";
}
