using System.Net;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.Testing;
using ObservabilityPlatform.Testing.Builders;

namespace ObservabilityPlatform.UnitTests.Domain.Audit;

public sealed class AuditTests
{
    public static TheoryData<string> Actions => [.. AuditActions.All];

    [Fact]
    public void Actions_AreUnique_AndEachHasACategory()
    {
        AuditActions.All.Count.ShouldBe(18);
        AuditActions.All.ShouldBeUnique();
        AuditActions.All.ShouldAllBe(action => AuditActions.IsKnown(action));
    }

    [Theory]
    [MemberData(nameof(Actions))]
    public void Action_IsListedInTheArchitecture(string action) =>
        File.ReadAllText(RepositoryRoot.Combine("docs", "ARCHITECTURE.md")).ShouldContain($"`{action}`");

    [Theory]
    [InlineData(AuditActions.IncidentStatusChanged, AuditCategory.Incident)]
    [InlineData(AuditActions.SourceKeyCreated, AuditCategory.Administration)]
    [InlineData(AuditActions.UserRolesChanged, AuditCategory.Administration)]
    [InlineData(AuditActions.BootstrapSuperAdministratorApplied, AuditCategory.Administration)]
    [InlineData(AuditActions.AuthenticationFailed, AuditCategory.Security)]
    [InlineData(AuditActions.AccessDenied, AuditCategory.Security)]
    [InlineData(AuditActions.MfaRequired, AuditCategory.Security)]
    public void CategoryOf_FollowsThePrefix(string action, AuditCategory expected) =>
        AuditActions.CategoryOf(action).ShouldBe(expected);

