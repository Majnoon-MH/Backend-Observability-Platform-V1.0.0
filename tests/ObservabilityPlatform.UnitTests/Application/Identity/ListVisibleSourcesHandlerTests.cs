using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Application.Identity;
using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.Testing.Builders;

namespace ObservabilityPlatform.UnitTests.Application.Identity;

/// <summary><c>GET /me/sources</c> (D-053): the person's own sources, paged like every list.</summary>
public sealed class ListVisibleSourcesHandlerTests
{
    private static readonly Guid First = TestData.NewId();
    private static readonly Guid Second = TestData.NewId();

    private readonly FakeSourceDirectory _directory = new(First, Second);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task APersonWithAListOfSources_SeesOnlyThose()
    {
        var result = await new ListVisibleSourcesHandler(_directory).HandleAsync(Person(allSources: false, Second), page: null, pageSize: null, Cancel);

        result.Value.Items.Select(source => source.Id).ShouldBe([Second]);
        (result.Value.Page, result.Value.PageSize, result.Value.TotalCount, result.Value.TotalPages).ShouldBe((1, 50, 1, 1));
        var (scope, page) = _directory.Listings.ShouldHaveSingleItem();
        (scope.AllSources, page).ShouldBe((false, PageRequest.First));
    }

    [Fact]
    public async Task APersonWithEverySource_SeesThemAll_PageByPage()
    {
        var result = await new ListVisibleSourcesHandler(_directory).HandleAsync(Person(allSources: true), page: 2, pageSize: 1, Cancel);

        result.Value.Items.Select(source => source.Id).ShouldBe([Second]);
        (result.Value.TotalCount, result.Value.TotalPages).ShouldBe((2, 2));
        _directory.Listings.ShouldHaveSingleItem().Scope.AllSources.ShouldBeTrue();
    }

    [Fact]
    public async Task APersonWithoutSources_GetsAnEmptyList()
    {
        var result = await new ListVisibleSourcesHandler(_directory).HandleAsync(Person(allSources: false), page: null, pageSize: null, Cancel);

        (result.Value.Items.Count, result.Value.TotalCount, result.Value.TotalPages).ShouldBe((0, 0, 0));
    }

    [Fact]
    public async Task InvalidPaging_IsExplained_WithoutReadingAnything()
    {
        var result = await new ListVisibleSourcesHandler(_directory).HandleAsync(Person(allSources: true), page: 0, pageSize: 201, Cancel);

        result.Error!.Code.ShouldBe(DomainErrorCodes.ValidationFailed);
        result.Error.Flatten().Select(error => error.Target).ShouldBe(["page", "pageSize"]);
        _directory.Listings.ShouldBeEmpty();
    }

    [Fact]
    public async Task AMissingPerson_IsAProgrammingError() =>
        await Should.ThrowAsync<ArgumentNullException>(() => new ListVisibleSourcesHandler(_directory).HandleAsync(null!, null, null, Cancel));

    private static SignedInUser Person(bool allSources, params Guid[] sourceIds) => new()
    {
        Id = TestData.NewId(),
        DisplayName = "Tess Tester",
        Status = UserStatus.Active,
        Roles = new HashSet<Role> { Role.Operator },
        Permissions = PermissionCatalog.For([Role.Operator]),
        AllSources = allSources,
        SourceIds = sourceIds.ToHashSet(),
        MfaAuthenticated = false,
    };
}
