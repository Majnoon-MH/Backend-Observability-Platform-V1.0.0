using System.Globalization;
using ObservabilityPlatform.Domain.Common;

namespace ObservabilityPlatform.Application.Common;

/// <summary>
/// Offset paging (D-019): <c>page</c> is 1-based, <c>pageSize</c> is 1 to 200 (default 50), and
/// <c>page × pageSize</c> may not pass 10,000, so a client can't make the database skip millions of rows.
/// </summary>
public sealed record PageRequest
{
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 200;
    public const int MaxDepth = 10_000;

    /// <summary>Formatted without the server's culture, so the number reads the same everywhere (IS-026).</summary>
    public static readonly string DepthMessage = string.Create(
        CultureInfo.InvariantCulture, $"Results are available up to item {MaxDepth:N0}; narrow the filters to see older items.");

    private PageRequest(int page, int pageSize)
    {
        Page = page;
        PageSize = pageSize;
    }

    public int Page { get; }

    public int PageSize { get; }

    public int Skip => (Page - 1) * PageSize;

    public static PageRequest First { get; } = new(1, DefaultPageSize);

    public static Result<PageRequest> Create(int? page, int? pageSize)
    {
        var errors = new List<DomainError>();
        var validPage = page ?? 1;
        var validSize = pageSize ?? DefaultPageSize;
        if (validPage < 1)
        {
            errors.Add(DomainError.Validation("The page must be 1 or more.", "page"));
        }

        if (validSize is < 1 or > MaxPageSize)
        {
            errors.Add(DomainError.Validation($"The page size must be between 1 and {MaxPageSize}.", "pageSize"));
        }

        if (errors.Count == 0 && (long)validPage * validSize > MaxDepth)
        {
            errors.Add(DomainError.Validation(DepthMessage, "page"));
        }

        return errors.Count > 0
            ? Result.Failure<PageRequest>(DomainError.Validation(errors))
            : Result.Success(new PageRequest(validPage, validSize));
    }

    /// <summary>The number of pages for <paramref name="totalCount"/> items; 0 when there are none.</summary>
    public long TotalPages(long totalCount) => totalCount <= 0 ? 0 : ((totalCount - 1) / PageSize) + 1;
}
