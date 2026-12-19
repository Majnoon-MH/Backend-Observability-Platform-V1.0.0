using System.Net;

namespace ObservabilityPlatform.Application.Common;

/// <summary>Facts about the current request that audit and security records keep. Empty outside a request.</summary>
public interface IRequestContext
{
    string? CorrelationId { get; }

    IPAddress? ClientIp { get; }
}
