using System.Text;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Domain.Events;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.Domain.Incidents;
using ObservabilityPlatform.Domain.Sources;
using ObservabilityPlatform.Testing.Builders;

namespace ObservabilityPlatform.UnitTests.Domain.Common;

/// <summary>
/// Every free-text entry point makes its text storable (TextRules.ToStorable): PostgreSQL can't store U+0000, and its
/// driver refuses lone surrogates, so one such character would otherwise fail a whole batch. Fixed-length cuts never
/// split a surrogate pair. Lone surrogates are built in code, because theory data is serialized as UTF-8.
/// </summary>
public sealed class StorableTextTests
{
    private const string Nul = "\0";
    private const string LoneHigh = "\uD83D";
    private const string Emoji = "\U0001F600";
    private const char Replacement = TextRules.Replacement;

    [Fact]
    public void Event_MessageAndAttributeValues_AreMadeStorable()
    {
        var draft = TestData.EventDraft() with
        {
            Message = "boom" + Nul + LoneHigh,
            Attributes = new Dictionary<string, string>(StringComparer.Ordinal) { ["tenant"] = "a" + Nul + "b" },
        };

        var occurrence = Event.Create(TestData.NewId(), TestData.NewId(), TestData.Now, draft).Value;

        occurrence.Message.ShouldBe($"boom{Replacement}{Replacement}");
        occurrence.Attributes["tenant"].ShouldBe($"a{Replacement}b");
    }

    [Fact]
    public void ExceptionDetails_FreeText_IsMadeStorable_AndTheLocationComesFromTheCleanStackTrace()
    {
        var details = ExceptionDetails.Create(
            "App.Failure" + LoneHigh,
            "message" + Nul,
            "   at App.Orders.Create" + Nul + "Async() in /src/Orders.cs:line 3",
            reportedLocation: null).Value;

        details.Type.ShouldBe($"App.Failure{Replacement}");
        details.Message.ShouldBe($"message{Replacement}");
        details.StackTrace.ShouldNotBeNull().ShouldNotContain(Nul);
        details.Location.ShouldBe($"App.Orders.Create{Replacement}Async");
    }

    [Fact]
    public void ExceptionDetails_TypeWithNul_IsStillRejectedAsAControlCharacter()
    {
        // The type identifies the incident: control characters, NUL included, are rejected before cleaning.
        var result = ExceptionDetails.Create("App" + Nul + "Failure", null, null, null);

        result.IsFailure.ShouldBeTrue();
        result.Error.Target.ShouldBe("exception.type");
    }

    [Fact]
    public void ExceptionDetails_ReportedLocation_IsMadeStorable() =>
        ExceptionDetails.Create("App.Failure", null, null, "App.Orders.Create" + LoneHigh).Value
            .Location.ShouldBe($"App.Orders.Create{Replacement}");

    [Fact]
    public void Endpoint_OperationNameWithALoneSurrogate_IsMadeStorable() =>
        Endpoint.Create("ImportJob" + LoneHigh).Value.Value.ShouldBe($"ImportJob{Replacement}");

    [Fact]
    public void ExceptionTypeName_CutAtTheLimit_NeverSplitsASurrogatePair()
    {
        var type = new string('A', ExceptionTypeName.MaxLength - 1) + Emoji;

        var normalized = ExceptionTypeName.Normalize(type);

        normalized.ShouldBe(new string('A', ExceptionTypeName.MaxLength - 1));
    }

    [Fact]
    public void StackFrame_CutAtTheLimit_NeverSplitsASurrogatePair()
    {
        var frame = "App." + new string('x', StackFrames.MaxLength - 5) + Emoji + "Tail";

        var normalized = StackFrames.NormalizeFrame(frame).ShouldNotBeNull();

        TextRules.IsStorable(normalized).ShouldBeTrue();
        normalized.Length.ShouldBeLessThanOrEqualTo(StackFrames.MaxLength);
    }

