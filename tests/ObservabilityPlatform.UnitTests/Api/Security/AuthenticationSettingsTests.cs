using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using ObservabilityPlatform.Api.Security;

namespace ObservabilityPlatform.UnitTests.Api.Security;

public sealed class AuthenticationSettingsTests
{
    [Fact]
    public void AValidConfiguration_Passes()
    {
        var result = new AuthenticationSettingsValidator().Validate(null, Valid());

        result.Succeeded.ShouldBeTrue();
    }

    [Fact]
    public void PlainHttp_IsAccepted_WhenHttpsMetadataIsNotRequired()
    {
        var settings = Valid("http://localhost:8081/realms/observability");
        settings.MetadataAddress = "http://keycloak:8080/realms/observability/.well-known/openid-configuration";
        settings.RequireHttpsMetadata = false;

        new AuthenticationSettingsValidator().Validate(null, settings).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [InlineData(null, "Authority must be")]
    [InlineData("not a url", "Authority must be")]
    [InlineData("ftp://idp.test/realm", "Authority must be")]
    [InlineData("http://idp.test/realm", "RequireHttpsMetadata is true")]
    public void TheAuthority_MustBeAnHttpUrl_AndHttpsWhenRequired(string? authority, string message)
    {
        var settings = Valid();
        settings.Authority = authority;

        Failures(settings).ShouldContain(failure => failure.Contains(message, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("relative/path", "MetadataAddress must be")]
    [InlineData("http://idp.test/.well-known/openid-configuration", "RequireHttpsMetadata is true")]
    public void TheMetadataAddress_MustBeAnHttpUrl_AndHttpsWhenRequired(string metadataAddress, string message)
    {
        var settings = Valid();
        settings.MetadataAddress = metadataAddress;

        Failures(settings).ShouldContain(failure => failure.Contains(message, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(31)]
    public void TheClockSkew_StaysWithinThirtySeconds(int seconds)
    {
        var settings = Valid();
        settings.ClockSkew = TimeSpan.FromSeconds(seconds);

        Failures(settings).ShouldHaveSingleItem().ShouldContain("ClockSkew must be between 0 and 30 seconds");
    }

    [Fact]
    public void TheAudience_IsRequired()
    {
        var settings = Valid();
        settings.Audience = " ";

        Failures(settings).ShouldHaveSingleItem().ShouldBe("Authentication:Audience is required.");
    }

    [Fact]
    public void WithoutAnyMfaValue_NobodyCouldAdminister_SoStartupFails()
    {
        var settings = new AuthenticationSettings { Authority = "https://idp.test/realms/observability" };

        Failures(settings).ShouldHaveSingleItem().ShouldContain("Mfa needs at least one value");
    }

    [Fact]
    public void BlankMfaValues_AreRefused()
    {
        var settings = Valid();
        settings.Mfa.AcceptedAcrValues.Add(" ");

        Failures(settings).ShouldHaveSingleItem().ShouldBe("Authentication:Mfa values must not be empty.");
        Should.Throw<ArgumentNullException>(() => new AuthenticationSettingsValidator().Validate(null, null!));
    }

    [Theory]
    [InlineData("amr", "otp", true)]
    [InlineData("amr", "pwd", false)]
    [InlineData("amr", "OTP", false)]
    [InlineData("acr", "gold", true)]
    [InlineData("acr", "1", false)]
    public void Mfa_IsSatisfiedByOneAcceptedAmrOrAcrValue(string claimType, string value, bool expected)
    {
        var settings = Valid();
        settings.Mfa.AcceptedAcrValues.Add("gold");
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("amr", "pwd"), new Claim(claimType, value)], "test"));

        settings.Mfa.IsSatisfiedBy(principal).ShouldBe(expected);
        Should.Throw<ArgumentNullException>(() => settings.Mfa.IsSatisfiedBy(null!));
    }

    [Fact]
    public void ReadIdentity_TakesTheIssuerSubjectProfileAndMfaFromTheToken()
    {
        var settings = Valid();
        var identity = PlatformClaimTypes.ReadIdentity(Principal(("iss", "https://idp"), ("sub", "s1"), ("email", "e@x"), ("name", "N"), ("preferred_username", "u"), ("amr", "otp")), settings.Mfa)!;

        identity.ShouldBe(new ObservabilityPlatform.Application.Identity.SignInIdentity("https://idp", "s1", "e@x", "N", MfaAuthenticated: true));
        PlatformClaimTypes.ReadIdentity(Principal(("iss", "https://idp"), ("sub", "s1"), ("preferred_username", "u")), settings.Mfa)!
            .ShouldSatisfyAllConditions(
                fallback => fallback.DisplayName.ShouldBe("u"),
                fallback => fallback.Email.ShouldBeNull(),
                fallback => fallback.MfaAuthenticated.ShouldBeFalse());
    }

    [Theory]
    [InlineData(null, "s1")]
    [InlineData("https://idp", null)]
    [InlineData("https://idp", " ")]
    public void ReadIdentity_NeedsAnIssuerAndASubject(string? issuer, string? subject)
    {
        var claims = new List<(string, string)>();
        if (issuer is not null)
        {
            claims.Add(("iss", issuer));
        }

        if (subject is not null)
        {
            claims.Add(("sub", subject));
        }

        PlatformClaimTypes.ReadIdentity(Principal([.. claims]), Valid().Mfa).ShouldBeNull();
        Should.Throw<ArgumentNullException>(() => PlatformClaimTypes.ReadIdentity(null!, Valid().Mfa));
        Should.Throw<ArgumentNullException>(() => PlatformClaimTypes.ReadIdentity(Principal(), null!));
    }

    [Fact]
    public void JwtBearer_IsConfiguredFromTheSettings_KeepingTokenClaimNames_AndHidingErrorDetails()
    {
        var settings = Valid();
        settings.MetadataAddress = "https://internal.idp.test/realms/observability/.well-known/openid-configuration";
        settings.ClockSkew = TimeSpan.FromSeconds(10);
        var options = new JwtBearerOptions();

        SecuritySetup.ConfigureJwtBearer(options, settings);

        options.Authority.ShouldBe(settings.Authority);
        options.MetadataAddress.ShouldBe(settings.MetadataAddress);
        options.Audience.ShouldBe(AuthenticationSettings.DefaultAudience);
        options.RequireHttpsMetadata.ShouldBeTrue();
        options.MapInboundClaims.ShouldBeFalse();
        options.IncludeErrorDetails.ShouldBeFalse();
        options.SaveToken.ShouldBeFalse();
        options.EventsType.ShouldBe(typeof(PlatformJwtBearerEvents));
        options.TokenValidationParameters.ValidIssuer.ShouldBe(settings.Authority);
        options.TokenValidationParameters.ValidAudience.ShouldBe(AuthenticationSettings.DefaultAudience);
        options.TokenValidationParameters.ClockSkew.ShouldBe(TimeSpan.FromSeconds(10));
        options.TokenValidationParameters.RequireExpirationTime.ShouldBeTrue();
        options.TokenValidationParameters.RequireSignedTokens.ShouldBeTrue();

        var withoutMetadata = new JwtBearerOptions();
        SecuritySetup.ConfigureJwtBearer(withoutMetadata, Valid());
        withoutMetadata.MetadataAddress.ShouldBeNull();
    }

    private static AuthenticationSettings Valid(string authority = "https://idp.test/realms/observability")
    {
        var settings = new AuthenticationSettings { Authority = authority };
        settings.Mfa.AcceptedAmrValues.Add("otp");
        return settings;
    }

    private static List<string> Failures(AuthenticationSettings settings) =>
        [.. new AuthenticationSettingsValidator().Validate(null, settings).Failures ?? []];

    private static ClaimsPrincipal Principal(params (string Type, string Value)[] claims) =>
        new(new ClaimsIdentity(claims.Select(claim => new Claim(claim.Type, claim.Value)), "test"));
}
