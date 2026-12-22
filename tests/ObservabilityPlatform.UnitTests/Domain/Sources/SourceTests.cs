using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Domain.Sources;
using ObservabilityPlatform.Testing.Builders;

namespace ObservabilityPlatform.UnitTests.Domain.Sources;

public sealed class SourceTests
{
    private static readonly Guid Admin = TestData.Operator.UserId;
    private static readonly DateTimeOffset Later = TestData.Now.AddHours(1);

    [Fact]
    public void Register_Valid_IsActive()
    {
        var id = TestData.NewId();

        var source = Source.Register(id, "  Orders   API ", "  Takes orders. ", Admin, TestData.Now).Value;

        source.Id.ShouldBe(id);
        source.Name.ShouldBe("Orders API");
        source.Description.ShouldBe("Takes orders.");
        source.Status.ShouldBe(SourceStatus.Active);
        source.CanIngest.ShouldBeTrue();
        source.CreatedAt.ShouldBe(TestData.Now);
        source.CreatedByUserId.ShouldBe(Admin);
        source.StatusChangedAt.ShouldBeNull();
        source.StatusChangedByUserId.ShouldBeNull();
        source.Keys.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("a")]
    [InlineData("Billing-Service_v2.1")]
    [InlineData("9 lives")]
    public void Register_ValidNames_AreAccepted(string name) =>
        Source.Register(TestData.NewId(), name, null, Admin, TestData.Now).IsSuccess.ShouldBeTrue();

    [Theory]
    [InlineData(null, "required")]
    [InlineData("   ", "required")]
    [InlineData("-leading", "must start with a letter or digit")]
    [InlineData("orders/api", "only letters")]
    [InlineData("çağrı", "only letters")]
    [InlineData("tab\tname", "only letters")]
    public void Register_InvalidName_FailsOnName(string? name, string messagePart)
    {
        var error = Source.Register(TestData.NewId(), name, null, Admin, TestData.Now).Error!;

        error.Target.ShouldBe("name");
        error.Message.ShouldContain(messagePart);
    }

    [Fact]
    public void Register_NameLength_IsLimitedTo100()
    {
        Source.Register(TestData.NewId(), new string('n', 100), null, Admin, TestData.Now).IsSuccess.ShouldBeTrue();
        Source.Register(TestData.NewId(), new string('n', 101), null, Admin, TestData.Now).Error!.Target.ShouldBe("name");
    }

    [Fact]
    public void Register_Description_IsOptionalAndLimited()
    {
        Source.Register(TestData.NewId(), "a", "   ", Admin, TestData.Now).Value.Description.ShouldBeNull();
        Source.Register(TestData.NewId(), "a", "Line one\nline two\ttabbed", Admin, TestData.Now).IsSuccess.ShouldBeTrue();
        Source.Register(TestData.NewId(), "a", new string('d', 500), Admin, TestData.Now).IsSuccess.ShouldBeTrue();
        Source.Register(TestData.NewId(), "a", new string('d', 501), Admin, TestData.Now).Error!.Target.ShouldBe("description");
        Source.Register(TestData.NewId(), "a", "bell\u0007", Admin, TestData.Now).Error!.Target.ShouldBe("description");
    }

    [Fact]
    public void Register_SeveralProblems_ReportsAllOfThem() =>
        Source.Register(TestData.NewId(), null, new string('d', 501), Admin, TestData.Now).Error!
            .Flatten().Select(error => error.Target).ShouldBe(["name", "description"]);

    [Fact]
    public void ValidateName_NeedsAnErrorList() =>
        Should.Throw<ArgumentNullException>(() => Source.ValidateName("a", null!));

    [Fact]
    public void DisableAndEnable_MoveBetweenActiveAndDisabled()
    {
        var source = TestData.Source();

        source.Disable(Admin, Later).IsSuccess.ShouldBeTrue();
        source.Status.ShouldBe(SourceStatus.Disabled);
        source.CanIngest.ShouldBeFalse();
        source.StatusChangedAt.ShouldBe(Later);
        source.StatusChangedByUserId.ShouldBe(Admin);

        source.Enable(Admin, Later).IsSuccess.ShouldBeTrue();
        source.Status.ShouldBe(SourceStatus.Active);
    }

    [Fact]
    public void Disable_WhenNotActive_IsAConflict()
    {
        var source = TestData.Source();
        source.Disable(Admin, Later);

        var error = source.Disable(Admin, Later).Error!;

        error.Code.ShouldBe(DomainErrorCodes.Conflict);
        error.Message.ShouldBe("The source is Disabled; it can't be disabled.");
    }

    [Fact]
    public void Enable_WhenActive_IsAConflict() =>
        TestData.Source().Enable(Admin, Later).Error!.Code.ShouldBe(DomainErrorCodes.Conflict);

    [Fact]
    public void Revoke_IsFinal_AndRevokesEveryKey()
    {
        var source = TestData.Source();
        var first = TestData.AddKey(source, "first");
        var second = TestData.AddKey(source, "second");
        source.RevokeKey(first.Id, Admin, TestData.Now);

        source.Revoke(Admin, Later).IsSuccess.ShouldBeTrue();

        source.Status.ShouldBe(SourceStatus.Revoked);
        first.RevokedAt.ShouldBe(TestData.Now);
        second.RevokedAt.ShouldBe(Later);
        second.RevokedByUserId.ShouldBe(Admin);
        foreach (var change in new Func<Result>[]
                 {
                     () => source.Revoke(Admin, Later), () => source.Enable(Admin, Later), () => source.Disable(Admin, Later),
                 })
        {
            change().Error!.Message.ShouldBe("The source is revoked; a revoked source can't be changed.");
        }
    }