    [Fact]
    public void Categories_MatchTheActionPrefixes()
    {
        foreach (var action in AuditActions.All)
        {
            var expected = action.Split('.')[0] switch
            {
                "incident" => AuditCategory.Incident,
                "security" => AuditCategory.Security,
                _ => AuditCategory.Administration,
            };
            AuditActions.CategoryOf(action).ShouldBe(expected, action);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("incident.deleted")]
    [InlineData("INCIDENT.STATUS_CHANGED")]
    public void UnknownAction_IsNotKnown_AndHasNoCategory(string? action)
    {
        AuditActions.IsKnown(action).ShouldBeFalse();
        Should.Throw<ArgumentException>(() => AuditActions.CategoryOf(action!));
    }

    [Fact]
    public void Enums_HaveStableNumbers()
    {
        Enum.GetValues<AuditCategory>().Select(value => (int)value).ShouldBe([0, 1, 2]);
        Enum.GetValues<ActorType>().Select(value => (int)value).ShouldBe([0, 1, 2, 3]);
        Enum.GetValues<AuditOutcome>().Select(value => (int)value).ShouldBe([0, 1, 2]);
    }

    [Fact]
    public void Actors_DescribeWhoActed()
    {
        var user = AuditActor.ForUser(TestData.Operator);
        user.Type.ShouldBe(ActorType.User);
        user.Id.ShouldBe(TestData.Operator.UserId.ToString());
        user.Display.ShouldBe(TestData.Operator.DisplayName);

        var sourceId = TestData.NewId();
        var source = AuditActor.ForSource(sourceId, new string('s', 300));
        source.Type.ShouldBe(ActorType.Source);
        source.Id.ShouldBe(sourceId.ToString());
        source.Display!.Length.ShouldBe(AuditActor.DisplayMaxLength);

        AuditActor.System.Type.ShouldBe(ActorType.System);
        AuditActor.Anonymous.Type.ShouldBe(ActorType.Anonymous);
        AuditActor.Anonymous.Id.ShouldBeNull();
        AuditActor.Unidentified(null).ShouldBeSameAs(AuditActor.Anonymous);
        AuditActor.Unidentified(" ").ShouldBeSameAs(AuditActor.Anonymous);
        AuditActor.Unidentified("k1a2b3c4").Id.ShouldBe("k1a2b3c4");
        AuditActor.Unidentified(new string('k', 200)).Id!.Length.ShouldBe(AuditActor.IdMaxLength);
    }

    [Fact]
    public void Actors_RequireTheirParts()
    {
        Should.Throw<ArgumentNullException>(() => AuditActor.ForUser(null!));
        Should.Throw<ArgumentException>(() => AuditActor.ForSource(TestData.NewId(), " "));
    }

    [Fact]
    public void Record_KeepsEveryPart_AndDerivesTheCategory()
    {
        var id = TestData.NewId();
        var occurredAt = new DateTimeOffset(2026, 12, 19, 14, 0, 0, TimeSpan.FromHours(2));

        var entry = AuditEntry.Record(id, occurredAt, new AuditDraft
        {
            Action = AuditActions.IncidentStatusChanged,
            Actor = AuditActor.ForUser(TestData.Operator),
            TargetType = AuditTargets.Incident,
            TargetId = "  incident-1 ",
            Before = """{"status":"New"}""",
            After = """{"status":"Reviewed"}""",
            Note = " checked ",
            CorrelationId = "corr-1",
            ClientIp = IPAddress.Parse("192.0.2.10"),
        });

        entry.Id.ShouldBe(id);
        entry.OccurredAt.ShouldBe(occurredAt);
        entry.OccurredAt.Offset.ShouldBe(TimeSpan.Zero);
        entry.Category.ShouldBe(AuditCategory.Incident);
        entry.Action.ShouldBe(AuditActions.IncidentStatusChanged);
        entry.ActorType.ShouldBe(ActorType.User);
        entry.ActorId.ShouldBe(TestData.Operator.UserId.ToString());
        entry.ActorDisplay.ShouldBe(TestData.Operator.DisplayName);
        entry.TargetType.ShouldBe(AuditTargets.Incident);
        entry.TargetId.ShouldBe("incident-1");
        entry.Before.ShouldBe("""{"status":"New"}""");
        entry.After.ShouldBe("""{"status":"Reviewed"}""");
        entry.Note.ShouldBe("checked");
        entry.Outcome.ShouldBe(AuditOutcome.Success);
        entry.CorrelationId.ShouldBe("corr-1");
        entry.ClientIp.ShouldBe(IPAddress.Parse("192.0.2.10"));
        entry.OccurrenceCount.ShouldBe(1);
    }

    [Fact]
    public void Record_CutsFreeText_SoAuditingNeverFailsAChange()
    {
        var entry = AuditEntry.Record(TestData.NewId(), TestData.Now, new AuditDraft
        {
            Action = AuditActions.AuthenticationFailed,
            Actor = AuditActor.Anonymous,
            Outcome = AuditOutcome.Failure,
            TargetId = new string('t', 500),
            Note = new string('n', 5_000),
            CorrelationId = new string('c', 500),
            OccurrenceCount = 37,
        });

        entry.TargetId!.Length.ShouldBe(AuditEntry.TargetIdMaxLength);
        entry.Note!.Length.ShouldBe(AuditEntry.NoteMaxLength);
        entry.Note.ShouldEndWith("…");
        entry.CorrelationId!.Length.ShouldBe(AuditEntry.CorrelationIdMaxLength);
        entry.Category.ShouldBe(AuditCategory.Security);
        entry.OccurrenceCount.ShouldBe(37);
        entry.TargetType.ShouldBeNull();
    }

    [Fact]
    public void Record_BrokenRules_AreProgrammingErrors()
    {
        var valid = new AuditDraft { Action = AuditActions.SourceRegistered, Actor = AuditActor.System };

        Should.Throw<ArgumentNullException>(() => AuditEntry.Record(TestData.NewId(), TestData.Now, null!));
        Should.Throw<ArgumentNullException>(() => AuditEntry.Record(TestData.NewId(), TestData.Now, valid with { Actor = null! }));
        Should.Throw<ArgumentException>(() => AuditEntry.Record(TestData.NewId(), TestData.Now, valid with { Action = "source.deleted" }));
        Should.Throw<ArgumentException>(() => AuditEntry.Record(TestData.NewId(), TestData.Now, valid with { Outcome = (AuditOutcome)7 }));
        Should.Throw<ArgumentOutOfRangeException>(() => AuditEntry.Record(TestData.NewId(), TestData.Now, valid with { OccurrenceCount = 0 }));
        Should.Throw<ArgumentException>(() => AuditEntry.Record(TestData.NewId(), TestData.Now, valid with { TargetType = new string('t', 65) }));
        AuditEntry.Record(TestData.NewId(), TestData.Now, valid with { TargetType = new string('t', 64) }).TargetType!.Length.ShouldBe(64);
    }
}
