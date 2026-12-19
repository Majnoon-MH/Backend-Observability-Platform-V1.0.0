using ObservabilityPlatform.Domain.Identity;

namespace ObservabilityPlatform.Application.Identity;

/// <summary>
/// Configuration section <c>Bootstrap</c> (ARCHITECTURE section 9.1). People are provisioned without roles, so the
/// first administrators must come from configuration:
/// <list type="bullet">
/// <item><see cref="SuperAdministratorSubject"/>: this subject becomes SuperAdministrator (all sources) when it signs in
/// while no active SuperAdministrator exists. Audited as <c>bootstrap.super_administrator_applied</c>.</item>
/// <item><see cref="Users"/>: initial roles and source scope, applied once, when that person is provisioned. Used for the
/// development realm's test users; never changes an existing user.</item>
/// </list>
/// Subjects are compared with the token's <c>sub</c>; tokens are only accepted from the configured issuer.
/// </summary>
public sealed class BootstrapOptions
{
    public const string SectionName = "Bootstrap";

    public string? SuperAdministratorSubject { get; set; }

    public IList<BootstrapUser> Users { get; } = [];

    public BootstrapUser? InitialAccessFor(string subject) =>
        Users.FirstOrDefault(user => string.Equals(user.Subject, subject, StringComparison.Ordinal));

    public bool IsSuperAdministrator(string subject) =>
        !string.IsNullOrWhiteSpace(SuperAdministratorSubject)
        && string.Equals(SuperAdministratorSubject, subject, StringComparison.Ordinal);

    /// <summary>The configuration errors, if any. Checked when the host starts.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        for (var index = 0; index < Users.Count; index++)
        {
            var user = Users[index];
            if (string.IsNullOrWhiteSpace(user.Subject))
            {
                errors.Add($"{SectionName}:Users:{index}:Subject is required.");
            }

            if (user.Roles.Any(role => !Enum.IsDefined(role)))
            {
                errors.Add($"{SectionName}:Users:{index}:Roles contains an unknown role.");
            }

            if (user.AllSources && user.SourceIds.Count > 0)
            {
                errors.Add($"{SectionName}:Users:{index}: give either AllSources or SourceIds, not both.");
            }
        }

        var duplicates = Users.Where(user => !string.IsNullOrWhiteSpace(user.Subject))
            .GroupBy(user => user.Subject, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key);
        errors.AddRange(duplicates.Select(subject => $"{SectionName}:Users lists subject '{subject}' more than once."));
        return errors;
    }
}

/// <summary>Initial access for one person, by subject.</summary>
public sealed class BootstrapUser
{
    public string? Subject { get; set; }

    public IList<Role> Roles { get; } = [];

    public bool AllSources { get; set; }

    public IList<Guid> SourceIds { get; } = [];
}
