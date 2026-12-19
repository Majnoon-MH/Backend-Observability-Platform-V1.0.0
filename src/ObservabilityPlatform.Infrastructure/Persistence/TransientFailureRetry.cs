using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ObservabilityPlatform.Infrastructure.Persistence;

/// <summary>
/// Runs a transaction again when PostgreSQL aborted it because of a deadlock (<c>40P01</c>) or a serialization failure
/// (<c>40001</c>), at most <see cref="MaxAttempts"/> times (D-015). Only for idempotent work: the aborted attempt left
/// nothing behind, and the next one starts from scratch.
/// </summary>
internal sealed partial class TransientFailureRetry(TimeProvider timeProvider, ILogger<TransientFailureRetry> logger)
{
    public const int MaxAttempts = 3;

    /// <summary>The wait before the second attempt; it grows by this much per attempt, plus up to 25 ms of jitter.</summary>
    public static readonly TimeSpan DelayStep = TimeSpan.FromMilliseconds(25);

    public async Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await work(cancellationToken);
            }
            catch (PostgresException exception) when (IsTransient(exception) && attempt < MaxAttempts)
            {
                LogRetry(logger, exception.SqlState, attempt, MaxAttempts);
                await Task.Delay(DelayAfter(attempt), timeProvider, cancellationToken);
            }
        }
    }

    public static bool IsTransient(PostgresException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception.SqlState is PostgresErrorCodes.DeadlockDetected or PostgresErrorCodes.SerializationFailure;
    }

    /// <summary>Jittered, so two transactions that deadlocked each other don't retry in lockstep.</summary>
    public static TimeSpan DelayAfter(int attempt) =>
        (DelayStep * attempt) + TimeSpan.FromMilliseconds(RandomNumberGenerator.GetInt32(0, 25));

    [LoggerMessage(EventId = 120, Level = LogLevel.Warning,
        Message = "The transaction was aborted with SQL state {SqlState} on attempt {Attempt} of {MaxAttempts}; retrying.")]
    private static partial void LogRetry(ILogger logger, string sqlState, int attempt, int maxAttempts);
}
