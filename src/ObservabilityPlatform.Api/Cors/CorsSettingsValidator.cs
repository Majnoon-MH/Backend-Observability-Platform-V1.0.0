using Microsoft.Extensions.Options;

namespace ObservabilityPlatform.Api.Cors;

/// <summary>Fails startup on a mistyped or over-broad origin instead of silently allowing or blocking browsers.</summary>
public sealed class CorsSettingsValidator : IValidateOptions<CorsSettings>
{
    public ValidateOptionsResult Validate(string? name, CorsSettings options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = options.AllowedOrigins
            .Where(origin => !IsValidOrigin(origin))
            .Select(origin => $"Cors:AllowedOrigins contains an invalid origin '{origin}'. " +
                              "Use scheme://host[:port] with http or https, without path, trailing slash or wildcard.")
            .ToList();

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    internal static bool IsValidOrigin(string? origin)
    {
        if (string.IsNullOrWhiteSpace(origin)
            || origin.Contains('*', StringComparison.Ordinal)
            || origin.EndsWith('/'))
        {
            return false;
        }

        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return false;
        }

        return uri.AbsolutePath == "/"
            && uri.Query.Length == 0
            && uri.Fragment.Length == 0
            && uri.UserInfo.Length == 0;
    }
}
