using ObservabilityPlatform.Api.Hosting;
using ObservabilityPlatform.Application.Ingestion;

namespace ObservabilityPlatform.UnitTests.Application.Ingestion;

/// <summary>The <c>Ingestion</c> settings are checked when the host starts (ARCHITECTURE section 9.5).</summary>
public sealed class IngestionOptionsTests
{
    [Fact]
    public void TheDefaults_AreValid()
    {
        var options = new IngestionOptions();

        options.Validate().ShouldBeEmpty();
        options.MaxFutureSkew.ShouldBe(TimeSpan.FromMinutes(5));
        options.MaxAge.ShouldBe(TimeSpan.FromDays(7));
        new IngestionOptionsValidator().Validate(null, options).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [InlineData("00:00:00", "1.00:00:00", true)]
    [InlineData("1.00:00:00", "366.00:00:00", true)]
    [InlineData("-00:00:01", "7.00:00:00", false)]
    [InlineData("1.00:00:01", "7.00:00:00", false)]
    [InlineData("00:05:00", "00:00:00", false)]
    [InlineData("00:05:00", "-1.00:00:00", false)]
    [InlineData("00:05:00", "366.00:00:01", false)]
    public void TheTimeWindow_MustStayWithinItsBounds(string futureSkew, string maxAge, bool valid)
    {
        var options = new IngestionOptions
        {
            MaxFutureSkew = TimeSpan.Parse(futureSkew, System.Globalization.CultureInfo.InvariantCulture),
            MaxAge = TimeSpan.Parse(maxAge, System.Globalization.CultureInfo.InvariantCulture),
        };

        options.Validate().Count.ShouldBe(valid ? 0 : 1);
    }

    [Fact]
    public void EveryProblem_IsReported_WithTheSettingItConcerns()
    {
        var options = new IngestionOptions { MaxFutureSkew = TimeSpan.FromDays(2), MaxAge = TimeSpan.Zero };
        options.SensitiveAttributeNames.Add("tenant");
        options.SensitiveAttributeNames.Add("bad name");
        options.AllowedAttributeNames.Add("");
        options.AllowedAttributeNames.Add(new string('a', 65));

        var errors = options.Validate();

        errors.ShouldBe(
        [
            "Ingestion:MaxFutureSkew must be between 00:00:00 and 1.00:00:00.",
            "Ingestion:MaxAge must be more than 00:00:00 and at most 366.00:00:00.",
            "Ingestion:SensitiveAttributeNames:1 must be 1 to 64 letters, digits or the characters _ . -",
            "Ingestion:AllowedAttributeNames:0 must be 1 to 64 letters, digits or the characters _ . -",
            "Ingestion:AllowedAttributeNames:1 must be 1 to 64 letters, digits or the characters _ . -",
        ]);
        var validation = new IngestionOptionsValidator().Validate(null, options);
        validation.Failed.ShouldBeTrue();
        validation.Failures!.Count().ShouldBe(5);
    }

    [Fact]
    public void TheValidator_RequiresOptions()
    {
        Should.Throw<ArgumentNullException>(() => new IngestionOptionsValidator().Validate(null, null!));
    }
}
