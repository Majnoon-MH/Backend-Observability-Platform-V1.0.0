using System.Text.Json;
using System.Text.Json.Serialization;

namespace ObservabilityPlatform.Application.Common;

/// <summary>
/// Serializes the before/after snapshots of audit entries: camelCase, enums as strings, nulls left out. Snapshots hold
/// only the fields that matter to the change, never secrets, tokens or payloads.
/// </summary>
public static class AuditJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Serialize<T>(T snapshot) => JsonSerializer.Serialize(snapshot, Options);
}
