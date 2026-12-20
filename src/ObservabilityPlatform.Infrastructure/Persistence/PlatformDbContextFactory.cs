using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;

namespace ObservabilityPlatform.Infrastructure.Persistence;

/// <summary>One place that configures the context, for dependency injection, migrations, tests and <c>dotnet ef</c>.</summary>
public static class PlatformDbContextFactory
{
    public static void Configure(DbContextOptionsBuilder builder, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        // A person is loaded with their roles and source grants: two small owned collections in one query is cheaper
        // than three round trips. Saying so explicitly also stops EF Core's warning about it on every start.
        builder.UseNpgsql(connectionString, npgsql => npgsql.UseQuerySplittingBehavior(QuerySplittingBehavior.SingleQuery));

        // The event search's capped count (D-051) limits rows without an order on purpose: any 10,001 matches will do.
        // Every list orders explicitly (and tests check each order), so this warning would only repeat for each filter
        // combination; it stays visible at Debug.
        // A failed command or save is not an error by itself: the unit of work turns unique-key and concurrency failures
        // into 409 answers (a duplicate source name, two first sign-ins at once), and anything else reaches the global
        // exception handler, which logs it as an error with the exception (IS-032, IS-033).
        builder.ConfigureWarnings(warnings => warnings.Log(
            (CoreEventId.RowLimitingOperationWithoutOrderByWarning, LogLevel.Debug),
            (CoreEventId.SaveChangesFailed, LogLevel.Debug),
            (RelationalEventId.CommandError, LogLevel.Debug)));
    }

    /// <summary>A context outside dependency injection; the caller disposes it.</summary>
    public static PlatformDbContext Create(string connectionString)
    {
        var builder = new DbContextOptionsBuilder<PlatformDbContext>();
        Configure(builder, connectionString);
        return new PlatformDbContext(builder.Options);
    }
}
