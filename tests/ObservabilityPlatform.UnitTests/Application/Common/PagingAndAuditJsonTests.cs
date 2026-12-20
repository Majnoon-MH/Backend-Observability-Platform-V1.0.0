using System.Globalization;
using ObservabilityPlatform.Application.Common;
using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Domain.Sources;

namespace ObservabilityPlatform.UnitTests.Application.Common;

public sealed class PagingAndAuditJsonTests
{
    [Fact]
    public void Create_DefaultsToTheFirstPageOfFifty()
    {
        var page = PageRequest.Create(null, null).Value;

        page.Page.ShouldBe(1);
        page.PageSize.ShouldBe(PageRequest.DefaultPageSize);
        page.Skip.ShouldBe(0);
        PageRequest.First.ShouldBe(page);
    }

    [Theory]
    [InlineData(3, 20, 40)]
    [InlineData(50, 200, 9_800)]
    [InlineData(10_000, 1, 9_999)]
    public void Create_AcceptsPagesUpToTheDepthLimit(int page, int pageSize, int skip) =>
        PageRequest.Create(page, pageSize).Value.Skip.ShouldBe(skip);

    [Theory]
    [InlineData(0, 50, "page")]
    [InlineData(-1, 50, "page")]
    [InlineData(1, 0, "pageSize")]
    [InlineData(1, 201, "pageSize")]
    [InlineData(51, 200, "page")]
    [InlineData(int.MaxValue, 200, "page")]
    public void Create_RefusesOutOfRangeValues_NamingTheField(int page, int pageSize, string target)
    {
        var error = PageRequest.Create(page, pageSize).Error!;

        error.Code.ShouldBe(DomainErrorCodes.ValidationFailed);
        error.Target.ShouldBe(target);
    }

    [Fact]
    public void Create_ReportsBothFields_WhenBothAreWrong() =>
        PageRequest.Create(0, 0).Error!.Flatten().Select(error => error.Target).ShouldBe(["page", "pageSize"]);

    [Theory]
    [InlineData("de-CH")]
    [InlineData("fr-FR")]
    [InlineData("fa-IR")]
    public void TheDepthMessage_ReadsTheSame_WhateverTheServersCulture(string culture)
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);

            PageRequest.Create(201, 50).Error!.Message
                .ShouldBe("Results are available up to item 10,000; narrow the filters to see older items.");
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-5, 0)]
    [InlineData(1, 1)]
    [InlineData(50, 1)]
    [InlineData(51, 2)]
    public void TotalPages_RoundsUp(long totalCount, long expected) =>
        PageRequest.First.TotalPages(totalCount).ShouldBe(expected);

    [Fact]
    public void AuditJson_IsCamelCase_WithEnumNames_AndWithoutNulls() =>
        AuditJson.Serialize(new { Name = "Orders", Status = SourceStatus.Disabled, Missing = (string?)null })
            .ShouldBe("{\"name\":\"Orders\",\"status\":\"Disabled\"}");
}
