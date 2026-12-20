namespace ObservabilityPlatform.Contracts.Common;

/// <summary>
/// The half-open period <c>[From, To)</c>, in UTC, that a search or summary actually covered, defaults included, so
/// people can always see which period the results belong to (spec rule 6).
/// </summary>
public sealed record Period(DateTimeOffset From, DateTimeOffset To);
