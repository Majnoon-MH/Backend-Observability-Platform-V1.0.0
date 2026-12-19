using ObservabilityPlatform.Api.Hosting;
using ObservabilityPlatform.Application.Identity;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.Testing.Builders;

namespace ObservabilityPlatform.UnitTests.Application.Identity;

public sealed class BootstrapOptionsTests
{
    [Fact]
    public void InitialAccess_IsFoundBySubject_ComparedExactly()
    {
        var options = new BootstrapOptions();
        options.Users.Add(new BootstrapUser { Subject = "Person-1", Roles = { Role.Operator } });

        options.InitialAccessFor("Person-1")!.Roles.ShouldBe([Role.Operator]);
        options.InitialAccessFor("person-1").ShouldBeNull();
    }

    [Theory]
    [InlineData(null, "root", false)]
    [InlineData(" ", " ", false)]
    [InlineData("root", "root", true)]
    [InlineData("root", "Root", false)]
    public void TheSuperAdministratorSubject_MatchesExactly_AndOnlyWhenSet(string? configured, string subject, bool expected) =>
        new BootstrapOptions { SuperAdministratorSubject = configured }.IsSuperAdministrator(subject).ShouldBe(expected);

    [Fact]
    public void Validate_AcceptsAnEmptyOrCorrectSection()
    {
        new BootstrapOptions().Validate().ShouldBeEmpty();
        var options = new BootstrapOptions();
        options.Users.Add(new BootstrapUser { Subject = "a", Roles = { Role.Operator }, AllSources = true });
        options.Users.Add(new BootstrapUser { Subject = "b", SourceIds = { TestData.NewId() } });
        options.Validate().ShouldBeEmpty();
        new BootstrapOptionsValidator().Validate(null, options).Succeeded.ShouldBeTrue();
    }

    [Fact]
    public void Validate_ListsEveryProblem()
    {
        var options = new BootstrapOptions();
        options.Users.Add(new BootstrapUser { Subject = " " });
        options.Users.Add(new BootstrapUser { Subject = "a", Roles = { (Role)99 } });
        options.Users.Add(new BootstrapUser { Subject = "b", AllSources = true, SourceIds = { TestData.NewId() } });
        options.Users.Add(new BootstrapUser { Subject = "a" });

        var errors = options.Validate();

        errors.ShouldBe(
        [
            "Bootstrap:Users:0:Subject is required.",
            "Bootstrap:Users:1:Roles contains an unknown role.",
            "Bootstrap:Users:2: give either AllSources or SourceIds, not both.",
            "Bootstrap:Users lists subject 'a' more than once.",
        ]);
        var result = new BootstrapOptionsValidator().Validate(null, options);
        result.Failed.ShouldBeTrue();
        result.Failures!.Count().ShouldBe(4);
        Should.Throw<ArgumentNullException>(() => new BootstrapOptionsValidator().Validate(null, null!));
    }
}
