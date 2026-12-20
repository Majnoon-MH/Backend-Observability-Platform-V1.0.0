using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Application.Identity;
using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.Testing.Builders;

namespace ObservabilityPlatform.UnitTests.Application.Common;

/// <summary>
/// Record-level access (ARCHITECTURE section 9.3): the scope every query applies, the check of a query's source
/// filter (unknown and out-of-scope sources answered alike), and the strict times of query strings.
/// </summary>
public sealed class SourceScopeAndFilterTests
{
    private static readonly Guid Mine = TestData.NewId();
    private static readonly Guid Theirs = TestData.NewId();
    private static readonly Guid Unknown = TestData.NewId();

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public void AScope_IsEverySource_OrExactlyTheListedOnes()
    {
        SourceScope.All.AllSources.ShouldBeTrue();
        SourceScope.All.SourceIds.ShouldBeEmpty();
        SourceScope.All.Includes(Unknown).ShouldBeTrue();

        var only = SourceScope.Only([Mine, Mine]);
        only.AllSources.ShouldBeFalse();
        only.SourceIds.ShouldBe([Mine]);
        only.Includes(Mine).ShouldBeTrue();
        only.Includes(Theirs).ShouldBeFalse();

        SourceScope.Only([]).Includes(Mine).ShouldBeFalse();
        Should.Throw<ArgumentNullException>(() => SourceScope.Only(null!));
    }

    [Fact]
    public void APersonsScope_ComesFromTheirRecord()
    {
        var everything = User(allSources: true, Mine);
        var listed = User(allSources: false, Mine);

        everything.Scope.AllSources.ShouldBeTrue();
        listed.Scope.AllSources.ShouldBeFalse();
        listed.Scope.SourceIds.ShouldBe([Mine]);
        listed.CanAccessSource(Mine).ShouldBeTrue();
        listed.CanAccessSource(Theirs).ShouldBeFalse();
    }

    [Fact]
    public async Task NoSourceFilter_IsAlwaysFine_WithoutALookup()
    {
        var directory = new FakeSourceDirectory(Mine);

        (await new SourceFilter(directory).CheckAsync(new HashSet<Guid>(), SourceScope.Only([]), Cancel)).IsSuccess.ShouldBeTrue();

        directory.Lookups.ShouldBe(0);
    }

    [Fact]
    public async Task WithAnExplicitScope_OnlyListedSourcesPass_AndNothingIsLookedUp()
    {
        var directory = new FakeSourceDirectory(Mine, Theirs);
        var filter = new SourceFilter(directory);
        var scope = SourceScope.Only([Mine]);

        (await filter.CheckAsync(new HashSet<Guid> { Mine }, scope, Cancel)).IsSuccess.ShouldBeTrue();
        var refused = await filter.CheckAsync(new HashSet<Guid> { Mine, Theirs, Unknown }, scope, Cancel);

        refused.IsFailure.ShouldBeTrue();
        refused.Error.Code.ShouldBe(DomainErrorCodes.ValidationFailed);
        var errors = refused.Error.Flatten();
        errors.ShouldAllBe(error => error.Target == SourceFilter.Target);
        errors.Select(error => error.Message).ShouldBe(
            [.. new[] { Theirs, Unknown }.Order().Select(SourceFilter.UnavailableMessage)]);
        directory.Lookups.ShouldBe(0);
    }

    [Fact]
    public async Task WithEverySourceInScope_UnknownSourcesAreRefused_WithTheSameMessage()
    {
        var directory = new FakeSourceDirectory(Mine, Theirs);
        var filter = new SourceFilter(directory);

        (await filter.CheckAsync(new HashSet<Guid> { Mine, Theirs }, SourceScope.All, Cancel)).IsSuccess.ShouldBeTrue();
        var refused = await filter.CheckAsync(new HashSet<Guid> { Mine, Unknown }, SourceScope.All, Cancel);

        refused.Error!.Message.ShouldBe(SourceFilter.UnavailableMessage(Unknown));
        refused.Error.Target.ShouldBe(SourceFilter.Target);
        directory.Lookups.ShouldBe(2);
        SourceFilter.UnavailableMessage(Unknown).ShouldBe($"The source {Unknown} doesn't exist or isn't one you can see.");
    }

    [Fact]
    public async Task TheFilterCheck_RejectsMissingArguments()
    {
        var filter = new SourceFilter(new FakeSourceDirectory());

        await Should.ThrowAsync<ArgumentNullException>(() => filter.CheckAsync(null!, SourceScope.All, Cancel));
        await Should.ThrowAsync<ArgumentNullException>(() => filter.CheckAsync(new HashSet<Guid>(), null!, Cancel));
    }

    [Theory]
    [InlineData("2026-12-19T10:00Z", "2026-12-19T10:00:00+00:00")]
    [InlineData("2026-12-19T10:00:00Z", "2026-12-19T10:00:00+00:00")]
    [InlineData("2026-12-19T10:00:00.1234567Z", "2026-12-19T10:00:00.1234567+00:00")]
    [InlineData("2026-12-19T11:00:00+01:00", "2026-12-19T11:00:00+01:00")]
    [InlineData("2026-12-19T05:30:00.5-04:30", "2026-12-19T05:30:00.5-04:30")]
    public void ATimeWithATimeZone_IsRead_Exactly(string text, string expected)
    {
        QueryValues.TryParseTimestamp(text, out var value).ShouldBeTrue();

        value.ShouldBe(DateTimeOffset.Parse(expected, System.Globalization.CultureInfo.InvariantCulture));
        value.Offset.ShouldBe(DateTimeOffset.Parse(expected, System.Globalization.CultureInfo.InvariantCulture).Offset);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2026-12-19")]
    [InlineData("2026-12-19T10:00:00")]
    [InlineData("2026-12-19T10:00:00z")]
    [InlineData("2026-12-19 10:00:00Z")]
    [InlineData("2026-12-19T10:00:00 01:00")]
    [InlineData("2026-12-19T10:00:00+0100")]
    [InlineData("2026-12-19T25:00:00Z")]
    [InlineData("2026-02-30T10:00:00Z")]
    [InlineData("12/19/2026 10:00:00 +00:00")]
    [InlineData("yesterday")]
    [InlineData("Z")]
    public void AnythingElse_IsRefused(string? text)
    {
        QueryValues.TryParseTimestamp(text, out var value).ShouldBeFalse();
        value.ShouldBe(default);
    }

    private static SignedInUser User(bool allSources, params Guid[] sourceIds) => new()
    {
        Id = TestData.NewId(),
        DisplayName = "Olivia Operator",
        Status = UserStatus.Active,
        Roles = new HashSet<Role> { Role.Operator },
        Permissions = PermissionCatalog.For([Role.Operator]),
        AllSources = allSources,
        SourceIds = sourceIds.ToHashSet(),
        MfaAuthenticated = false,
    };
}
