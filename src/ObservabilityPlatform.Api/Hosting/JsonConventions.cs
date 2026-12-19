using System.Text.Json;
using System.Text.Json.Serialization;

namespace ObservabilityPlatform.Api.Hosting;

/// <summary>Wire conventions (ARCHITECTURE section 8): camelCase (web defaults), enums as strings, bounded depth.</summary>
internal static class JsonConventions
{
    /// <summary>Maximum JSON nesting accepted or produced (abuse protection, ARCHITECTURE section 9.5).</summary>
    public const int MaxDepth = 16;

    public static void Apply(JsonSerializerOptions options)
    {
        options.Converters.Add(new JsonStringEnumConverter());
        options.MaxDepth = MaxDepth;
    }
}
