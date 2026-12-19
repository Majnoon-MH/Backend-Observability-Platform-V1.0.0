using ObservabilityPlatform.Domain.Common;

namespace ObservabilityPlatform.Domain.Sources;

/// <summary>
/// An approved application that reports events (spec F7, D-012). Its identity comes only from its API keys, never
/// from an event payload. <c>Active ⇄ Disabled → Revoked</c>; revoking a source also revokes all of its keys.
/// </summary>
public sealed class Source
{
    public const int NameMaxLength = 100;
    public const int DescriptionMaxLength = 500;
    public const int MaxUsableKeys = 10;

    private readonly List<SourceApiKey> _keys = [];

    private Source()
    {
    }

    public Guid Id { get; private set; }

    /// <summary>Unique, ignoring case (enforced by the database).</summary>
    public string Name { get; private set; } = string.Empty;

    public string? Description { get; private set; }

    public SourceStatus Status { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid CreatedByUserId { get; private set; }

    public DateTimeOffset? StatusChangedAt { get; private set; }

    public Guid? StatusChangedByUserId { get; private set; }

    public IReadOnlyCollection<SourceApiKey> Keys => _keys;

    /// <summary>True when events from this source are accepted (its key must also be usable).</summary>
    public bool CanIngest => Status == SourceStatus.Active;

    public static Result<Source> Register(Guid id, string? name, string? description, Guid byUserId, DateTimeOffset now)
    {
        var errors = new List<DomainError>();
        var validName = ValidateName(name, errors);
        var validDescription = ValidateDescription(description, errors);
        if (errors.Count > 0)
        {
            return Result.Failure<Source>(DomainError.Validation(errors));
        }

        return Result.Success(new Source
        {
            Id = id,
            Name = validName!,
            Description = validDescription,
            Status = SourceStatus.Active,
            CreatedAt = now.ToUniversalTime(),
            CreatedByUserId = byUserId,
        });
    }

    /// <summary>
    /// Names are 1 to 100 characters: letters, digits, spaces and <c>. _ -</c>, starting with a letter or digit.
    /// Returns the trimmed name with inner spaces collapsed, or null with an error added.
    /// </summary>
    public static string? ValidateName(string? name, ICollection<DomainError> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        var trimmed = TextRules.TrimToNull(name);
        if (trimmed is null)
        {
            errors.Add(DomainError.Validation("The name is required.", "name"));
            return null;
        }

        var collapsed = string.Join(' ', trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (collapsed.Length > NameMaxLength)
        {
            errors.Add(DomainError.Validation($"The name must not be longer than {NameMaxLength} characters.", "name"));
            return null;
        }

        if (!char.IsAsciiLetterOrDigit(collapsed[0])
            || !collapsed.All(character => char.IsAsciiLetterOrDigit(character) || character is ' ' or '.' or '_' or '-'))
        {
            errors.Add(DomainError.Validation(
                "The name may contain only letters, digits, spaces and the characters . _ - and must start with a letter or digit.",
                "name"));
            return null;
        }

        return collapsed;
    }

    public Result Disable(Guid byUserId, DateTimeOffset now)
    {
        if (Status != SourceStatus.Active)
        {
            return Result.Failure(StatusConflict("disabled"));
        }

        ChangeStatus(SourceStatus.Disabled, byUserId, now);
        return Result.Success();
    }

    public Result Enable(Guid byUserId, DateTimeOffset now)
    {
        if (Status != SourceStatus.Disabled)
        {
            return Result.Failure(StatusConflict("enabled"));
        }

        ChangeStatus(SourceStatus.Active, byUserId, now);
        return Result.Success();
    }

    /// <summary>Permanently stops the source and revokes every key that is not revoked yet.</summary>
    public Result Revoke(Guid byUserId, DateTimeOffset now)
    {
        if (Status == SourceStatus.Revoked)
        {
            return Result.Failure(StatusConflict("revoked"));
        }

        ChangeStatus(SourceStatus.Revoked, byUserId, now);
        foreach (var key in _keys.Where(key => key.RevokedAt is null))
        {
            key.Revoke(byUserId, now);
        }

        return Result.Success();
    }

    /// <summary>
    /// Adds a key. The caller generates the public key ID and the secret, and passes only the SHA-256 of the secret;
    /// the secret itself is shown once and never stored (D-012). A revoked source gets no new keys.
    /// </summary>
    public Result<SourceApiKey> AddKey(
        Guid id, string keyId, byte[] secretHash, string? label, DateTimeOffset? expiresAt, Guid byUserId, DateTimeOffset now)
    {
        if (Status == SourceStatus.Revoked)
        {
            return Result.Failure<SourceApiKey>(DomainError.Conflict("A revoked source can't get new keys."));
        }

        if (_keys.Count(key => key.IsUsable(now)) >= MaxUsableKeys)
        {
            return Result.Failure<SourceApiKey>(DomainError.Conflict(
                $"A source can have at most {MaxUsableKeys} usable keys. Revoke one first."));
        }

        var key = SourceApiKey.Create(id, Id, keyId, secretHash, label, expiresAt, byUserId, now);
        if (key.IsSuccess)
        {
            _keys.Add(key.Value);
        }

        return key;
    }

    public Result RevokeKey(Guid keyId, Guid byUserId, DateTimeOffset now)
    {
        var key = _keys.Find(candidate => candidate.Id == keyId);
        if (key is null)
        {
            return Result.Failure(DomainError.NotFound("The key was not found."));
        }

        if (key.RevokedAt is not null)
        {
            return Result.Failure(DomainError.Conflict("The key is already revoked."));
        }

        key.Revoke(byUserId, now);
        return Result.Success();
    }

    private static string? ValidateDescription(string? description, List<DomainError> errors)
    {
        var trimmed = TextRules.TrimToNull(description);
        if (trimmed?.Length > DescriptionMaxLength)
        {
            errors.Add(DomainError.Validation(
                $"The description must not be longer than {DescriptionMaxLength} characters.", "description"));
            return null;
        }

        if (trimmed is not null && trimmed.Any(character => char.IsControl(character) && character is not ('\n' or '\r' or '\t')))
        {
            errors.Add(DomainError.Validation("The description must not contain control characters.", "description"));
            return null;
        }

        return TextRules.ToStorable(trimmed);
    }

    private DomainError StatusConflict(string wanted) =>
        Status == SourceStatus.Revoked
            ? DomainError.Conflict("The source is revoked; a revoked source can't be changed.")
            : DomainError.Conflict($"The source is {Status}; it can't be {wanted}.");

    private void ChangeStatus(SourceStatus status, Guid byUserId, DateTimeOffset now)
    {
        Status = status;
        StatusChangedAt = now.ToUniversalTime();
        StatusChangedByUserId = byUserId;
    }
}
