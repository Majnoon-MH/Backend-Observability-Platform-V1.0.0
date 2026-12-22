using System.Net;
using Npgsql;
using ObservabilityPlatform.FunctionalTests.Support;
using ObservabilityPlatform.Testing.Database;
using ObservabilityPlatform.Testing.Identity;

namespace ObservabilityPlatform.FunctionalTests.Hosting;

/// <summary>
/// A request that takes too long is cancelled, its database query included, and answered with <c>504</c> (D-063). The
/// slow database is real: another session holds a lock that the request's query waits for.
/// </summary>
public sealed class RequestTimeoutTests(RequestTimeoutTests.ShortTimeoutFixture api) : IClassFixture<RequestTimeoutTests.ShortTimeoutFixture>
{
    private const string IncidentsPath = "/api/v1/incidents";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ASlowRequest_IsCancelledInTheDatabaseToo_AndAnsweredWith504()
    {
        using var client = api.CreateClientFor(TestPersonas.Operator);
        using var request = new HttpRequestMessage(HttpMethod.Get, IncidentsPath);
        request.Headers.Add("Origin", ApiFixture.AllowedOrigin);
        await using (var blocker = await LockIncidentsAsync())
        {
            using var response = await client.SendAsync(request, Cancel);

            var problem = await response.ShouldBeProblemAsync(504, "timeout");
            problem.GetProperty("title").GetString().ShouldBe("The request took too long");
            response.Headers.Contains("X-Correlation-ID").ShouldBeTrue();
            response.Headers.GetValues("X-Content-Type-Options").ShouldBe(["nosniff"]);
            response.Headers.GetValues("Access-Control-Allow-Origin").ShouldBe([ApiFixture.AllowedOrigin]);
            (await WaitingQueriesAsync()).ShouldBe(0, "the database must stop working on a cancelled request");
        }

        using var afterwards = await client.GetAsync(IncidentsPath, Cancel);
        afterwards.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ADatabaseCommandThatGivesUpFirst_IsAnsweredTheSameWay()
    {
        await using var factory = new FunctionalApiFactory(api.Database.ApplicationConnectionString + ";Command Timeout=1");
        using var client = factory.CreateClientFor(TestPersonas.Operator);
        await using var blocker = await LockIncidentsAsync();

        using var response = await client.GetAsync(IncidentsPath, Cancel);

        await response.ShouldBeProblemAsync(504, "timeout");
    }

    private async Task<NpgsqlConnection> LockIncidentsAsync()
    {
        var connection = new NpgsqlConnection(api.Database.OwnerConnectionString);
        await connection.OpenAsync(Cancel);
        await using var command = new NpgsqlCommand("BEGIN; LOCK TABLE incidents IN ACCESS EXCLUSIVE MODE;", connection);
        await command.ExecuteNonQueryAsync(Cancel);
        return connection;
    }

    private async Task<long> WaitingQueriesAsync()
    {
        await using var connection = new NpgsqlConnection(api.Database.OwnerConnectionString);
        await connection.OpenAsync(Cancel);
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM pg_locks WHERE NOT granted AND relation = 'incidents'::regclass", connection);
        return (long)(await command.ExecuteScalarAsync(Cancel))!;
    }

    public sealed class ShortTimeoutFixture(PostgresServerFixture server) : ApiFixture(server)
    {
        protected override IReadOnlyDictionary<string, string?> ExtraSettings { get; } =
            new Dictionary<string, string?> { ["RequestLimits:Timeout"] = "00:00:02" };
    }
}
