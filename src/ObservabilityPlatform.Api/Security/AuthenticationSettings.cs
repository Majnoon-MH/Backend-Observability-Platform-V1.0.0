using System.Security.Claims;
using Microsoft.Extensions.Options;

namespace ObservabilityPlatform.Api.Security;

/// <summary>Configuration section <c>Authentication</c>: how people's access tokens are validated (D-001, ARCHITECTURE section 9.1).</summary>
public sealed class AuthenticationSettings
{
    public const string SectionName = "Authentication";
    public const string DefaultAudience = "observability-api";

    /// <summary>The longest clock skew accepted when checking token lifetimes (ARCHITECTURE section 9.1).</summary>
    public static readonly TimeSpan MaxClockSkew = TimeSpan.FromSeconds(30);

    /// <summary>The identity provider's realm URL. Tokens must carry exactly this issuer.</summary>
    public string? Authority { get; set; }

    /// <summary>
    /// Optional discovery document URL, for when the API reaches the identity provider at another address than the
    /// issuer (for example inside a container network). The issuer check still uses <see cref="Authority"/>.
    /// </summary>
    public string? MetadataAddress { get; set; }

    public string Audience { get; set; } = DefaultAudience;

    /// <summary>
    /// True by default. Set it to false only when <see cref="MetadataAddress"/> is a plain-HTTP address inside a trusted
    /// network (local development, a container network behind the TLS-terminating proxy): see OPERATIONS.md.
    /// </summary>
    public bool RequireHttpsMetadata { get; set; } = true;

    public TimeSpan ClockSkew { get; set; } = MaxClockSkew;

    public MfaSettings Mfa { get; } = new();
}

/// <summary>
/// What proves a multi-factor sign-in (spec S3). One matching <c>amr</c> or <c>acr</c> value is enough. Both lists
/// start empty and come from configuration, so a missing section fails closed (validated at startup).
/// </summary>
public sealed class MfaSettings
{
    /// <summary>Accepted <c>amr</c> values (RFC 8176), such as <c>otp</c>, <c>mfa</c> or <c>hwk</c>.</summary>
    public IList<string> AcceptedAmrValues { get; } = [];

    /// <summary>Accepted <c>acr</c> values, for identity providers that signal MFA that way.</summary>
    public IList<string> AcceptedAcrValues { get; } = [];

    public bool IsSatisfiedBy(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);
        return principal.FindAll(PlatformClaimTypes.AuthenticationMethods)
                .Any(claim => AcceptedAmrValues.Contains(claim.Value, StringComparer.Ordinal))
            || principal.FindAll(PlatformClaimTypes.AuthenticationContext)
                .Any(claim => AcceptedAcrValues.Contains(claim.Value, StringComparer.Ordinal));
    }
}

/// <summary>Fails startup on settings that would accept the wrong tokens, or lock every administrator out.</summary>
public sealed class AuthenticationSettingsValidator : IValidateOptions<AuthenticationSettings>
{
    public ValidateOptionsResult Validate(string? name, AuthenticationSettings options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var failures = new List<string>();
        var section = AuthenticationSettings.SectionName;
        if (!IsHttpUrl(options.Authority))
        {
            failures.Add($"{section}:Authority must be the absolute http or https URL of the identity provider realm (the token issuer).");
        }

        if (options.MetadataAddress is not null && !IsHttpUrl(options.MetadataAddress))
        {
            failures.Add($"{section}:MetadataAddress must be an absolute http or https URL when it is set.");
        }

        if (options.RequireHttpsMetadata
            && (!IsHttpsUrl(options.Authority) || (options.MetadataAddress is not null && !IsHttpsUrl(options.MetadataAddress))))
        {
            failures.Add($"{section}:RequireHttpsMetadata is true, so Authority and MetadataAddress must use https.");
        }

        if (string.IsNullOrWhiteSpace(options.Audience))
        {
            failures.Add($"{section}:Audience is required.");
        }

        if (options.ClockSkew < TimeSpan.Zero || options.ClockSkew > AuthenticationSettings.MaxClockSkew)
        {
            failures.Add($"{section}:ClockSkew must be between 0 and {AuthenticationSettings.MaxClockSkew.TotalSeconds:0} seconds.");
        }

        var mfaValues = options.Mfa.AcceptedAmrValues.Concat(options.Mfa.AcceptedAcrValues).ToList();
        if (mfaValues.Count == 0)
        {
            failures.Add($"{section}:Mfa needs at least one value in AcceptedAmrValues or AcceptedAcrValues; without one, nobody could use administration permissions.");
        }
        else if (mfaValues.Any(string.IsNullOrWhiteSpace))
        {
            failures.Add($"{section}:Mfa values must not be empty.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static bool IsHttpUrl(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    private static bool IsHttpsUrl(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;
}
