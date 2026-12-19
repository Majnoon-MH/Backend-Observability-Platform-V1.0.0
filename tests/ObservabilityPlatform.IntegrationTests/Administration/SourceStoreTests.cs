using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Contracts.Administration;
using ObservabilityPlatform.Infrastructure.Administration;
using ObservabilityPlatform.Infrastructure.Identity;
using ObservabilityPlatform.IntegrationTests.Persistence.Support;
using ObservabilityPlatform.Testing.Builders;
using ObservabilityPlatform.Testing.Database;
using DomainSourceStatus = ObservabilityPlatform.Domain.Sources.SourceStatus;

namespace ObservabilityPlatform.IntegrationTests.Administration;

/// <summary>
/// The source adapters against PostgreSQL: the list query (order, filter, paging, key counts), the repository that the
/// commands use, the credential lookup of API-key authentication and the batched last-use writer.
/// </summary>
public sealed class SourceStoreTests(PostgresServerFixture server)
{
    private static readonly DateTimeOffset Now = TestData.Now.AddDays(1);

    [Fact]
    public async Task List_IsOrderedByNameIgnoringCase_FilteredByStatus_AndPaged()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await server.CreateDatabaseAsync(cancellationToken);
        foreach (var name in new[] { "delta", "Alpha", "charlie", "Bravo" })
        {
            await Seed.SaveAsync(database, TestData.Source(name), cancellationToken);
        }

        var disabled = TestData.Source("echo");
        disabled.Disable(TestData.Operator.UserId, TestData.Now).IsSuccess.ShouldBeTrue();
        await Seed.SaveAsync(database, disabled, cancellationToken);

        var firstPage = await ListAsync(database, status: null, page: 1, pageSize: 2);
        var lastPage = await ListAsync(database, status: null, page: 3, pageSize: 2);
        var onlyDisabled = await ListAsync(database, DomainSourceStatus.Disabled, page: 1, pageSize: 50);
        var beyondTheEnd = await ListAsync(database, status: null, page: 9, pageSize: 2);

