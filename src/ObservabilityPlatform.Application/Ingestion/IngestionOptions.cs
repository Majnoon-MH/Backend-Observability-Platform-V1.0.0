using System.Globalization;
using ObservabilityPlatform.Domain.Events;

namespace ObservabilityPlatform.Application.Ingestion;

/// <summary>Configuration section <c>Ingestion</c> (ARCHITECTURE section 9.5). Checked when the host starts.</summary>
public sealed class IngestionOptions
{
    public const string SectionName = "Ingestion";

    /// <summary>The most events one submission may contain (spec F1). Not configurable.</summary>
    public const int MaxEventsPerBatch = 500;

    public static readonly TimeSpan MaxConfigurableFutureSkew = TimeSpan.FromDays(1);
    public static readonly TimeSpan MaxConfigurableAge = TimeSpan.FromDays(366);

    /// <summary>How far in the future <c>occurredAt</c> may be, for clocks that run ahead.</summary>
    public TimeSpan MaxFutureSkew { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>How far in the past <c>occurredAt</c> may be, for apps that send late.</summary>
    public TimeSpan MaxAge { get; set; } = TimeSpan.FromDays(7);

    /// <summary>More attribute names to treat as sensitive, on top of the built-in list (matched like it, by part).</summary>
    public IList<string> SensitiveAttributeNames { get; } = [];

    /// <summary>When not empty, only attributes with these names are stored; the others are dropped with a warning.</summary>
    public IList<string> AllowedAttributeNames { get; } = [];

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (MaxFutureSkew < TimeSpan.Zero || MaxFutureSkew > MaxConfigurableFutureSkew)
        {
            errors.Add($"{SectionName}:MaxFutureSkew must be between 00:00:00 and {MaxConfigurableFutureSkew.ToString("c", CultureInfo.InvariantCulture)}.");
        }

        if (MaxAge <= TimeSpan.Zero || MaxAge > MaxConfigurableAge)
        {
            errors.Add($"{SectionName}:MaxAge must be more than 00:00:00 and at most {MaxConfigurableAge.ToString("c", CultureInfo.InvariantCulture)}.");
        }

        AddNameErrors(errors, nameof(SensitiveAttributeNames), SensitiveAttributeNames);
        AddNameErrors(errors, nameof(AllowedAttributeNames), AllowedAttributeNames);
        return errors;
    }

    private static void AddNameErrors(List<string> errors, string setting, IList<string> names)
    {
        for (var index = 0; index < names.Count; index++)
        {
            if (!Event.IsValidAttributeKey(names[index]))
            {
                errors.Add($"{SectionName}:{setting}:{index} must be 1 to {Event.AttributeKeyMaxLength} letters, digits or the characters _ . -");
            }
        }
    }
}
