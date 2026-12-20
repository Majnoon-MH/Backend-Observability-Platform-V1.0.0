using ObservabilityPlatform.Contracts.Administration;

namespace ObservabilityPlatform.Contracts.Identity;

/// <summary>
/// A source the signed-in person can see (<c>GET /api/v1/me/sources</c>, D-053), for source filters. Disabled and
/// revoked sources are listed too: their events stay searchable.
/// </summary>
public sealed record VisibleSource(Guid Id, string Name, SourceStatus Status);
