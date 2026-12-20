using System.Net.Sockets;

namespace ObservabilityPlatform.E2ETests.Support;

/// <summary>
/// Sends a request again, at most twice, when the connection was reset before any answer arrived (IS-031): Docker
/// Desktop's port forwarding drops connections while another workload saturates its VM. Nothing else is retried. A
/// request the server did process can't be applied twice unnoticed: ingestion is idempotent, and repeating any other
/// change gets a visible <c>409</c>.
/// </summary>
public sealed class ConnectionResetRetryHandler : DelegatingHandler
{
    public const int MaxRetries = 2;

    private static int _retries;

    public ConnectionResetRetryHandler()
        : base(new SocketsHttpHandler())
    {
    }

    /// <summary>How many requests were sent again in this run.</summary>
    public static int Retries => Volatile.Read(ref _retries);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await base.SendAsync(request, cancellationToken);
            }
            catch (HttpRequestException exception) when (attempt < MaxRetries && WasReset(exception))
            {
                Interlocked.Increment(ref _retries);
                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
            }
        }
    }

    private static bool WasReset(Exception exception)
    {
        for (var inner = exception.InnerException; inner is not null; inner = inner.InnerException)
        {
            if (inner is SocketException { SocketErrorCode: SocketError.ConnectionReset })
            {
                return true;
            }
        }

        return false;
    }
}
