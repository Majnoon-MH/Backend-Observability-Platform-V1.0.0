namespace ObservabilityPlatform.Contracts.Common;

/// <summary>One page of a list (D-019): 1-based <paramref name="Page"/>, and the total over every page.</summary>
public sealed record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, long TotalCount, long TotalPages);
