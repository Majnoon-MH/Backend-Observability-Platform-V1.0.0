using ObservabilityPlatform.Application.Ingestion;
using ObservabilityPlatform.Application.Ingestion.Sanitization;

namespace ObservabilityPlatform.UnitTests.Application.Ingestion;

/// <summary>Which attribute names hold secrets, and the optional allowlist (D-016, D-043).</summary>
public sealed class AttributeNamePolicyTests
{
    [Theory]
    [InlineData("password")]
    [InlineData("DB_PASSWORD")]
    [InlineData("db-Passwd")]
    [InlineData("clientSecret")]
    [InlineData("aws.credentials")]
    [InlineData("Authorization")]
    [InlineData("set_cookie")]
    [InlineData("private_key")]
    [InlineData("x-api-key")]
    [InlineData("AccessKeyId")]
    [InlineData("jwt_signing_key")]
    [InlineData("encryption-key")]
    [InlineData("storage.account_key")]
    [InlineData("ConnectionString")]
    [InlineData("credit_card")]
    [InlineData("cardNumber")]
    [InlineData("session_id")]
    [InlineData("access_token")]
    [InlineData("refreshToken")]
    [InlineData("id_jwt")]
    [InlineData("db_pwd")]
    [InlineData("login.otp")]
    [InlineData("card_cvv")]
    [InlineData("cvc")]
    [InlineData("request_signature")]
    [InlineData("auth")]
    [InlineData("KEY")]
    [InlineData("pass")]
    [InlineData("pin")]
    [InlineData("ssn")]
    [InlineData("iban")]
    [InlineData("sid")]
    [InlineData("sig")]
    public void SensitiveNames_AreRecognized(string name)
    {
        new AttributeNamePolicy(new IngestionOptions()).IsSensitive(name).ShouldBeTrue();
    }

    [Theory]
    [InlineData("region")]
    [InlineData("release")]
    [InlineData("token_count")]
    [InlineData("tokenizer")]
    [InlineData("keyboard_layout")]
    [InlineData("author")]
    [InlineData("passenger_count")]
    [InlineData("pinned")]
    [InlineData("signal")]
    [InlineData("sidebar")]
    [InlineData("tenant")]
    public void OrdinaryNames_AreNotSensitive(string name)
    {
        new AttributeNamePolicy(new IngestionOptions()).IsSensitive(name).ShouldBeFalse();
    }

    [Fact]
    public void ConfiguredNames_AreSensitive_WhereverTheyAppearInAName()
    {
        var options = new IngestionOptions();
        options.SensitiveAttributeNames.Add("Tenant_Id");
        options.SensitiveAttributeNames.Add("tenant-id");
        options.SensitiveAttributeNames.Add("_");

        var policy = new AttributeNamePolicy(options);

        policy.IsSensitive("tenantid").ShouldBeTrue();
        policy.IsSensitive("billing.tenant_id.hash").ShouldBeTrue();
        policy.IsSensitive("tenant").ShouldBeFalse();
        policy.IsSensitive("region").ShouldBeFalse();
    }

    [Fact]
    public void WithoutAnAllowlist_EveryNameIsAllowed()
    {
        new AttributeNamePolicy(new IngestionOptions()).IsAllowed("anything").ShouldBeTrue();
    }

    [Fact]
    public void WithAnAllowlist_OnlyListedNamesAreAllowed_InAnySpelling()
    {
        var options = new IngestionOptions();
        options.AllowedAttributeNames.Add("build_number");

        var policy = new AttributeNamePolicy(options);

        policy.IsAllowed("build_number").ShouldBeTrue();
        policy.IsAllowed("Build-Number").ShouldBeTrue();
        policy.IsAllowed("buildNumber").ShouldBeTrue();
        policy.IsAllowed("build").ShouldBeFalse();
    }

    [Theory]
    [InlineData("DB_Password", "dbpassword")]
    [InlineData("a.b-c_d", "abcd")]
    [InlineData("___", "")]
    public void Normalize_LowercasesAndRemovesSeparators(string name, string expected)
    {
        AttributeNamePolicy.Normalize(name).ShouldBe(expected);
    }

    [Fact]
    public void Arguments_AreChecked()
    {
        Should.Throw<ArgumentNullException>(() => new AttributeNamePolicy(null!));
        Should.Throw<ArgumentNullException>(() => AttributeNamePolicy.Normalize(null!));
    }
}
