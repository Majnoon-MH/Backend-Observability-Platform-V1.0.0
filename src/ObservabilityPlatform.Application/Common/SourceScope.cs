namespace ObservabilityPlatform.Application.Common;

/// <summary>
/// The sources whose records a person may see (ARCHITECTURE section 9.3, spec rule 8): every source, or an explicit
/// list. Every event, incident and metrics query applies it, so a record outside it is never returned and its ID
/// behaves exactly like an unknown one.
/// </summary>
public sealed class SourceScope
{
    private SourceScope(bool allSources, IReadOnlySet<Guid> sourceIds)
    {
        AllSources = allSources;
        SourceIds = sourceIds;
    }

    /// <summary>Every source, including those registered later.</summary>
    public static SourceScope All { get; } = new(true, new HashSet<Guid>());

    /// <summary>True for every source; otherwise only <see cref="SourceIds"/>.</summary>
    public bool AllSources { get; }

    /// <summary>The explicit list; empty when <see cref="AllSources"/> is true.</summary>
    public IReadOnlySet<Guid> SourceIds { get; }

    /// <summary>Only the listed sources. An empty list means no source at all.</summary>
    public static SourceScope Only(IEnumerable<Guid> sourceIds)
    {
        ArgumentNullException.ThrowIfNull(sourceIds);
        return new SourceScope(false, sourceIds.ToHashSet());
    }

    public bool Includes(Guid sourceId) => AllSources || SourceIds.Contains(sourceId);
}
