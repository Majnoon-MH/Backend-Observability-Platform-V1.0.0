using System.Security.Cryptography;
using System.Text;
using ObservabilityPlatform.Application.Identity.SourceKeys;

namespace ObservabilityPlatform.UnitTests.Application.Identity;

public sealed class ApiKeyFormatTests
{
    [Fact]
    public void Generate_MakesAKeyInThePlatformFormat_WithTheHashOfItsSecret()
    {
        var generated = ApiKeyFormat.Generate();

        generated.KeyId.ShouldMatch("^[A-Za-z0-9]{16}$");
        generated.FullKey.ShouldMatch($"^obs_{generated.KeyId}_[A-Za-z0-9]{{43}}$");
        var secret = generated.FullKey[(generated.FullKey.LastIndexOf('_') + 1)..];
        generated.SecretHash.ShouldBe(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
        ApiKeyFormat.TryParse(generated.FullKey, out var keyId, out var parsedSecret).ShouldBeTrue();
        keyId.ShouldBe(generated.KeyId);
        parsedSecret.ShouldBe(secret);
    }

    [Fact]
    public void Generate_NeverRepeats()
    {
        var keys = Enumerable.Range(0, 200).Select(_ => ApiKeyFormat.Generate()).ToList();

        keys.Select(key => key.KeyId).Distinct().Count().ShouldBe(200);
        keys.Select(key => key.FullKey).Distinct().Count().ShouldBe(200);
    }

    [Fact]
    public void GeneratedKey_HidesItsSecretWhenPrinted()
    {
        var generated = ApiKeyFormat.Generate();

        generated.ToString().ShouldBe($"API key {generated.KeyId} (secret hidden)");
    }

    [Fact]
    public void HashSecret_IsTheSha256OfTheUtf8Bytes()
    {
        ApiKeyFormat.HashSecret("abc").ShouldBe(SHA256.HashData("abc"u8));
        Should.Throw<ArgumentNullException>(() => ApiKeyFormat.HashSecret(null!));
    }

    [Theory]
    [InlineData("obs_k1_s1", "k1", "s1")]
    [InlineData("obs_ABCdef0123456789ABCdef0123456789_x", "ABCdef0123456789ABCdef0123456789", "x")]
    public void TryParse_SplitsAWellFormedKey(string value, string keyId, string secret)
    {
        ApiKeyFormat.TryParse(value, out var parsedKeyId, out var parsedSecret).ShouldBeTrue();

        parsedKeyId.ShouldBe(keyId);
        parsedSecret.ShouldBe(secret);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("k1_s1")]
    [InlineData("OBS_k1_s1")]
    [InlineData("obs_")]
    [InlineData("obs_k1")]
    [InlineData("obs__s1")]
    [InlineData("obs_k1_")]
    [InlineData("obs_k1_s1_extra")]
    [InlineData("obs_k-1_s1")]
    [InlineData("obs_k1_s-1")]
    [InlineData("obs_k1_s 1")]
    [InlineData("obs_ABCdef0123456789ABCdef0123456789X_s1")]
    public void TryParse_RefusesAnythingMalformed(string? value)
    {
        ApiKeyFormat.TryParse(value, out var keyId, out var secret).ShouldBeFalse();

        keyId.ShouldBeEmpty();
        secret.ShouldBeEmpty();
    }

    [Fact]
    public void TryParse_RefusesSecretsLongerThanTheLimit()
    {
        ApiKeyFormat.TryParse("obs_k1_" + new string('a', ApiKeyFormat.MaxSecretLength), out _, out _).ShouldBeTrue();
        ApiKeyFormat.TryParse("obs_k1_" + new string('a', ApiKeyFormat.MaxSecretLength + 1), out _, out _).ShouldBeFalse();
    }
}
