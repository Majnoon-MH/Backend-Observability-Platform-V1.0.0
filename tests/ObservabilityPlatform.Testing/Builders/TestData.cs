using System.Security.Cryptography;
using System.Text;
using ObservabilityPlatform.Domain.Events;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.Domain.Incidents;
using ObservabilityPlatform.Domain.Sources;

namespace ObservabilityPlatform.Testing.Builders;

/// <summary>
/// Valid domain objects with sensible defaults, for unit and integration tests. Customize drafts with <c>with</c>;
/// everything else takes optional arguments. Every ID is a UUIDv7, like the platform's own.
/// </summary>
public static class TestData
{
    /// <summary>A fixed "now" for tests that don't care about the clock.</summary>
    public static readonly DateTimeOffset Now = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);

    public static Guid NewId() => Guid.CreateVersion7();

    public static UserReference Operator { get; } = new(Guid.CreateVersion7(Now), "Olivia Operator");

    public static EventDraft EventDraft(string eventId = "evt-1", Severity severity = Severity.Information) => new()
    {
        ClientEventId = ClientEventId.Create(eventId).Value,
        OccurredAt = Now.AddMinutes(-1),
        Severity = severity,
    };

    /// <summary>An error event with every optional part filled in.</summary>
    public static EventDraft FullEventDraft(string eventId = "evt-full") => EventDraft(eventId, Severity.Error) with
    {
        Environment = EnvironmentName.Create("production").Value,
        Endpoint = Endpoint.Create("POST /api/orders").Value,
        HttpStatus = 500,
        DurationMs = 812.4,
        Message = "Order creation failed",
        ErrorCategory = ErrorCategory.Database,
        Exception = Exception(),
        CorrelationId = CorrelationId.Create("c0a8012e-7f3b-4d2a").Value,
        Attributes = new Dictionary<string, string>(StringComparer.Ordinal) { ["release"] = "2026.12.3", ["region"] = "eu-1" },
        RedactionCount = 1,
    };

    public static ExceptionDetails Exception(
        string type = "Npgsql.PostgresException",
        int line = 42,
        string path = "/src/Orders/OrderService.cs",
        string? location = null) =>
        ExceptionDetails.Create(
            type,
            "23505: duplicate key value violates unique constraint",
            $"   at Orders.OrderService.CreateAsync(Order order) in {path}:line {line}\n   at Orders.Api.Post(Order order)",
            location).Value;

    public static Event Event(Guid sourceId, EventDraft? draft = null, Guid? id = null) =>
        Domain.Events.Event.Create(id ?? NewId(), sourceId, Now, draft ?? EventDraft()).Value;

    public static Source Source(string name = "Orders API", Guid? createdByUserId = null, Guid? id = null) =>
        Domain.Sources.Source.Register(id ?? NewId(), name, "Takes and tracks orders.", createdByUserId ?? Operator.UserId, Now).Value;

    public static byte[] SecretHash(string secret = "test-secret") => SHA256.HashData(Encoding.UTF8.GetBytes(secret));

    public static SourceApiKey AddKey(Source source, string keyId = "k1a2b3c4", string secret = "test-secret", DateTimeOffset? expiresAt = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        return source.AddKey(NewId(), keyId, SecretHash(secret), "CI key", expiresAt, Operator.UserId, Now).Value;
    }

    public static PlatformUser User(string subject = "user-1", string? displayName = "Jane Doe", string issuer = "http://localhost:8081/realms/observability") =>
        PlatformUser.Provision(NewId(), issuer, subject, $"{subject}@example.com", displayName, Now).Value;

    public static Incident Incident(
        Guid sourceId,
        ExceptionDetails? exception = null,
        Endpoint? endpoint = null,
        EnvironmentName? environment = null,
        Severity severity = Severity.Error,
        DateTimeOffset? occurredAt = null) =>
        Domain.Incidents.Incident.Open(
            NewId(),
            sourceId,
            environment ?? EnvironmentName.None,
            IncidentSignature.For(exception ?? Exception(), endpoint),
            severity,
            occurredAt ?? Now.AddMinutes(-1));
}
