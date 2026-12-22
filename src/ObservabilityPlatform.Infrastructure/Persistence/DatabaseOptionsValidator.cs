using Microsoft.Extensions.Options;
using Npgsql;

namespace ObservabilityPlatform.Infrastructure.Persistence;

/// <summary>
/// Stops the API from starting without a usable, encrypted database connection (spec S7, D-063). Npgsql's default
/// (<c>Prefer</c>) silently falls back to plain text, so encryption has to be asked for. Messages never quote the
/// connection string, which contains the password.
/// </summary>
public sealed class DatabaseOptionsValidator : IValidateOptions<DatabaseOptions>
{
    public ValidateOptionsResult Validate(string? name, DatabaseOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            return ValidateOptionsResult.Fail($"ConnectionStrings:{DatabaseOptions.ConnectionStringName} is required.");
        }

        var failures = new List<string>();
        Check(DatabaseOptions.ConnectionStringName, options.ConnectionString, options.RequireTls, failures);
        if (!string.IsNullOrWhiteSpace(options.MigrationsConnectionString))
        {
            Check(DatabaseOptions.MigrationsConnectionStringName, options.MigrationsConnectionString, options.RequireTls, failures);
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void Check(string name, string connectionString, bool requireTls, List<string> failures)
    {
        SslMode mode;
        try
        {
            mode = new NpgsqlConnectionStringBuilder(connectionString).SslMode;
        }
        catch (ArgumentException)
        {
            failures.Add($"ConnectionStrings:{name} is not a valid PostgreSQL connection string.");
            return;
        }

        if (requireTls && mode is not (SslMode.Require or SslMode.VerifyCA or SslMode.VerifyFull))
        {
            failures.Add(
                $"ConnectionStrings:{name} must ask for an encrypted connection: add 'SSL Mode=VerifyFull' (or 'Require'). " +
                $"Only on a trusted private network, set {DatabaseOptions.SectionName}:{nameof(DatabaseOptions.RequireTls)} to false instead.");
        }
    }
}