        firstPage.Items.Select(item => item.Name).ShouldBe(["Alpha", "Bravo"]);
        firstPage.TotalCount.ShouldBe(5);
        firstPage.TotalPages.ShouldBe(3);
        (firstPage.Page, firstPage.PageSize).ShouldBe((1, 2));
        lastPage.Items.ShouldHaveSingleItem().Name.ShouldBe("echo");
        onlyDisabled.Items.ShouldHaveSingleItem().Status.ShouldBe(SourceStatus.Disabled);
        onlyDisabled.TotalCount.ShouldBe(1);
        beyondTheEnd.Items.ShouldBeEmpty();
        beyondTheEnd.TotalCount.ShouldBe(5);
    }

    [Fact]
    public async Task List_CountsOnlyUsableKeys_AndShowsTheLatestUse()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await server.CreateDatabaseAsync(cancellationToken);
        var source = TestData.Source("Orders");
        var usable = TestData.AddKey(source, "usable01", expiresAt: Now.AddDays(1));
        TestData.AddKey(source, "noexpiry");
        TestData.AddKey(source, "expired1", expiresAt: Now.AddSeconds(-1));
        var revoked = TestData.AddKey(source, "revoked1");
        source.RevokeKey(revoked.Id, TestData.Operator.UserId, TestData.Now).IsSuccess.ShouldBeTrue();
        usable.RecordUse(TestData.Now.AddHours(2)).ShouldBeTrue();
        revoked.RecordUse(TestData.Now.AddHours(1)).ShouldBeTrue();
        await Seed.SaveAsync(database, source, cancellationToken);
        await Seed.SaveAsync(database, TestData.Source("Unused"), cancellationToken);

        var items = (await ListAsync(database, status: null, page: 1, pageSize: 50)).Items;

        var orders = items.Single(item => item.Id == source.Id);
        orders.ActiveKeyCount.ShouldBe(2);
        orders.LastUsedAt.ShouldBe(TestData.Now.AddHours(2));
        orders.Description.ShouldBe(source.Description);
        orders.CreatedAt.ShouldBe(source.CreatedAt);
        var unused = items.Single(item => item.Name == "Unused");
        unused.ActiveKeyCount.ShouldBe(0);
        unused.LastUsedAt.ShouldBeNull();
    }

    [Fact]
    public async Task Details_ComeWithEveryKey_AndUnknownIdsFindNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await server.CreateDatabaseAsync(cancellationToken);
        var source = TestData.Source("Orders");
        TestData.AddKey(source, "first001");
        TestData.AddKey(source, "second01", expiresAt: Now.AddSeconds(-1));
        await Seed.SaveAsync(database, source, cancellationToken);

        await using var context = database.CreateApplicationDbContext();
        var queries = new SourceQueries(context, new FakeTimeProvider(Now));
        var details = (await queries.FindDetailsAsync(source.Id, cancellationToken))!;

        details.Name.ShouldBe("Orders");
        details.Keys.Select(key => (key.KeyId, key.Status)).ShouldBe(
            [("first001", SourceKeyStatus.Active), ("second01", SourceKeyStatus.Expired)], ignoreOrder: true);
        (await queries.FindDetailsAsync(TestData.NewId(), cancellationToken)).ShouldBeNull();
    }

    [Fact]
    public async Task TheRepository_LoadsKeys_AndStoresAKeyAddedToALoadedSource()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await server.CreateDatabaseAsync(cancellationToken);
        var source = TestData.Source("Orders");
        TestData.AddKey(source, "existing");
        await Seed.SaveAsync(database, source, cancellationToken);

        await using (var context = database.CreateApplicationDbContext())
        {
            var repository = new SourceRepository(context);
            var loaded = (await repository.FindAsync(source.Id, cancellationToken))!;
            loaded.Keys.ShouldHaveSingleItem().KeyId.ShouldBe("existing");
            TestData.AddKey(loaded, "added001");
            repository.Add(TestData.Source("Payments"));
            await context.SaveChangesAsync(cancellationToken);
            (await repository.FindAsync(TestData.NewId(), cancellationToken)).ShouldBeNull();
        }

        await using var reader = database.CreateApplicationDbContext();
        (await reader.SourceApiKeys.Where(key => key.SourceId == source.Id).Select(key => key.KeyId).ToListAsync(cancellationToken))
            .ShouldBe(["existing", "added001"], ignoreOrder: true);
        (await reader.Sources.CountAsync(cancellationToken)).ShouldBe(2);
    }

    [Fact]
    public async Task TheCredentialLookup_FindsTheKeyWithItsSourceNameAndStatus()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await server.CreateDatabaseAsync(cancellationToken);
        var source = TestData.Source("Orders");
        var key = TestData.AddKey(source, "lookup01", secret: "the-secret");
        source.Disable(TestData.Operator.UserId, TestData.Now).IsSuccess.ShouldBeTrue();
        await Seed.SaveAsync(database, source, cancellationToken);

        await using var context = database.CreateApplicationDbContext();
        var store = new SourceCredentialStore(context);
        var credential = (await store.FindAsync("lookup01", cancellationToken))!;

        credential.Key.Id.ShouldBe(key.Id);
        credential.Key.SecretHashMatches(TestData.SecretHash("the-secret")).ShouldBeTrue();
        credential.SourceName.ShouldBe("Orders");
        credential.SourceStatus.ShouldBe(DomainSourceStatus.Disabled);
        (await store.FindAsync("unknown1", cancellationToken)).ShouldBeNull();
        context.ChangeTracker.Entries().ShouldBeEmpty();
    }

    [Fact]
    public async Task TheUsageWriter_WritesEveryKeyInOneGo_AndNeverMovesATimeBackwards()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await server.CreateDatabaseAsync(cancellationToken);
        var source = TestData.Source("Orders");
        var recent = TestData.AddKey(source, "recent01");
        var unused = TestData.AddKey(source, "unused01");
        var untouched = TestData.AddKey(source, "untouch1");
        recent.RecordUse(TestData.Now.AddHours(3)).ShouldBeTrue();
        await Seed.SaveAsync(database, source, cancellationToken);

        await using (var context = database.CreateApplicationDbContext())
        {
            var writer = new ApiKeyUsageWriter(context);
            await writer.WriteAsync([], cancellationToken);
            await writer.WriteAsync(
                [
                    new(recent.Id, TestData.Now.AddHours(1)),
                    new(unused.Id, new DateTimeOffset(2026, 12, 19, 14, 30, 0, TimeSpan.FromHours(2))),
                    new(TestData.NewId(), TestData.Now),
                ],
                cancellationToken);
            await Should.ThrowAsync<ArgumentNullException>(() => writer.WriteAsync(null!, cancellationToken));
        }

        await using var reader = database.CreateApplicationDbContext();
        var lastUses = await reader.SourceApiKeys.ToDictionaryAsync(key => key.Id, key => key.LastUsedAt, cancellationToken);
        lastUses[recent.Id].ShouldBe(TestData.Now.AddHours(3));
        lastUses[unused.Id].ShouldBe(new DateTimeOffset(2026, 12, 19, 12, 30, 0, TimeSpan.Zero));
        lastUses[untouched.Id].ShouldBeNull();
    }

    private static async Task<Contracts.Common.PagedResponse<SourceListItem>> ListAsync(
        TestDatabase database, DomainSourceStatus? status, int page, int pageSize)
    {
        await using var context = database.CreateApplicationDbContext();
        var request = PageRequest.Create(page, pageSize).Value;
        return await new SourceQueries(context, new FakeTimeProvider(Now)).ListAsync(status, request, TestContext.Current.CancellationToken);
    }
}
