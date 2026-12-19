using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using ObservabilityPlatform.Domain.Events;
using ObservabilityPlatform.Domain.Incidents;

namespace ObservabilityPlatform.Infrastructure.Persistence.Configurations;

/// <summary>
/// How value objects are stored. Values were validated and normalized before they were stored, so reading them back
/// uses the <c>Rehydrate</c> factories, which don't normalize again.
/// </summary>
internal static class ModelConversions
{
    public static readonly ValueConverter<ClientEventId, string> ClientEventId =
        new(value => value.Value, stored => Domain.Events.ClientEventId.Rehydrate(stored));

    public static readonly ValueConverter<CorrelationId, string> CorrelationId =
        new(value => value.Value, stored => Domain.Events.CorrelationId.Rehydrate(stored));

    public static readonly ValueConverter<EnvironmentName, string> EnvironmentName =
        new(value => value.Value, stored => Domain.Events.EnvironmentName.Rehydrate(stored));

    public static readonly ValueConverter<Endpoint, string> Endpoint =
        new(value => value.Value, stored => Domain.Events.Endpoint.Rehydrate(stored));

    public static readonly ValueConverter<Fingerprint, string> Fingerprint =
        new(value => value.Value, stored => Domain.Incidents.Fingerprint.Rehydrate(stored));

    /// <summary>Event attributes as a <c>jsonb</c> object of strings (D-032).</summary>
    public static readonly ValueConverter<IReadOnlyDictionary<string, string>, string> Attributes =
        new(value => SerializeAttributes(value), stored => DeserializeAttributes(stored));

    public static readonly ValueComparer<IReadOnlyDictionary<string, string>> AttributesComparer = new(
        (left, right) => ReferenceEquals(left, right)
                         || (left != null && right != null && left.Count == right.Count && !left.Except(right).Any()),
        value => value.Aggregate(0, (hash, pair) => hash ^ HashCode.Combine(pair.Key, pair.Value)),
        value => new Dictionary<string, string>(value, StringComparer.Ordinal));

    /// <summary>A check constraint that keeps a <c>smallint</c> column inside the values of <typeparamref name="TEnum"/>.</summary>
    public static string EnumCheck<TEnum>(string column)
        where TEnum : struct, Enum
    {
        var values = Enum.GetValues<TEnum>().Select(value => Convert.ToInt32(value, CultureInfo.InvariantCulture)).Order().ToArray();
        if (values[^1] - values[0] + 1 != values.Length)
        {
            throw new InvalidOperationException($"{typeof(TEnum).Name} values must be contiguous to be checked with BETWEEN.");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{column} BETWEEN {values[0]} AND {values[^1]}");
    }

    internal static string SerializeAttributes(IReadOnlyDictionary<string, string> attributes) =>
        JsonSerializer.Serialize(attributes);

    internal static IReadOnlyDictionary<string, string> DeserializeAttributes(string stored) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(stored) is { } values
            ? new Dictionary<string, string>(values, StringComparer.Ordinal)
            : new Dictionary<string, string>(StringComparer.Ordinal);
}
