using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Domain.Events;
using ObservabilityPlatform.Domain.Incidents;
using ObservabilityPlatform.Testing.Builders;

namespace ObservabilityPlatform.UnitTests.Domain.Events;

public sealed class EventTests
{
    private static readonly Guid SourceId = Guid.CreateVersion7(TestData.Now);

    [Fact]
    public void Create_Minimal_HasDefaults()
    {
        var id = TestData.NewId();

        var created = Event.Create(id, SourceId, TestData.Now, TestData.EventDraft("evt-7")).Value;

        created.Id.ShouldBe(id);
        created.SourceId.ShouldBe(SourceId);
        created.ClientEventId.Value.ShouldBe("evt-7");
        created.ReceivedAt.ShouldBe(TestData.Now);
        created.Severity.ShouldBe(Severity.Information);
        created.Environment.ShouldBe(EnvironmentName.None);
        created.Endpoint.ShouldBeNull();
        created.HttpStatus.ShouldBeNull();
        created.DurationMs.ShouldBeNull();
        created.Message.ShouldBeNull();
        created.ErrorCategory.ShouldBeNull();
        created.Exception.ShouldBeNull();
        created.Fingerprint.ShouldBeNull();
        created.Signature.ShouldBeNull();
        created.IncidentId.ShouldBeNull();
        created.CorrelationId.ShouldBeNull();
        created.Attributes.ShouldBeEmpty();
        created.RedactionCount.ShouldBe(0);
    }

    [Fact]
    public void Create_Full_KeepsEveryPart_AndFingerprintsTheException()
    {
        var draft = TestData.FullEventDraft();

        var created = Event.Create(TestData.NewId(), SourceId, TestData.Now, draft).Value;

        created.Environment.Value.ShouldBe("production");
        created.Endpoint!.Value.ShouldBe("POST /api/orders");
        created.HttpStatus.ShouldBe(500);
        created.DurationMs.ShouldBe(812.4);
        created.Message.ShouldBe("Order creation failed");
        created.ErrorCategory.ShouldBe(ErrorCategory.Database);
        created.Exception.ShouldBe(draft.Exception);
        created.CorrelationId!.Value.ShouldBe("c0a8012e-7f3b-4d2a");
        created.Attributes.ShouldBe(draft.Attributes!, ignoreOrder: true);
        created.RedactionCount.ShouldBe(1);
        created.Fingerprint.ShouldBe(IncidentSignature.For(draft.Exception!, draft.Endpoint).Fingerprint);
        created.Signature!.Fingerprint.ShouldBe(created.Fingerprint);
    }

    [Fact]
    public void Create_ConvertsTimesToUtc()
    {
        var plusThree = TimeSpan.FromHours(3);
        var draft = TestData.EventDraft() with { OccurredAt = new DateTimeOffset(2026, 12, 19, 14, 0, 0, plusThree) };

        var created = Event.Create(TestData.NewId(), SourceId, new DateTimeOffset(2026, 12, 19, 15, 0, 0, plusThree), draft).Value;

        created.OccurredAt.ShouldBe(new DateTimeOffset(2026, 12, 19, 11, 0, 0, TimeSpan.Zero));
        created.OccurredAt.Offset.ShouldBe(TimeSpan.Zero);
        created.ReceivedAt.Offset.ShouldBe(TimeSpan.Zero);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(599)]
    public void Create_HttpStatusAtTheLimits_Succeeds(int status) =>
        Event.Create(TestData.NewId(), SourceId, TestData.Now, TestData.EventDraft() with { HttpStatus = status }).IsSuccess.ShouldBeTrue();

