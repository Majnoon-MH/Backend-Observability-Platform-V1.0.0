using Microsoft.Extensions.Logging;
using Npgsql;
using ObservabilityPlatform.Infrastructure.Persistence;
using ObservabilityPlatform.Testing.Logging;

namespace ObservabilityPlatform.UnitTests.Infrastructure.Persistence;

/// <summary>Deadlocks and serialization failures are retried a few times (D-015, D-046); nothing else is.</summary>
public sealed class TransientFailureRetryTests : IDisposable
{
    private readonly CapturedLogs _logs = new();
    private readonly ILoggerFactory _loggerFactory;
    private readonly TransientFailureRetry _retry;

    public TransientFailureRetryTests()
    {
        _loggerFactory = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(_logs));
        _retry = new TransientFailureRetry(TimeProvider.System, _loggerFactory.CreateLogger<TransientFailureRetry>());
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose() => _loggerFactory.Dispose();

    [Fact]
    public async Task WorkThatSucceeds_RunsOnce()
    {
        var calls = 0;

        var result = await _retry.ExecuteAsync(_ => Task.FromResult(++calls), Cancel);

        result.ShouldBe(1);
        _logs.Lines.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(PostgresErrorCodes.DeadlockDetected)]
    [InlineData(PostgresErrorCodes.SerializationFailure)]
    public async Task ATransientFailure_IsRetried_AndLogged(string sqlState)
    {
        var calls = 0;

        var result = await _retry.ExecuteAsync(
            _ => ++calls < TransientFailureRetry.MaxAttempts ? throw Failure(sqlState) : Task.FromResult("done"),
            Cancel);

        result.ShouldBe("done");
        calls.ShouldBe(3);
        _logs.Lines.Count.ShouldBe(2);
        _logs.Lines.ShouldAllBe(line => line.StartsWith("Warning ", StringComparison.Ordinal) && line.Contains("[120]", StringComparison.Ordinal));
        _logs.Lines[0].ShouldContain($"SQL state {sqlState} on attempt 1 of 3");
        _logs.Lines[1].ShouldContain($"SQL state {sqlState} on attempt 2 of 3");
    }

    [Fact]
    public async Task AFailureThatKeepsHappening_IsThrownAfterTheLastAttempt()
    {
        var calls = 0;

        var exception = await Should.ThrowAsync<PostgresException>(() => _retry.ExecuteAsync<int>(
            _ => throw Failure(PostgresErrorCodes.DeadlockDetected, $"attempt {++calls}"), Cancel));

        calls.ShouldBe(TransientFailureRetry.MaxAttempts);
        exception.MessageText.ShouldBe("attempt 3");
    }

    [Fact]
    public async Task OtherFailures_AreNotRetried()
    {
        var calls = 0;

        await Should.ThrowAsync<PostgresException>(() => _retry.ExecuteAsync<int>(
            _ => { calls++; throw Failure(PostgresErrorCodes.UniqueViolation); }, Cancel));
        await Should.ThrowAsync<InvalidOperationException>(() => _retry.ExecuteAsync<int>(
            _ => { calls++; throw new InvalidOperationException("no"); }, Cancel));

        calls.ShouldBe(2);
        _logs.Lines.ShouldBeEmpty();
    }

    [Fact]
    public async Task TheWorkGetsTheToken_AndCancellingStopsTheWaitBeforeARetry()
    {
        using var source = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        CancellationToken seen = default;

        await Should.ThrowAsync<OperationCanceledException>(() => _retry.ExecuteAsync<int>(
            token =>
            {
                seen = token;
                source.Cancel();
                throw Failure(PostgresErrorCodes.DeadlockDetected);
            },
            source.Token));

        seen.ShouldBe(source.Token);
    }

    [Theory]
    [InlineData(PostgresErrorCodes.DeadlockDetected, true)]
    [InlineData(PostgresErrorCodes.SerializationFailure, true)]
    [InlineData(PostgresErrorCodes.UniqueViolation, false)]
    [InlineData(PostgresErrorCodes.QueryCanceled, false)]
    public void IsTransient_KnowsTheRetryableStates(string sqlState, bool expected)
    {
        TransientFailureRetry.IsTransient(Failure(sqlState)).ShouldBe(expected);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void TheDelay_GrowsPerAttempt_WithBoundedJitter(int attempt)
    {
        for (var sample = 0; sample < 50; sample++)
        {
            var delay = TransientFailureRetry.DelayAfter(attempt);

            delay.ShouldBeGreaterThanOrEqualTo(TransientFailureRetry.DelayStep * attempt);
            delay.ShouldBeLessThan((TransientFailureRetry.DelayStep * attempt) + TimeSpan.FromMilliseconds(25));
        }
    }

    [Fact]
    public async Task Arguments_AreChecked()
    {
        await Should.ThrowAsync<ArgumentNullException>(() => _retry.ExecuteAsync<int>(null!, Cancel));
        Should.Throw<ArgumentNullException>(() => TransientFailureRetry.IsTransient(null!));
    }

    private static PostgresException Failure(string sqlState, string message = "aborted") =>
        new(message, "ERROR", "ERROR", sqlState);
}
