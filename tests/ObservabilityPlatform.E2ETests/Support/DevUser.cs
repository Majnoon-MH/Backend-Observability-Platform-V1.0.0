namespace ObservabilityPlatform.E2ETests.Support;

/// <summary>
/// A user of the dev realm (properties/docker/keycloak). Its subject is the fixed Keycloak user ID that the API's
/// bootstrap settings give roles to (except the newcomer); platform admins also have a TOTP secret, because the realm requires a second
/// factor from the <c>platform-admins</c> group.
/// </summary>
public sealed class DevUser
{
    private DevUser(string username, string password, string subject, string? otpSecret = null)
    {
        Username = username;
        Password = password;
        Subject = subject;
        OtpSecret = otpSecret;
    }

    public static DevUser Operator { get; } = new("e2e-operator", "Dev-Operator-2026!", "6a0e7f2c-0001-4c6b-9d1e-000000000001");

    public static DevUser Auditor { get; } = new("e2e-auditor", "Dev-Auditor-2026!", "6a0e7f2c-0002-4c6b-9d1e-000000000002");

    public static DevUser Administrator { get; } =
        new("e2e-admin", "Dev-Admin-2026!", "6a0e7f2c-0003-4c6b-9d1e-000000000003", "E2EAdminTotpSecret2026x");

    public static DevUser SuperAdministrator { get; } =
        new("e2e-superadmin", "Dev-SuperAdmin-2026!", "6a0e7f2c-0004-4c6b-9d1e-000000000004", "E2ESuperTotpSecret2026x");

    /// <summary>An administrator outside <c>platform-admins</c>: signs in with a password only.</summary>
    public static DevUser AdministratorWithoutOtp { get; } =
        new("e2e-admin-nootp", "Dev-AdminNoOtp-2026!", "6a0e7f2c-0005-4c6b-9d1e-000000000005");

    /// <summary>Has no bootstrap roles: the platform knows them after their first sign-in, and an administrator gives them access.</summary>
    public static DevUser Newcomer { get; } = new("e2e-newcomer", "Dev-Newcomer-2026!", "6a0e7f2c-0006-4c6b-9d1e-000000000006");

    public static IReadOnlyList<DevUser> All { get; } = [Operator, Auditor, Administrator, SuperAdministrator, AdministratorWithoutOtp, Newcomer];

    public string Username { get; }

    public string Password { get; }

    public string Subject { get; }

    public string? OtpSecret { get; }

    public static DevUser Named(string username) => All.Single(user => user.Username == username);

    public override string ToString() => Username;
}