    [Fact]
    public void IncidentStatusNote_IsMadeStorable()
    {
        var incident = TestData.Incident(TestData.NewId());

        var change = incident.ChangeStatus(
            IncidentStatus.Reviewed, incident.StatusVersion, TestData.Operator, "looked" + Nul, TestData.NewId(), TestData.Now).Value;

        change.Note.ShouldBe($"looked{Replacement}");
    }

    [Fact]
    public void PlatformUser_ProfileText_IsMadeStorable_AndCutWithoutSplittingAPair()
    {
        var longName = new string('n', PlatformUser.DisplayNameMaxLength - 1) + Emoji;

        var user = PlatformUser.Provision(TestData.NewId(), "https://issuer", "subject", "a" + Nul + "@example.com", longName, TestData.Now).Value;

        user.Email.ShouldBe($"a{Replacement}@example.com");
        user.DisplayName.ShouldBe(new string('n', PlatformUser.DisplayNameMaxLength - 1));
    }

    [Fact]
    public void PlatformUser_IdentityWithALoneSurrogate_IsRejected()
    {
        var result = PlatformUser.Provision(TestData.NewId(), "https://issuer", "subject" + LoneHigh, null, null, TestData.Now);

        result.IsFailure.ShouldBeTrue();
        result.Error.Target.ShouldBe("subject");
    }

    [Fact]
    public void UserReference_DisplayName_IsMadeStorable_AndCutWithoutSplittingAPair()
    {
        new UserReference(TestData.NewId(), "Ann" + Nul).DisplayName.ShouldBe($"Ann{Replacement}");
        new UserReference(TestData.NewId(), new string('n', PlatformUser.DisplayNameMaxLength - 1) + Emoji)
            .DisplayName.ShouldBe(new string('n', PlatformUser.DisplayNameMaxLength - 1));
    }

    [Fact]
    public void AuditActorAndEntry_Text_IsMadeStorable_AndCutWithoutSplittingAPair()
    {
        var sourceActor = AuditActor.ForSource(TestData.NewId(), new string('s', AuditActor.DisplayMaxLength - 1) + Emoji);
        var unidentified = AuditActor.Unidentified("key" + Nul);
        var entry = AuditEntry.Record(TestData.NewId(), TestData.Now, new AuditDraft
        {
            Action = AuditActions.AuthenticationFailed,
            Actor = unidentified,
            TargetId = "target" + LoneHigh,
            Note = "note" + Nul,
            CorrelationId = "corr" + Nul,
        });

        sourceActor.Display.ShouldBe(new string('s', AuditActor.DisplayMaxLength - 1));
        unidentified.Id.ShouldBe($"key{Replacement}");
        entry.TargetId.ShouldBe($"target{Replacement}");
        entry.Note.ShouldBe($"note{Replacement}");
        entry.CorrelationId.ShouldBe($"corr{Replacement}");
    }

    [Fact]
    public void SourceDescriptionAndKeyLabel_LoneSurrogates_AreMadeStorable_WhileControlCharactersStayRejected()
    {
        var source = Source.Register(TestData.NewId(), "Orders API", "Takes orders" + LoneHigh, TestData.NewId(), TestData.Now).Value;
        var key = source.AddKey(TestData.NewId(), "k1", TestData.SecretHash(), "CI" + LoneHigh, null, TestData.NewId(), TestData.Now).Value;
        var withNul = Source.Register(TestData.NewId(), "Orders API", "Takes" + Nul, TestData.NewId(), TestData.Now);

        source.Description.ShouldBe($"Takes orders{Replacement}");
        key.Label.ShouldBe($"CI{Replacement}");
        withNul.IsFailure.ShouldBeTrue();
        withNul.Error.Target.ShouldBe("description");
    }

    [Fact]
    public void EveryResult_EncodesAsStrictUtf8()
    {
        var strict = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        var draft = TestData.FullEventDraft() with { Message = LoneHigh + Nul + Emoji };

        var occurrence = Event.Create(TestData.NewId(), TestData.NewId(), TestData.Now, draft).Value;

        Should.NotThrow(() => strict.GetBytes(occurrence.Message!));
    }
}
