using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Domain.Identity;

namespace ObservabilityPlatform.Domain.Audit;

/// <summary>
/// Who performed an audited action: a user, a source, the platform itself, or an unauthenticated caller. The ID is a
/// user or source ID, or for a failed key the public key ID; never a secret or a token.
/// </summary>
public sealed record AuditActor
{
    public const int IdMaxLength = 128;
    public const int DisplayMaxLength = 200;

    private AuditActor(ActorType type, string? id, string? display)
    {
        Type = type;
        Id = id;
        Display = display;
    }

    public ActorType Type { get; }

    public string? Id { get; }

    public string? Display { get; }

    public static AuditActor System { get; } = new(ActorType.System, null, "system");

    public static AuditActor Anonymous { get; } = new(ActorType.Anonymous, null, null);

    public static AuditActor ForUser(UserReference user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return new AuditActor(ActorType.User, user.UserId.ToString(), user.DisplayName);
    }

    public static AuditActor ForSource(Guid sourceId, string sourceName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceName);
        return new AuditActor(ActorType.Source, sourceId.ToString(), Cut(sourceName, DisplayMaxLength));
    }

    /// <summary>A caller that is not (yet) identified, such as a failed sign-in; <paramref name="hint"/> is a safe identifier like a key ID.</summary>
    public static AuditActor Unidentified(string? hint) =>
        string.IsNullOrWhiteSpace(hint) ? Anonymous : new AuditActor(ActorType.Anonymous, Cut(hint, IdMaxLength), null);

    private static string Cut(string value, int maxLength) => TextRules.Cut(TextRules.ToStorable(value)!, maxLength);
}
