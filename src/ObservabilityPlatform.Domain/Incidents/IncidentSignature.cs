using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Domain.Events;

namespace ObservabilityPlatform.Domain.Incidents;

/// <summary>
/// The characteristics that decide which incident an exception belongs to (spec F4, D-014): the normalized exception
/// type, the normalized main location and the normalized endpoint, plus their <see cref="Incidents.Fingerprint"/>.
/// A missing part is written as <see cref="Missing"/>. The full incident key also includes the source and the
/// environment (ARCHITECTURE section 7.2).
/// </summary>
public sealed record IncidentSignature
{
    public const string Missing = "-";
    public const int TitleMaxLength = 500;

    private IncidentSignature(string exceptionType, string location, Endpoint? endpoint)
    {
        ExceptionType = exceptionType;
        Location = location;
        Endpoint = endpoint;
        Fingerprint = Fingerprint.Compute(exceptionType, location, endpoint?.Value ?? Missing);
    }

    public string ExceptionType { get; }

    public string Location { get; }

    public Endpoint? Endpoint { get; }

    public Fingerprint Fingerprint { get; }

    /// <summary><c>&lt;ShortType&gt; at &lt;location&gt; (&lt;endpoint&gt;)</c>, leaving out the parts that are missing.</summary>
    public string Title
    {
        get
        {
            var title = ExceptionTypeName.ShortName(ExceptionType);
            if (Location != Missing)
            {
                title += " at " + Location;
            }

            if (Endpoint is not null)
            {
                title += " (" + Endpoint.Value + ")";
            }

            return TextRules.Truncate(title, TitleMaxLength);
        }
    }

    public static IncidentSignature For(ExceptionDetails exception, Endpoint? endpoint)
    {
        ArgumentNullException.ThrowIfNull(exception);

        // ExceptionDetails.Location is already normalized (StackFrames.MainLocation).
        var type = ExceptionTypeName.Normalize(exception.Type);
        return new IncidentSignature(type.Length == 0 ? Missing : type, exception.Location ?? Missing, endpoint);
    }
}
