using ObservabilityPlatform.Domain.Common;

namespace ObservabilityPlatform.Domain.Identity;

/// <summary>Who did something: the user's ID and the display name at the time, kept with history and audit records.</summary>
public sealed record UserReference
{
    public UserReference(Guid userId, string displayName)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("A user ID is required.", nameof(userId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        UserId = userId;
        DisplayName = TextRules.Cut(TextRules.ToStorable(displayName)!, PlatformUser.DisplayNameMaxLength);
    }

    public Guid UserId { get; }

    public string DisplayName { get; }
}