    [Theory]
    [InlineData(99)]
    [InlineData(600)]
    [InlineData(-1)]
    public void Create_HttpStatusOutOfRange_Fails(int status) =>
        CreateError(TestData.EventDraft() with { HttpStatus = status }).Target.ShouldBe("httpStatus");

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(-0.5)]
    public void Create_InvalidDuration_Fails(double duration) =>
        CreateError(TestData.EventDraft() with { DurationMs = duration }).Target.ShouldBe("durationMs");

    [Fact]
    public void Create_ZeroDuration_Succeeds() =>
        Event.Create(TestData.NewId(), SourceId, TestData.Now, TestData.EventDraft() with { DurationMs = 0 }).IsSuccess.ShouldBeTrue();

    [Fact]
    public void Create_UndefinedEnums_Fail()
    {
        CreateError(TestData.EventDraft() with { Severity = (Severity)9 }).Target.ShouldBe("severity");
        CreateError(TestData.EventDraft() with { ErrorCategory = (ErrorCategory)99 }).Target.ShouldBe("errorCategory");
    }

    [Fact]
    public void Create_MessageLength_IsLimited()
    {
        Event.Create(TestData.NewId(), SourceId, TestData.Now, TestData.EventDraft() with { Message = new string('m', 4_000) })
            .IsSuccess.ShouldBeTrue();
        CreateError(TestData.EventDraft() with { Message = new string('m', 4_001) }).Target.ShouldBe("message");
    }

    [Fact]
    public void Create_BlankMessage_IsNull() =>
        Event.Create(TestData.NewId(), SourceId, TestData.Now, TestData.EventDraft() with { Message = "  " }).Value.Message.ShouldBeNull();

    [Fact]
    public void Create_SeveralInvalidFields_ReportsAllOfThem()
    {
        var error = CreateError(TestData.EventDraft() with { HttpStatus = 42, DurationMs = -1, Message = new string('m', 4_001) });

        error.Code.ShouldBe(DomainErrorCodes.ValidationFailed);
        error.Flatten().Select(detail => detail.Target).ShouldBe(["httpStatus", "durationMs", "message"]);
    }

    [Fact]
    public void Create_AttributesWithinLimits_AreCopied()
    {
        var attributes = Enumerable.Range(0, 32).ToDictionary(index => $"key.{index}_x-y", index => new string('v', 1_000));

        var created = Event.Create(TestData.NewId(), SourceId, TestData.Now, TestData.EventDraft() with { Attributes = attributes }).Value;

        created.Attributes.Count.ShouldBe(32);
        created.Attributes.ShouldNotBeSameAs(attributes);
    }

    [Fact]
    public void Create_TooManyAttributes_Fails()
    {
        var attributes = Enumerable.Range(0, 33).ToDictionary(index => $"k{index}", _ => "v");

        CreateError(TestData.EventDraft() with { Attributes = attributes }).Target.ShouldBe("attributes");
    }

    [Theory]
    [InlineData("")]
    [InlineData("has space")]
    [InlineData("slash/")]
    [InlineData("ü")]
    public void Create_InvalidAttributeKey_Fails(string key) =>
        CreateError(TestData.EventDraft() with { Attributes = new Dictionary<string, string> { [key] = "v" } })
            .Target.ShouldBe("attributes");

    [Fact]
    public void Create_AttributeKeyTooLong_Fails() =>
        CreateError(TestData.EventDraft() with { Attributes = new Dictionary<string, string> { [new string('k', 65)] = "v" } })
            .Target.ShouldBe("attributes");

    [Fact]
    public void Create_InvalidAttributeValues_NameTheKey()
    {
        var error = CreateError(TestData.EventDraft() with
        {
            Attributes = new Dictionary<string, string> { ["long"] = new string('v', 1_001), ["missing"] = null! },
        });

        error.Flatten().Select(detail => detail.Target).ShouldBe(["attributes.long", "attributes.missing"]);
    }

    [Fact]
    public void Create_NegativeRedactionCount_IsAProgrammingError() =>
        Should.Throw<ArgumentOutOfRangeException>(() =>
            Event.Create(TestData.NewId(), SourceId, TestData.Now, TestData.EventDraft() with { RedactionCount = -1 }));

    [Fact]
    public void Create_MissingParts_AreProgrammingErrors()
    {
        Should.Throw<ArgumentNullException>(() => Event.Create(TestData.NewId(), SourceId, TestData.Now, null!));
        Should.Throw<ArgumentNullException>(() =>
            Event.Create(TestData.NewId(), SourceId, TestData.Now, TestData.EventDraft() with { ClientEventId = null! }));
        Should.Throw<ArgumentNullException>(() =>
            Event.Create(TestData.NewId(), SourceId, TestData.Now, TestData.EventDraft() with { Environment = null! }));
    }

    [Fact]
    public void LinkToIncident_ExceptionEvent_SetsTheIncident()
    {
        var created = TestData.Event(SourceId, TestData.FullEventDraft());
        var incidentId = TestData.NewId();

        created.LinkToIncident(incidentId);
        created.LinkToIncident(incidentId);

        created.IncidentId.ShouldBe(incidentId);
    }

    [Fact]
    public void LinkToIncident_AnotherIncident_Throws()
    {
        var created = TestData.Event(SourceId, TestData.FullEventDraft());
        created.LinkToIncident(TestData.NewId());

        Should.Throw<InvalidOperationException>(() => created.LinkToIncident(TestData.NewId()));
    }

    [Fact]
    public void LinkToIncident_EventWithoutException_Throws() =>
        Should.Throw<InvalidOperationException>(() => TestData.Event(SourceId).LinkToIncident(TestData.NewId()));

    [Theory]
    [InlineData("release", true)]
    [InlineData("a.b_c-d9", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("a b", false)]
    public void IsValidAttributeKey_FollowsTheRule(string? key, bool expected) =>
        Event.IsValidAttributeKey(key).ShouldBe(expected);

    [Fact]
    public void AnAttributeKey_HoldsAtMost64Characters()
    {
        Event.IsValidAttributeKey(new string('k', 64)).ShouldBeTrue();
        Event.IsValidAttributeKey(new string('k', 65)).ShouldBeFalse();
    }

    private static DomainError CreateError(EventDraft draft) =>
        Event.Create(TestData.NewId(), SourceId, TestData.Now, draft).Error!;
}
