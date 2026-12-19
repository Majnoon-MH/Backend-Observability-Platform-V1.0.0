using System.Text;
using System.Text.Json;

namespace ObservabilityPlatform.E2ETests.Support;

/// <summary>Reads (does not validate) the payload of a JWT, to check what Keycloak issues.</summary>
internal static class JwtClaims
{
    public static JsonElement Read(string token)
    {
        var payload = token.Split('.')[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '=');
        using var document = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
        return document.RootElement.Clone();
    }

    /// <summary>The <c>aud</c> claim is a string or an array of strings.</summary>
    public static IReadOnlyList<string> Audiences(JsonElement claims)
    {
        var audience = claims.GetProperty("aud");
        return audience.ValueKind == JsonValueKind.Array
            ? [.. audience.EnumerateArray().Select(value => value.GetString()!)]
            : [audience.GetString()!];
    }
}
