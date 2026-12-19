using System.Globalization;
using ObservabilityPlatform.Domain.Identity;

namespace ObservabilityPlatform.Testing.Identity;

/// <summary>A person the functional tests sign in as. Their roles come from <c>Bootstrap:Users</c>, the real path.</summary>
public sealed record TestPersona(string Subject, string DisplayName, IReadOnlyList<Role> Roles, bool AllSources)
{
    public string Email => $"{Subject}@example.test";
}

public static class TestPersonas
{
    public static TestPersona Operator { get; } = new("operator-1", "Olivia Operator", [Role.Operator], AllSources: true);

    public static TestPersona Auditor { get; } = new("auditor-1", "Arthur Auditor", [Role.Auditor], AllSources: true);

    public static TestPersona Administrator { get; } = new("admin-1", "Ada Administrator", [Role.Administrator], AllSources: false);

    public static TestPersona SuperAdministrator { get; } =
        new("superadmin-1", "Sam Superadmin", [Role.SuperAdministrator], AllSources: true);

    /// <summary>Bootstrapped as Administrator; tests disable this person before using them (an account disabled later).</summary>
    public static TestPersona DisabledAdministrator { get; } =
        new("disabled-admin-1", "Dan Disabled", [Role.Administrator], AllSources: false);

    /// <summary>Not in the bootstrap list: provisioned without roles on first sign-in.</summary>
    public static TestPersona Newcomer { get; } = new("newcomer-1", "Nora Newcomer", [], AllSources: false);

    public static IReadOnlyList<TestPersona> Bootstrapped { get; } =
        [Operator, Auditor, Administrator, SuperAdministrator, DisabledAdministrator];

    /// <summary>The <c>Bootstrap:Users</c> settings that give each bootstrapped persona its roles.</summary>
    public static IReadOnlyDictionary<string, string?> BootstrapSettings()
    {
        var settings = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < Bootstrapped.Count; index++)
        {
            var persona = Bootstrapped[index];
            var prefix = string.Create(CultureInfo.InvariantCulture, $"Bootstrap:Users:{index}:");
            settings[prefix + "Subject"] = persona.Subject;
            settings[prefix + "AllSources"] = persona.AllSources ? "true" : "false";
            for (var role = 0; role < persona.Roles.Count; role++)
            {
                settings[string.Create(CultureInfo.InvariantCulture, $"{prefix}Roles:{role}")] = persona.Roles[role].ToString();
            }
        }

        return settings;
    }
}
