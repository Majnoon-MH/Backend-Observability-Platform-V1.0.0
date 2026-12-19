using ObservabilityPlatform.Api.Cors;

namespace ObservabilityPlatform.UnitTests.Api.Cors;

public sealed class CorsSettingsValidatorTests
{
    private readonly CorsSettingsValidator _validator = new();

    [Theory]
    [InlineData("http://localhost:5173")]
    [InlineData("http://127.0.0.1:3000")]
    [InlineData("https://app.example.com")]
    [InlineData("https://app.example.com:8443")]
    public void IsValidOrigin_SchemeHostAndPort_ReturnsTrue(string origin) =>
        CorsSettingsValidator.IsValidOrigin(origin).ShouldBeTrue();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("*")]
    [InlineData("https://*.example.com")]
    [InlineData("http://localhost:5173/")]
    [InlineData("http://localhost:5173/app")]
    [InlineData("http://localhost:5173?x=1")]
    [InlineData("http://localhost:5173#top")]
    [InlineData("http://user@localhost:5173")]
    [InlineData("localhost:5173")]
    [InlineData("not an origin")]
    [InlineData("http://")]
    [InlineData("ftp://example.com")]
    [InlineData("file:///etc/passwd")]
    [InlineData("javascript:alert(1)")]
    public void IsValidOrigin_AnythingElse_ReturnsFalse(string? origin) =>
        CorsSettingsValidator.IsValidOrigin(origin).ShouldBeFalse();

    [Fact]
    public void Validate_NoOrigins_Succeeds() =>
        _validator.Validate(name: null, new CorsSettings()).Succeeded.ShouldBeTrue();

    [Fact]
    public void Validate_ValidOrigins_Succeeds()
    {
        var settings = new CorsSettings();
        settings.AllowedOrigins.Add("http://localhost:5173");
        settings.AllowedOrigins.Add("https://app.example.com");

        _validator.Validate(name: null, settings).Succeeded.ShouldBeTrue();
    }

    [Fact]
    public void Validate_InvalidOrigins_FailsNamingEachOne()
    {
        var settings = new CorsSettings();
        settings.AllowedOrigins.Add("http://localhost:5173");
        settings.AllowedOrigins.Add("*");
        settings.AllowedOrigins.Add("http://localhost:3000/");

        var result = _validator.Validate(name: null, settings);

        result.Failed.ShouldBeTrue();
        result.Failures.ShouldNotBeNull().Count().ShouldBe(2);
        result.FailureMessage.ShouldContain("'*'");
        result.FailureMessage.ShouldContain("'http://localhost:3000/'");
        result.FailureMessage.ShouldNotContain("'http://localhost:5173'");
    }
}
