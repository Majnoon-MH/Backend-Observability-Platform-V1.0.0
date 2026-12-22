namespace ObservabilityPlatform.Contracts.Errors;

/// <summary>
/// Stable, machine-readable error codes (decision D-025). Every ProblemDetails response carries one
/// as the <c>code</c> extension member and inside its <c>type</c> URN. Clients switch on these values.
/// </summary>
public static class ProblemCodes
{
    /// <summary>Prefix of the RFC 9457 <c>type</c> member.</summary>
    public const string TypePrefix = "urn:observability:problem:";

    public const string ValidationFailed = "validation-failed";
    public const string BadRequest = "bad-request";
    public const string Unauthorized = "unauthorized";
    public const string Forbidden = "forbidden";
    public const string MfaRequired = "mfa-required";
    public const string AccountDisabled = "account-disabled";
    public const string NotFound = "not-found";
    public const string MethodNotAllowed = "method-not-allowed";
    public const string Conflict = "conflict";
    public const string ConcurrencyConflict = "concurrency-conflict";
    public const string InvalidStatusTransition = "invalid-status-transition";
    public const string PayloadTooLarge = "payload-too-large";
    public const string UnsupportedMediaType = "unsupported-media-type";
    public const string RateLimited = "rate-limited";
    public const string InternalError = "internal-error";
    public const string Timeout = "timeout";
    public const string ServiceUnavailable = "service-unavailable";

    /// <summary>Builds the RFC 9457 <c>type</c> value for a code.</summary>
    public static string TypeFor(string code) => TypePrefix + code;
}
