using Microsoft.EntityFrameworkCore;

namespace MoneyGrowth.Api.Common.Pagination;

public static class Paging
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    /// <summary>Clamps client input: page &gt;= 1, page size within 1..100 (default 20).</summary>
    public static (int Page, int PageSize) Normalize(int? page, int? pageSize)
    {
        int normalizedPage = page is null or < 1 ? 1 : page.Value;
        int normalizedSize = pageSize is null ? DefaultPageSize : Math.Clamp(pageSize.Value, 1, MaxPageSize);
        return (normalizedPage, normalizedSize);
    }

    /// <summary>Rows to skip for a normalized page, capped so that a huge page number cannot overflow.</summary>
    public static int Offset(int page, int pageSize)
        => (int)Math.Min((long)(page - 1) * pageSize, int.MaxValue);

    /// <summary>Converts the items of a page and keeps its paging values.</summary>
    public static PagedResult<TResult> Map<T, TResult>(this PagedResult<T> page, Func<T, TResult> convert)
        => new(page.Items.Select(convert).ToList(), page.Page, page.PageSize, page.TotalCount);

    /// <summary>
    /// Executes a count and a page query. The query MUST already be ordered, otherwise paging is not deterministic.
    /// </summary>
    public static async Task<PagedResult<T>> ToPagedResultAsync<T>(
        this IQueryable<T> orderedQuery,
        int? page,
        int? pageSize,
        CancellationToken cancellationToken = default)
    {
        (int normalizedPage, int normalizedSize) = Normalize(page, pageSize);

        int totalCount = await orderedQuery.CountAsync(cancellationToken);

        List<T> items = await orderedQuery
            .Skip(Offset(normalizedPage, normalizedSize))
            .Take(normalizedSize)
            .ToListAsync(cancellationToken);

        return new PagedResult<T>(items, normalizedPage, normalizedSize, totalCount);
    }
}
