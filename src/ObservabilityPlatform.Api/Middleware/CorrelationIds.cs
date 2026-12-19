using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Primitives;

namespace ObservabilityPlatform.Api.Middleware;

/// <summary>Rules for the <c>X-Correlation-ID</c> header (ARCHITECTURE section 8).</summary>
internal static class CorrelationIds
{
    public const string HeaderName = "X-Correlation-ID";
    public const int MaxLength = 128;
    public const string HttpContextItemKey = "ObservabilityPlatform.CorrelationId";

    /// <summary>A valid ID is 1-128 characters of ASCII letters, digits, '-', '_', '.' or ':'.</summary>
    public static bool IsValid([NotNullWhen(true)] string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > MaxLength)
        {
            return false;
        }

        foreach (var character in value)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not ('-' or '_' or '.' or ':'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Keeps a single valid incoming ID; otherwise uses the current trace ID, or a new UUIDv7 when there is no trace.
    /// </summary>
    public static string Resolve(StringValues incoming, Activity? activity)
    {
        if (incoming.Count == 1)
        {
            var candidate = incoming[0];
            if (IsValid(candidate))
            {
                return candidate;
            }
        }

        return activity is not null
            ? activity.TraceId.ToHexString()
            : Guid.CreateVersion7().ToString("N");
    }

    public static bool TryGet(HttpContext context, [NotNullWhen(true)] out string? correlationId)
    {
        if (context.Items.TryGetValue(HttpContextItemKey, out var value) && value is string id)
        {
            correlationId = id;
            return true;
        }

        correlationId = null;
        return false;
    }
}