    [Fact]
    public void Revoke_DisabledSource_IsAllowed()
    {
        var source = TestData.Source();
        source.Disable(Admin, Later);

        source.Revoke(Admin, Later).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public void AddKey_KeepsOnlyAHashCopy()
    {
        var source = TestData.Source();
        var hash = TestData.SecretHash("s3cret");
        var expiresAt = TestData.Now.AddDays(90);

        var key = source.AddKey(TestData.NewId(), "abc123", hash, "  CI  ", expiresAt, Admin, TestData.Now).Value;
        hash[0] ^= 0xFF;

        source.Keys.ShouldBe([key]);
        key.SourceId.ShouldBe(source.Id);
        key.KeyId.ShouldBe("abc123");
        key.Label.ShouldBe("CI");
        key.ExpiresAt.ShouldBe(expiresAt);
        key.CreatedAt.ShouldBe(TestData.Now);
        key.CreatedByUserId.ShouldBe(Admin);
        key.SecretHashMatches(TestData.SecretHash("s3cret")).ShouldBeTrue();
    }

    [Fact]
    public void AddKey_DisabledSource_IsAllowed()
    {
        var source = TestData.Source();
        source.Disable(Admin, Later);

        TestData.AddKey(source).ShouldNotBeNull();
    }

    [Fact]
    public void AddKey_RevokedSource_IsAConflict()
    {
        var source = TestData.Source();
        source.Revoke(Admin, Later);

        source.AddKey(TestData.NewId(), "k1", TestData.SecretHash(), null, null, Admin, Later).Error!.Code
            .ShouldBe(DomainErrorCodes.Conflict);
    }

    [Fact]
    public void AddKey_TooManyUsableKeys_IsAConflict_UntilOneIsRevokedOrExpires()
    {
        var source = TestData.Source();
        var keys = Enumerable.Range(0, Source.MaxUsableKeys).Select(index => TestData.AddKey(source, $"key{index}")).ToList();

        source.AddKey(TestData.NewId(), "extra", TestData.SecretHash(), null, null, Admin, TestData.Now).Error!.Code
            .ShouldBe(DomainErrorCodes.Conflict);

        source.RevokeKey(keys[0].Id, Admin, TestData.Now);
        source.AddKey(TestData.NewId(), "extra", TestData.SecretHash(), null, null, Admin, TestData.Now).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public void AddKey_InvalidLabelAndExpiry_ReportsBoth()
    {
        var error = TestData.Source().AddKey(TestData.NewId(), "k1", TestData.SecretHash(), new string('l', 101), TestData.Now, Admin, TestData.Now).Error!;

        error.Flatten().Select(detail => detail.Target).ShouldBe(["label", "expiresAt"]);
        TestData.Source().AddKey(TestData.NewId(), "k1", TestData.SecretHash(), new string('l', SourceApiKey.LabelMaxLength), null, Admin, TestData.Now)
            .Value.Label!.Length.ShouldBe(100);
    }

    [Fact]
    public void AddKey_LabelWithControlCharacters_Fails() =>
        TestData.Source().AddKey(TestData.NewId(), "k1", TestData.SecretHash(), "bad\u0001", null, Admin, TestData.Now).Error!
            .Target.ShouldBe("label");

    [Theory]
    [InlineData("")]
    [InlineData("has_underscore")]
    [InlineData("has-dash")]
    [InlineData("123456789012345678901234567890123")]
    public void AddKey_InvalidKeyId_IsAProgrammingError(string keyId) =>
        Should.Throw<ArgumentException>(() =>
            TestData.Source().AddKey(TestData.NewId(), keyId, TestData.SecretHash(), null, null, Admin, TestData.Now));

    [Fact]
    public void AddKey_InvalidHash_IsAProgrammingError()
    {
        var source = TestData.Source();

        Should.Throw<ArgumentException>(() => source.AddKey(TestData.NewId(), "k1", new byte[31], null, null, Admin, TestData.Now));
        Should.Throw<ArgumentNullException>(() => source.AddKey(TestData.NewId(), "k1", null!, null, null, Admin, TestData.Now));
    }

    [Fact]
    public void RevokeKey_UnknownKey_IsNotFound() =>
        TestData.Source().RevokeKey(TestData.NewId(), Admin, TestData.Now).Error!.Code.ShouldBe(DomainErrorCodes.NotFound);

    [Fact]
    public void RevokeKey_Twice_IsAConflict()
    {
        var source = TestData.Source();
        var key = TestData.AddKey(source);
        source.RevokeKey(key.Id, Admin, TestData.Now).IsSuccess.ShouldBeTrue();

        source.RevokeKey(key.Id, Admin, Later).Error!.Code.ShouldBe(DomainErrorCodes.Conflict);
        key.RevokedAt.ShouldBe(TestData.Now);
    }
}
