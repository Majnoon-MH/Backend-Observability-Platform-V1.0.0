using System.Net;
using ObservabilityPlatform.Contracts.Administration;
using ObservabilityPlatform.Contracts.Common;
using ObservabilityPlatform.Contracts.Identity;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.FunctionalTests.Support;
using ObservabilityPlatform.Testing.Identity;

namespace ObservabilityPlatform.FunctionalTests.Identity;

/// <summary>
/// <c>GET /api/v1/me/sources</c> (D-053): the choices for a source filter. Everyone sees exactly the sources in their
/// scope, by name ignoring case, with their status; nobody needs the administrators' <c>sources.read</c>.
/// </summary>
public sealed class VisibleSourcesTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    public const string Path = "/api/v1/me/sources";

    private static readonly TestPersona LimitedAuditor = new("scoped-auditor-1", "Lee Limited", [], AllSources: false);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task APersonForEverySource_SeesThemAll_ByNameIgnoringCase_WithTheirStatus()
    {
        var suffix = Guid.NewGuid().ToString("N");
        var second = await api.RegisterSourceAsync($"Visible b {suffix}");
        var first = await api.RegisterSourceAsync($"visible A {suffix}");
        var third = await api.RegisterSourceAsync($"Visible C {suffix}");
        await api.ChangeSourceStatusAsync(third.Id, "disable");
        using var client = api.CreateClientFor(TestPersonas.Operator);

        var listed = await ListAsync(client, "?pageSize=200");

        listed.Items.Where(source => source.Name.EndsWith(suffix, StringComparison.Ordinal)).ShouldBe(
        [
            new VisibleSource(first.Id, first.Name, SourceStatus.Active),
            new VisibleSource(second.Id, second.Name, SourceStatus.Active),
            new VisibleSource(third.Id, third.Name, SourceStatus.Disabled),
        ]);
        listed.TotalCount.ShouldBe(listed.Items.Count);
    }

    [Fact]
    public async Task APersonLimitedToSomeSources_SeesOnlyThose_AndAPersonWithoutAnySeesNone()
    {
        var mine = await api.RegisterSourceAsync();
        await api.RegisterSourceAsync();
        await TestUsers.GrantAsync(api, LimitedAuditor, [Role.Auditor], [mine.Id]);
        using var limited = api.CreateClientFor(LimitedAuditor);
        using var newcomer = api.CreateClientFor(TestPersonas.Newcomer);
        using var administrator = api.CreateClientFor(TestPersonas.Administrator);

        (await ListAsync(limited)).Items.ShouldBe([new VisibleSource(mine.Id, mine.Name, SourceStatus.Active)]);
        (await ListAsync(newcomer)).TotalCount.ShouldBe(0);
        (await ListAsync(administrator)).TotalCount.ShouldBe(0, "an administrator without source access manages sources through /admin/sources");
    }

    [Fact]
    public async Task InvalidPaging_IsExplained_UnderEachParameter()
    {
        using var client = api.CreateClientFor(TestPersonas.Operator);

        using var response = await client.GetAsync(Path + "?page=0&pageSize=201", Cancel);

        var problem = await response.ShouldBeProblemAsync(400, "validation-failed");
        problem.GetProperty("errors").EnumerateObject().Select(field => field.Name).ShouldBe(["page", "pageSize"], ignoreOrder: true);
    }

    private static async Task<PagedResponse<VisibleSource>> ListAsync(HttpClient client, string query = "")
    {
        using var response = await client.GetAsync(Path + query, Cancel);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.ReadJsonAsync<PagedResponse<VisibleSource>>();
    }
}
