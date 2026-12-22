using System.Text.Json;
using ObservabilityPlatform.Application.Ingestion;
using ObservabilityPlatform.Application.Ingestion.Sanitization;
using ObservabilityPlatform.Contracts.Ingestion;
using ObservabilityPlatform.Domain.Events;

namespace ObservabilityPlatform.UnitTests.Application.Ingestion;

/// <summary>Reading one submitted event (spec F1, D-042): every field, every reason to reject, every warning.</summary>
public sealed class EventPayloadReaderTests
{
    private const string Valid = "\"eventId\":\"evt-1\",\"occurredAt\":\"2026-12-19T09:59:00Z\",\"severity\":\"Error\"";
    private static readonly DateTimeOffset ReceivedAt = new(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid SourceId = Guid.Parse("0193f4a0-0000-7000-8000-000000000001");
    private static readonly Guid EventId = Guid.Parse("0193f4a0-0000-7000-8000-0000000000e1");

    [Fact]
    public void AMinimalEvent_IsAccepted_WithDefaults()
    {
        var result = Read("{" + Valid + "}");

        var occurrence = result.ValidEvent.ShouldNotBeNull();
        result.EventId.ShouldBe("evt-1");
        result.Errors.ShouldBeEmpty();
        result.Warnings.ShouldBeEmpty();
        occurrence.Id.ShouldBe(EventId);
        occurrence.SourceId.ShouldBe(SourceId);
        occurrence.ReceivedAt.ShouldBe(ReceivedAt);
        occurrence.ClientEventId.Value.ShouldBe("evt-1");
        occurrence.OccurredAt.ShouldBe(new DateTimeOffset(2026, 12, 19, 9, 59, 0, TimeSpan.Zero));
        occurrence.Severity.ShouldBe(Severity.Error);
        occurrence.Environment.ShouldBe(EnvironmentName.None);
        occurrence.Endpoint.ShouldBeNull();
        occurrence.HttpStatus.ShouldBeNull();
        occurrence.DurationMs.ShouldBeNull();
        occurrence.Message.ShouldBeNull();
        occurrence.ErrorCategory.ShouldBeNull();
        occurrence.CorrelationId.ShouldBeNull();
        occurrence.Exception.ShouldBeNull();
        occurrence.Fingerprint.ShouldBeNull();
        occurrence.Attributes.ShouldBeEmpty();
        occurrence.RedactionCount.ShouldBe(0);
    }

    [Fact]
    public void AFullEvent_MapsEveryField()
    {
        var result = Read("""
            {
              "eventId": "9f1c2b7e-0d4a",
              "occurredAt": "2026-12-19T11:58:30.5+02:00",
              "severity": "critical",
              "environment": " Production ",
              "endpoint": "post https://shop.example/api/orders/42?debug=1",
              "httpStatus": 500,
              "durationMs": 812.4,
              "message": "Order creation failed",
              "errorCategory": "external-service",
              "correlationId": "c0a8012e-7f3b",
              "exception": {
                "type": " Npgsql.PostgresException ",
                "message": "23505: duplicate key",
                "stackTrace": "   at Orders.OrderService.CreateAsync(Order order) in /src/Orders/OrderService.cs:line 42",
                "location": null
              },
              "attributes": { "release": "2026.12.3", "retries": 3, "cached": false, "beta": true, "ratio": 0.25 }
            }
            """);

        var occurrence = result.ValidEvent.ShouldNotBeNull();
        occurrence.OccurredAt.ShouldBe(new DateTimeOffset(2026, 12, 19, 9, 58, 30, 500, TimeSpan.Zero));
        occurrence.Severity.ShouldBe(Severity.Critical);
        occurrence.Environment.Value.ShouldBe("production");
        occurrence.Endpoint!.Value.ShouldBe("POST /api/orders/{id}");
        occurrence.HttpStatus.ShouldBe(500);
        occurrence.DurationMs.ShouldBe(812.4);
        occurrence.Message.ShouldBe("Order creation failed");
        occurrence.ErrorCategory.ShouldBe(ErrorCategory.ExternalService);
        occurrence.CorrelationId!.Value.ShouldBe("c0a8012e-7f3b");
        occurrence.Exception!.Type.ShouldBe("Npgsql.PostgresException");
        occurrence.Exception.Message.ShouldBe("23505: duplicate key");
        occurrence.Exception.Location.ShouldBe("Orders.OrderService.CreateAsync");
        occurrence.Fingerprint.ShouldNotBeNull();
        occurrence.Attributes.ShouldBe(new Dictionary<string, string>
        {
            ["beta"] = "true",
            ["cached"] = "false",
            ["ratio"] = "0.25",
            ["release"] = "2026.12.3",
            ["retries"] = "3",
        });
        result.Warnings.ShouldBeEmpty();
    }

    [Fact]
    public void FieldNames_IgnoreCase()
    {
        var result = Read("""{ "EVENTID": "a", "OccurredAt": "2026-12-19T09:59:00Z", "Severity": "WARNING", "HTTPSTATUS": 404 }""");

        result.ValidEvent!.Severity.ShouldBe(Severity.Warning);
        result.ValidEvent.HttpStatus.ShouldBe(404);
    }

    [Fact]
    public void EmptyOptionalValues_CountAsNotSent()
    {
        var result = Read("{" + Valid + """
            , "environment": "", "endpoint": " ", "message": "", "errorCategory": "", "correlationId": "",
              "httpStatus": null, "durationMs": null, "exception": null, "attributes": null }
            """);

        var occurrence = result.ValidEvent.ShouldNotBeNull();
        occurrence.Environment.ShouldBe(EnvironmentName.None);
        occurrence.Endpoint.ShouldBeNull();
        occurrence.Message.ShouldBeNull();
        occurrence.ErrorCategory.ShouldBeNull();
        occurrence.CorrelationId.ShouldBeNull();
        occurrence.Exception.ShouldBeNull();
        occurrence.Attributes.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("42")]
    [InlineData("\"text\"")]
    [InlineData("[]")]
    [InlineData("null")]
    public void SomethingOtherThanAnObject_IsRejected(string json)
    {
        var result = Read(json);

        result.ValidEvent.ShouldBeNull();
        result.EventId.ShouldBeNull();
        result.Errors.ShouldBe([new IngestIssue("event", IngestIssueCodes.InvalidType, "Each event must be a JSON object.")]);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "eventId": null, "occurredAt": null, "severity": null }""")]
    [InlineData("""{ "eventId": "", "occurredAt": " ", "severity": "" }""")]
    public void MissingRequiredFields_AreEachReported(string json)
    {
        var result = Read(json);

        result.ValidEvent.ShouldBeNull();
        result.Errors.ShouldBe(
        [
            new IngestIssue("eventId", IngestIssueCodes.Required, "eventId is required."),
            new IngestIssue("occurredAt", IngestIssueCodes.Required, "occurredAt is required."),
            new IngestIssue("severity", IngestIssueCodes.Required, "severity is required."),
        ]);
    }

    [Fact]
    public void WrongJsonTypes_AreEachReported()
    {
        var result = Read("""
            {
              "eventId": 1, "occurredAt": 1734600000, "severity": 2, "environment": 1, "endpoint": true,
              "httpStatus": "500", "durationMs": "8", "message": {}, "errorCategory": [], "correlationId": 5,
              "exception": "boom", "attributes": [1]
            }
            """);

        result.Errors.Select(error => (error.Field, error.Code)).ShouldBe(
        [
            ("eventId", IngestIssueCodes.InvalidType),
            ("occurredAt", IngestIssueCodes.InvalidType),
            ("severity", IngestIssueCodes.InvalidType),
            ("environment", IngestIssueCodes.InvalidType),
            ("endpoint", IngestIssueCodes.InvalidType),
            ("httpStatus", IngestIssueCodes.InvalidType),
            ("durationMs", IngestIssueCodes.InvalidType),
            ("message", IngestIssueCodes.InvalidType),
            ("errorCategory", IngestIssueCodes.InvalidType),
            ("correlationId", IngestIssueCodes.InvalidType),
            ("exception", IngestIssueCodes.InvalidType),
            ("attributes", IngestIssueCodes.InvalidType),
        ]);
        result.Errors[0].Message.ShouldBe("eventId must be a string.");
        result.Errors[5].Message.ShouldBe("httpStatus must be a number.");
        result.Errors[10].Message.ShouldBe("exception must be an object with at least a type.");
        result.Errors[11].Message.ShouldBe("attributes must be an object of names and values.");
    }

    [Fact]
    public void InvalidValues_AreAllReported_TogetherWithTheDomainRules()
    {
        var result = Read($$"""
            {
              "eventId": "has space", "occurredAt": "2026-12-19T09:59:00", "severity": "Fatal",
              "environment": "Prod!", "endpoint": "GET /a\u0001b", "httpStatus": 99, "durationMs": -1,
              "message": "{{new string('m', 4_001)}}", "correlationId": "{{new string('c', 129)}}"
            }
            """);

        result.ValidEvent.ShouldBeNull();
        result.EventId.ShouldBeNull();
        result.Errors.Select(error => (error.Field, error.Code)).ShouldBe(
        [
            ("eventId", IngestIssueCodes.InvalidValue),
            ("occurredAt", IngestIssueCodes.InvalidValue),
            ("severity", IngestIssueCodes.InvalidValue),
            ("environment", IngestIssueCodes.InvalidValue),
            ("endpoint", IngestIssueCodes.InvalidValue),
            ("message", IngestIssueCodes.InvalidValue),
            ("correlationId", IngestIssueCodes.InvalidValue),
            ("httpStatus", IngestIssueCodes.InvalidValue),
            ("durationMs", IngestIssueCodes.InvalidValue),
        ]);
        result.Errors.Single(error => error.Field == "occurredAt").Message
            .ShouldBe("occurredAt must be an ISO 8601 date and time with an offset, such as 2026-12-19T10:15:30.123Z.");
        result.Errors.Single(error => error.Field == "severity").Message.ShouldBe("severity must be one of: Information, Warning, Error, Critical.");
        result.Errors.Single(error => error.Field == "message").Message.ShouldBe("message must not be longer than 4,000 characters.");
        result.Errors.Single(error => error.Field == "httpStatus").Message.ShouldBe("httpStatus must be between 100 and 599.");
    }

    [Theory]
    [InlineData("500.5", "httpStatus must be a whole number.")]
    [InlineData("1e3", "httpStatus must be a whole number.")]
    [InlineData("99999999999", "httpStatus must be a whole number.")]
    public void AnHttpStatusThatIsNotAWholeNumber_IsRejected(string value, string message)
    {
        var result = Read("{" + Valid + ", \"httpStatus\": " + value + "}");

        result.Errors.ShouldBe([new IngestIssue("httpStatus", IngestIssueCodes.InvalidValue, message)]);
        result.EventId.ShouldBe("evt-1");
    }

    [Fact]
    public void ADurationTooLargeForADouble_IsRejected()
    {
        var result = Read("{" + Valid + ", \"durationMs\": 1e400}");

        result.Errors.ShouldBe([new IngestIssue("durationMs", IngestIssueCodes.InvalidValue, "durationMs must be a finite number.")]);
    }

    [Theory]
    [InlineData("2026-12-19T10:05:00Z", true)]
    [InlineData("2026-12-19T10:05:00.001Z", false)]
    [InlineData("2026-12-12T10:00:00Z", true)]
    [InlineData("2026-12-12T09:59:59.999Z", false)]
    [InlineData("2026-12-19T12:00:00+02:00", true)]
    [InlineData("2026-12-19T05:00:00-05:00", true)]
    [InlineData("2026-12-19T10:00:00z", false)]
    [InlineData("2026-12-19T10:00:00", false)]
    [InlineData("2026-12-19", false)]
    [InlineData("yesterday", false)]
    public void OccurredAt_MustHaveAnOffset_AndBeInTheWindow(string occurredAt, bool accepted)
    {
        var result = Read($$"""{ "eventId": "a", "occurredAt": "{{occurredAt}}", "severity": "Error" }""");

        (result.ValidEvent is not null).ShouldBe(accepted);
    }

    [Fact]
    public void TheWindowMessages_NameTheConfiguredLimits()
    {
        var options = new IngestionOptions { MaxFutureSkew = TimeSpan.FromSeconds(90), MaxAge = TimeSpan.FromDays(1) };

        var future = Read("""{ "eventId": "a", "occurredAt": "2026-12-19T10:02:00Z", "severity": "Error" }""", options);
        var past = Read("""{ "eventId": "a", "occurredAt": "2026-12-18T09:00:00Z", "severity": "Error" }""", options);

        future.Errors.Single().Message.ShouldBe("occurredAt must not be more than 90 seconds in the future.");
        past.Errors.Single().Message.ShouldBe("occurredAt must not be more than 1 day in the past.");
    }

    [Theory]
    [InlineData(0, 0, 0, 0, "0 seconds")]
    [InlineData(0, 0, 0, 1, "1 second")]
    [InlineData(0, 0, 1, 30, "90 seconds")]
    [InlineData(0, 0, 1, 0, "1 minute")]
    [InlineData(0, 0, 5, 0, "5 minutes")]
    [InlineData(0, 1, 0, 0, "1 hour")]
    [InlineData(0, 36, 0, 0, "36 hours")]
    [InlineData(1, 0, 0, 0, "1 day")]
    [InlineData(7, 0, 0, 0, "7 days")]
    public void Describe_UsesTheLargestWholeUnit(int days, int hours, int minutes, int seconds, string expected)
    {
        EventPayloadReader.Describe(new TimeSpan(days, hours, minutes, seconds)).ShouldBe(expected);
    }

    [Fact]
    public void AFieldGivenTwice_IsRejectedOnce()
    {
        var result = Read("""{ "eventId": "a", "EventId": "b", "eventid": "c", "occurredAt": "2026-12-19T09:59:00Z", "severity": "Error" }""");

        result.Errors.ShouldBe([new IngestIssue("eventId", IngestIssueCodes.InvalidValue, "eventId is given more than once.")]);
        result.EventId.ShouldBe("a");
    }

    [Fact]
    public void FieldsNamingTheSource_AreIgnoredWithAWarning_AndUnknownFieldsSilently()
    {
        var result = Read("{" + Valid + """
            , "source": "payments", "Source": "again", "SOURCEID": "x", "sourceName": "y", "somethingElse": { "deep": [1] } }
            """);

        result.ValidEvent.ShouldNotBeNull();
        result.Warnings.ShouldBe(
        [
            new IngestIssue("source", IngestIssueCodes.Ignored, "The source is always taken from the API key, so this field was ignored."),
            new IngestIssue("sourceId", IngestIssueCodes.Ignored, "The source is always taken from the API key, so this field was ignored."),
            new IngestIssue("sourceName", IngestIssueCodes.Ignored, "The source is always taken from the API key, so this field was ignored."),
        ]);
    }

    [Fact]
    public void AnUnknownErrorCategory_IsStoredAsOther_WithAWarning()
    {
        var result = Read("{" + Valid + ", \"errorCategory\": \"cosmic-rays\"}");

        result.ValidEvent!.ErrorCategory.ShouldBe(ErrorCategory.Other);
        result.Warnings.ShouldBe(
        [
            new IngestIssue("errorCategory", IngestIssueCodes.Unrecognized, "This error category is not known, so the event was stored with the category Other."),
        ]);
    }

    [Fact]
    public void ExceptionProblems_AreReportedPerField()
    {
        var result = Read("{" + Valid + $$"""
            , "exception": {
                "message": "{{new string('m', 4_001)}}",
                "stackTrace": "{{new string('s', 32_001)}}",
                "location": "{{new string('l', 1_025)}}",
                "Message": "twice"
              } }
            """);

        result.Errors.Select(error => (error.Field, error.Code)).ShouldBe(
        [
            ("exception.message", IngestIssueCodes.InvalidValue),
            ("exception.type", IngestIssueCodes.Required),
            ("exception.message", IngestIssueCodes.InvalidValue),
            ("exception.stackTrace", IngestIssueCodes.InvalidValue),
            ("exception.location", IngestIssueCodes.InvalidValue),
        ]);
        result.Errors[0].Message.ShouldBe("exception.message is given more than once.");
        result.Errors[3].Message.ShouldBe("exception.stackTrace must not be longer than 32,000 characters.");
    }

    [Fact]
    public void AnExceptionTypeTooLongOrWithControlCharacters_IsRejected()
    {
        var tooLong = Read("{" + Valid + $$""", "exception": { "type": "{{new string('T', 513)}}" } }""");
        var control = Read("{" + Valid + """, "exception": { "type": "Bad\tType" } }""");

        tooLong.Errors.ShouldBe([new IngestIssue("exception.type", IngestIssueCodes.InvalidValue, "exception.type must not be longer than 512 characters.")]);
        control.Errors.ShouldBe([new IngestIssue("exception.type", IngestIssueCodes.InvalidValue, "exception.type must not contain control characters.")]);
    }

    [Fact]
    public void AttributeProblems_AreReportedPerAttribute()
    {
        var result = Read("{" + Valid + $$"""
            , "attributes": {
                "ok": "fine",
                "nested": { "a": 1 },
                "list": [1],
                "nothing": null,
                "long": "{{new string('v', 1_001)}}",
                "big": 1{{new string('0', 1_000)}},
                "bad name": "x",
                "ok": "again"
              } }
            """);

        result.Errors.ShouldBe(
        [
            new IngestIssue("attributes.nested", IngestIssueCodes.InvalidType, "Attribute values must be text, numbers or true/false."),
            new IngestIssue("attributes.list", IngestIssueCodes.InvalidType, "Attribute values must be text, numbers or true/false."),
            new IngestIssue("attributes.nothing", IngestIssueCodes.InvalidType, "Attribute values must be text, numbers or true/false."),
            new IngestIssue("attributes.long", IngestIssueCodes.InvalidValue, "Attribute values must not be longer than 1,000 characters."),
            new IngestIssue("attributes.big", IngestIssueCodes.InvalidValue, "Attribute values must not be longer than 1,000 characters."),
            new IngestIssue("attributes.ok", IngestIssueCodes.InvalidValue, "This attribute is given more than once."),
            new IngestIssue("attributes", IngestIssueCodes.InvalidValue, "Attribute names must be 1 to 64 letters, digits or the characters _ . -"),
        ]);
    }

    [Fact]
    public void AnInvalidAttributeNameGivenTwice_IsReportedWithoutRepeatingTheName()
    {
        var result = Read("{" + Valid + """, "attributes": { "a b": "1", "a b": "2" } }""");

        result.Errors.ShouldContain(new IngestIssue("attributes", IngestIssueCodes.InvalidValue, "This attribute is given more than once."));
    }

    [Fact]
    public void MoreThan32Attributes_AreRejected_BeforeAnyIsRead()
    {
        var attributes = string.Join(", ", Enumerable.Range(0, 33).Select(index => $"\"a{index}\": {index}"));

        var result = Read("{" + Valid + ", \"attributes\": {" + attributes + "} }");

        result.Errors.ShouldBe([new IngestIssue("attributes", IngestIssueCodes.InvalidValue, "attributes must not have more than 32 entries.")]);
    }

    [Fact]
    public void ValuesOfExactlyTheMaximumLength_AreStoredWhole()
    {
        var attributes = string.Join(", ", Enumerable.Range(1, Event.MaxAttributes - 1).Select(index => $"\"a{index}\": {index}"));
        var message = new string('m', Event.MessageMaxLength);
        var value = new string('v', Event.AttributeValueMaxLength);

        var result = Read("{" + Valid + $$""", "message": "{{message}}", "attributes": { "a0": "{{value}}", {{attributes}} } }""");

        var occurrence = result.ValidEvent.ShouldNotBeNull();
        result.Warnings.ShouldBeEmpty();
        occurrence.Message.ShouldBe(message);
        occurrence.Attributes.Count.ShouldBe(32);
        occurrence.Attributes["a0"].ShouldBe(value);
    }

    [Fact]
    public void SecretsInEveryTextField_AreRedacted_CountedAndReportedPerField()
    {
        var result = Read("""
            {
              "eventId": "evt-secret", "occurredAt": "2026-12-19T09:59:00Z", "severity": "Error",
              "endpoint": "amqp://svc:hunter2@broker.internal/orders",
              "message": "login for jane@example.com with password=hunter2 failed",
              "correlationId": "pwd=hunter2",
              "exception": {
                "type": "Auth.TokenException",
                "message": "Bearer AbCdEf0123456789xyz was rejected",
                "stackTrace": "at Pay.Charge(card 4111111111111111)",
                "location": "Pay.Charge secret=hunter2"
              },
              "attributes": { "db_password": "hunter2", "note": "key obs_AbCdEfGh12345678_abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQ", "region": "eu-1" }
            }
            """);

        var occurrence = result.ValidEvent.ShouldNotBeNull();
        occurrence.Endpoint!.Value.ShouldBe("amqp://svc:[REDACTED:password]@broker.internal/orders");
        occurrence.Message.ShouldBe("login for ***@example.com with password=[REDACTED:secret] failed");
        occurrence.CorrelationId!.Value.ShouldBe("pwd=[REDACTED:secret]");
        occurrence.Exception!.Type.ShouldBe("Auth.TokenException");
        occurrence.Exception.Message.ShouldBe("Bearer [REDACTED:bearer] was rejected");
        occurrence.Exception.StackTrace.ShouldBe("at Pay.Charge(card [REDACTED:card])");
        occurrence.Attributes["db_password"].ShouldBe("[REDACTED:attribute]");
        occurrence.Attributes["note"].ShouldBe("key [REDACTED:api-key]");
        occurrence.Attributes["region"].ShouldBe("eu-1");
        occurrence.RedactionCount.ShouldBe(9);
        result.Warnings.Select(warning => (warning.Field, warning.Code, warning.Message)).ShouldBe(
        [
            ("endpoint", IngestIssueCodes.Redacted, "1 value that looked like a secret or personal data was replaced."),
            ("message", IngestIssueCodes.Redacted, "2 values that looked like secrets or personal data were replaced."),
            ("correlationId", IngestIssueCodes.Redacted, "1 value that looked like a secret or personal data was replaced."),
            ("exception.message", IngestIssueCodes.Redacted, "1 value that looked like a secret or personal data was replaced."),
            ("exception.stackTrace", IngestIssueCodes.Redacted, "1 value that looked like a secret or personal data was replaced."),
            ("exception.location", IngestIssueCodes.Redacted, "1 value that looked like a secret or personal data was replaced."),
            ("attributes.db_password", IngestIssueCodes.Redacted, "1 value that looked like a secret or personal data was replaced."),
            ("attributes.note", IngestIssueCodes.Redacted, "1 value that looked like a secret or personal data was replaced."),
        ], ignoreOrder: true);
    }

    [Fact]
    public void ARedactedValue_IsCutBackToItsLimit_WhenTheMarkerMadeItLonger()
    {
        var message = new string('m', 3_990) + " pwd=ab";
        var endpoint = "job:" + new string('j', 280) + " pwd=ab";

        var result = Read("{" + Valid + $$""", "message": "{{message}}", "endpoint": "{{endpoint}}" }""");

        var occurrence = result.ValidEvent.ShouldNotBeNull();
        occurrence.Message!.Length.ShouldBe(Event.MessageMaxLength);
        occurrence.Endpoint!.Value.Length.ShouldBe(Endpoint.MaxLength);
        occurrence.Message.ShouldNotContain("pwd=ab");
    }

    [Fact]
    public void WithAnAllowlist_OnlyListedAttributesAreKept_AndSensitiveNamesAreStillRedacted()
    {
        var options = new IngestionOptions();
        options.AllowedAttributeNames.Add("region");
        options.AllowedAttributeNames.Add("Auth_Token");

        var result = Read("{" + Valid + """, "attributes": { "region": "eu-1", "release": "2026.12", "auth-token": "abc" } }""", options);

        var occurrence = result.ValidEvent.ShouldNotBeNull();
        occurrence.Attributes.ShouldBe(new Dictionary<string, string> { ["auth-token"] = "[REDACTED:attribute]", ["region"] = "eu-1" });
        result.Warnings.ShouldContain(new IngestIssue(
            "attributes.release", IngestIssueCodes.NotAllowed, "This attribute is not on the approved list, so it was not stored."));
    }

    [Fact]
    public void ConfiguredSensitiveNames_AreRedactedToo()
    {
        var options = new IngestionOptions();
        options.SensitiveAttributeNames.Add("tenant");

        var result = Read("{" + Valid + """, "attributes": { "tenant_id": "acme", "region": "eu-1" } }""", options);

        result.ValidEvent!.Attributes["tenant_id"].ShouldBe("[REDACTED:attribute]");
        result.ValidEvent.Attributes["region"].ShouldBe("eu-1");
    }

    [Fact]
    public void AValidEventIdIsEchoed_EvenWhenTheEventIsRejected()
    {
        var result = Read("""{ "eventId": "evt-9", "occurredAt": "2026-12-19T09:59:00Z", "severity": "Error", "httpStatus": 700 }""");

        result.ValidEvent.ShouldBeNull();
        result.EventId.ShouldBe("evt-9");
    }

    [Fact]
    public void Results_RequireTheirParts()
    {
        Should.Throw<ArgumentNullException>(() => EventReadResult.Accepted(null!, []));
        Should.Throw<ArgumentNullException>(() => EventReadResult.Rejected("x", null!));
        Should.Throw<ArgumentException>(() => EventReadResult.Rejected("x", []));
    }

    private static EventReadResult Read(string json, IngestionOptions? options = null)
    {
        options ??= new IngestionOptions();
        var reader = new EventPayloadReader(options, new AttributeNamePolicy(options), SecretRedactor.Default);
        using var document = JsonDocument.Parse(json);
        return reader.Read(document.RootElement, EventId, SourceId, ReceivedAt);
    }
}
