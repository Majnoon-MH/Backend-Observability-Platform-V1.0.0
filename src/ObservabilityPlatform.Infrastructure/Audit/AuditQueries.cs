using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ObservabilityPlatform.Application.Audit;
using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Contracts.Audit;
using ObservabilityPlatform.Contracts.Common;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.Infrastructure.Persistence;

namespace ObservabilityPlatform.Infrastructure.Audit;

/// <summary>
/// The audit log for auditors and administrators (spec F8, S9, D-061): entries newest first with capped totals (like
/// event search, D-051), and the security records summarized by action, caller and client address. Security failures
/// are stored counted per minute, so every sum here adds <c>occurrence_count</c>, not rows.
/// </summary>
internal sealed class AuditQueries(PlatformDbContext dbContext) : IAuditQueries
{
    public const int MaxTotalCount = 10_000;

    public async Task<AuditSearchResponse> SearchAsync(AuditSearchCriteria criteria, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(criteria);
        var entries = InPeriod(criteria.Period.From, criteria.Period.To);
        if (criteria.Categories.Count > 0)
        {
            List<AuditCategory> categories = [.. criteria.Categories];
            entries = entries.Where(entry => categories.Contains(entry.Category));
        }

        if (criteria.Actions.Count > 0)
        {
            List<string> actions = [.. criteria.Actions];
            entries = entries.Where(entry => actions.Contains(entry.Action));
        }

        if (criteria.ActorId is { } actorId)
        {
            entries = entries.Where(entry => entry.ActorId == actorId);
        }

        if (criteria.TargetType is { } targetType)
        {
            entries = entries.Where(entry => entry.TargetType == targetType);
        }

        if (criteria.TargetId is { } targetId)
        {
            entries = entries.Where(entry => entry.TargetId == targetId);
        }

        var (items, counted) = await PageAsync(entries, criteria.Page, cancellationToken);
        var totalCount = Math.Min(counted, MaxTotalCount);
        return new AuditSearchResponse(
            new Period(criteria.Period.From, criteria.Period.To), items, criteria.Page.Page, criteria.Page.PageSize,
            totalCount, criteria.Page.TotalPages(totalCount), TotalCountCapped: counted > MaxTotalCount);
    }

    public async Task<SecurityActivityResponse> SecurityActivityAsync(SecurityActivityCriteria criteria, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(criteria);
        var security = InPeriod(criteria.Period.From, criteria.Period.To).Where(entry => entry.Category == AuditCategory.Security);
        if (criteria.Actions.Count > 0)
        {
            List<string> actions = [.. criteria.Actions];
            security = security.Where(entry => actions.Contains(entry.Action));
        }

        var byAction = await security
            .GroupBy(entry => entry.Action)
            .Select(group => new { Action = group.Key, Count = group.Sum(entry => (long)entry.OccurrenceCount) })
            .ToListAsync(cancellationToken);
        var totals = AuditQueryValues.SecurityActions.ToDictionary(
            action => action, action => byAction.SingleOrDefault(row => row.Action == action)?.Count ?? 0, StringComparer.Ordinal);

        var topActors = await security
            .Where(entry => entry.ActorId != null)
            .GroupBy(entry => new { entry.ActorType, entry.ActorId })
            .Select(group => new
            {
                group.Key.ActorType,
                group.Key.ActorId,
                Display = group.Max(entry => entry.ActorDisplay),
                Count = group.Sum(entry => (long)entry.OccurrenceCount),
            })
            .OrderByDescending(row => row.Count)
            .ThenBy(row => row.ActorId)
            .Take(SecurityActivityResponse.TopCount)
            .ToListAsync(cancellationToken);

        var topAddresses = await security
            .Where(entry => entry.ClientIp != null)
            .GroupBy(entry => entry.ClientIp)
            .Select(group => new { ClientIp = group.Key, Count = group.Sum(entry => (long)entry.OccurrenceCount) })
            .OrderByDescending(row => row.Count)
            .Take(SecurityActivityResponse.TopCount)
            .ToListAsync(cancellationToken);

        var (items, counted) = await PageAsync(security, criteria.Page, cancellationToken);
        var totalCount = Math.Min(counted, MaxTotalCount);
        return new SecurityActivityResponse(
            new Period(criteria.Period.From, criteria.Period.To),
            totals,
            [.. topActors.Select(row => new SecurityActorCount(row.ActorType.ToString(), row.ActorId!, row.Display, row.Count))],
            [.. topAddresses.OrderByDescending(row => row.Count).ThenBy(row => row.ClientIp!.ToString(), StringComparer.Ordinal)
                .Select(row => new SecurityClientIpCount(row.ClientIp!.ToString(), row.Count))],
            items,
            criteria.Page.Page,
            criteria.Page.PageSize,
            totalCount,
            criteria.Page.TotalPages(totalCount),
            TotalCountCapped: counted > MaxTotalCount);
    }

    private IQueryable<AuditEntry> InPeriod(DateTimeOffset from, DateTimeOffset to) =>
        dbContext.AuditLog.AsNoTracking().Where(entry => entry.OccurredAt >= from && entry.OccurredAt < to);

    private static async Task<(IReadOnlyList<AuditEntryItem> Items, long Counted)> PageAsync(
        IQueryable<AuditEntry> entries, PageRequest page, CancellationToken cancellationToken)
    {
        var counted = await entries.Take(MaxTotalCount + 1).LongCountAsync(cancellationToken);
        var rows = await entries
            .OrderByDescending(entry => entry.OccurredAt)
            .ThenByDescending(entry => entry.Id)
            .Skip(page.Skip)
            .Take(page.PageSize)
            .ToListAsync(cancellationToken);
        return ([.. rows.Select(ToItem)], counted);
    }

    private static AuditEntryItem ToItem(AuditEntry entry) => new(
        entry.Id,
        entry.OccurredAt,
        entry.Category.ToString(),
        entry.Action,
        new AuditActorItem(entry.ActorType.ToString(), entry.ActorId, entry.ActorDisplay),
        entry.TargetType is null ? null : new AuditTargetItem(entry.TargetType, entry.TargetId),
        Json(entry.Before),
        Json(entry.After),
        entry.Note,
        entry.Outcome.ToString(),
        entry.CorrelationId,
        entry.ClientIp?.ToString(),
        entry.OccurrenceCount);

    private static JsonElement? Json(string? snapshot)
    {
        if (snapshot is null)
        {
            return null;
        }

        using var document = JsonDocument.Parse(snapshot);
        return document.RootElement.Clone();
    }
}
