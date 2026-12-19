using ObservabilityPlatform.Domain.Events;

namespace ObservabilityPlatform.UnitTests.Domain.Events;

public sealed class SeverityAndCategoryTests
{
    [Fact]
    public void Severities_AreOrderedLeastSevereFirst_WithStableNumbers()
    {
        Severities.All.ShouldBe([Severity.Information, Severity.Warning, Severity.Error, Severity.Critical]);
        Severities.All.Select(severity => (int)severity).ShouldBe([0, 1, 2, 3]);
    }

    [Theory]
    [InlineData(Severity.Information, false)]
    [InlineData(Severity.Warning, false)]
    [InlineData(Severity.Error, true)]
    [InlineData(Severity.Critical, true)]
    public void IsFailure_MeansErrorOrCritical(Severity severity, bool expected) =>
        severity.IsFailure().ShouldBe(expected);

    [Theory]
    [InlineData(Severity.Warning, Severity.Error, Severity.Error)]
    [InlineData(Severity.Critical, Severity.Information, Severity.Critical)]
    [InlineData(Severity.Warning, Severity.Warning, Severity.Warning)]
    public void Max_IsTheMoreSevere(Severity first, Severity second, Severity expected) =>
        Severities.Max(first, second).ShouldBe(expected);

    [Theory]
    [InlineData("Error", Severity.Error)]
    [InlineData("critical", Severity.Critical)]
    [InlineData("INFORMATION", Severity.Information)]
    [InlineData("wArNiNg", Severity.Warning)]
    public void Severity_TryParse_AcceptsNamesIgnoringCase(string value, Severity expected)
    {
        Severities.TryParse(value, out var severity).ShouldBeTrue();
        severity.ShouldBe(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2")]
    [InlineData("Fatal")]
    [InlineData("Info")]
    [InlineData(" Error")]
    public void Severity_TryParse_RejectsNumbersAndUnknownNames(string? value) =>
        Severities.TryParse(value, out _).ShouldBeFalse();

    [Fact]
    public void ErrorCategories_ListEveryCategoryOnce_WithOtherLast()
    {
        ErrorCategories.All.ShouldBeUnique();
        ErrorCategories.All.Count.ShouldBe(Enum.GetValues<ErrorCategory>().Length);
        ErrorCategories.All[^1].ShouldBe(ErrorCategory.Other);
        ((int)ErrorCategory.Other).ShouldBe(0);
    }

    [Theory]
    [InlineData("Database", ErrorCategory.Database)]
    [InlineData("externalservice", ErrorCategory.ExternalService)]
    [InlineData("RATELIMITED", ErrorCategory.RateLimited)]
    public void ErrorCategory_TryParse_AcceptsNamesIgnoringCase(string value, ErrorCategory expected)
    {
        ErrorCategories.TryParse(value, out var category).ShouldBeTrue();
        category.ShouldBe(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("external-service")]
    [InlineData("4")]
    [InlineData("Network")]
    public void ErrorCategory_TryParse_IsStrict(string? value) =>
        ErrorCategories.TryParse(value, out _).ShouldBeFalse();

    [Theory]
    [InlineData("external-service", ErrorCategory.ExternalService)]
    [InlineData("External Service", ErrorCategory.ExternalService)]
    [InlineData("rate_limited", ErrorCategory.RateLimited)]
    [InlineData("not-found", ErrorCategory.NotFound)]
    [InlineData("Timeout", ErrorCategory.Timeout)]
    [InlineData("other", ErrorCategory.Other)]
    public void ParseReported_IgnoresCaseSpacesHyphensAndUnderscores(string value, ErrorCategory expected)
    {
        ErrorCategories.ParseReported(value, out var recognized).ShouldBe(expected);
        recognized.ShouldBeTrue();
    }

    [Theory]
    [InlineData("Network")]
    [InlineData("")]
    [InlineData("4")]
    [InlineData("---")]
    public void ParseReported_UnknownValue_IsOtherAndNotRecognized(string value)
    {
        ErrorCategories.ParseReported(value, out var recognized).ShouldBe(ErrorCategory.Other);
        recognized.ShouldBeFalse();
    }

    [Fact]
    public void ParseReported_Null_Throws() =>
        Should.Throw<ArgumentNullException>(() => ErrorCategories.ParseReported(null!, out _));
}
