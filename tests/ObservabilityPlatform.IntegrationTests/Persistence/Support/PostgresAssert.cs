using Npgsql;

namespace ObservabilityPlatform.IntegrationTests.Persistence.Support;

/// <summary>Asserts that PostgreSQL itself rejected an operation, with the expected SQLSTATE and constraint.</summary>
internal static class PostgresAssert
{
    public static async Task<PostgresException> RejectsAsync(Func<Task> action, string sqlState, string? constraintName = null)
    {
        var exception = await Should.ThrowAsync<Exception>(action);

        var postgres = Find(exception)
            ?? throw new ShouldAssertException($"Expected a PostgresException but got {exception.GetType().Name}: {exception.Message}");
        postgres.SqlState.ShouldBe(sqlState, postgres.MessageText);
        if (constraintName is not null)
        {
            postgres.ConstraintName.ShouldBe(constraintName, postgres.MessageText);
        }

        return postgres;
    }

    private static PostgresException? Find(Exception? exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgres)
            {
                return postgres;
            }
        }

        return null;
    }
}
