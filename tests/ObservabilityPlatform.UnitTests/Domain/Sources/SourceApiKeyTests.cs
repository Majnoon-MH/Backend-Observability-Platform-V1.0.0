using ObservabilityPlatform.Domain.Sources;
using ObservabilityPlatform.Testing.Builders;

namespace ObservabilityPlatform.UnitTests.Domain.Sources;

public sealed class SourceApiKeyTests
{
    [Fact]
    public void IsUsable_UntilRevokedOrExpired()
    {
        var source = TestData.Source();
        var expiring = TestData.AddKey(source, "expiring", expiresAt: TestData.Now.AddDays(1));
        var revoked = TestData.AddKey(source, "revoked");
        source.RevokeKey(revoked.Id, TestData.Operator.UserId, TestData.Now);

        expiring.IsUsable(TestData.Now).ShouldBeTrue();
        expiring.IsUsable(TestData.Now.AddDays(1).AddTicks(-1)).ShouldBeTrue();
        expiring.IsUsable(TestData.Now.AddDays(1)).ShouldBeFalse();
        revoked.IsUsable(TestData.Now).ShouldBeFalse();
        TestData.AddKey(source, "forever").IsUsable(DateTimeOffset.MaxValue).ShouldBeTrue();
    }

    [Fact]
    public void SecretHashMatches_ComparesTheWholeHash()
    {
        var key = TestData.AddKey(TestData.Source(), secret: "right");

        key.SecretHashMatches(TestData.SecretHash("right")).ShouldBeTrue();
        key.SecretHashMatches(TestData.SecretHash("wrong")).ShouldBeFalse();
        key.SecretHashMatches(TestData.SecretHash("right").AsSpan(0, 31)).ShouldBeFalse();
        key.SecretHashMatches([]).ShouldBeFalse();
    }

    [Fact]
    public void RecordUse_WritesAtMostOncePerMinute()
    {
        var key = TestData.AddKey(TestData.Source());

        key.RecordUse(TestData.Now).ShouldBeTrue();
        key.RecordUse(TestData.Now.AddSeconds(59)).ShouldBeFalse();
        key.LastUsedAt.ShouldBe(TestData.Now);

        key.RecordUse(TestData.Now.AddMinutes(1)).ShouldBeTrue();
        key.LastUsedAt.ShouldBe(TestData.Now.AddMinutes(1));
    }

    [Theory]
    [InlineData("a", true)]
    [InlineData("K1a2B3c4", true)]
    [InlineData("12345678901234567890123456789012", true)]
    [InlineData("123456789012345678901234567890123", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("with_underscore", false)]
    [InlineData("ümlaut", false)]
    public void IsValidKeyId_FollowsTheFormat(string? keyId, bool expected) =>
        SourceApiKey.IsValidKeyId(keyId).ShouldBe(expected);
}
