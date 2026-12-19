using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Domain.Events;

namespace ObservabilityPlatform.UnitTests.Domain.Events;

public sealed class EventValueObjectTests
{
    [Theory]
    [InlineData("9f1c2b7e-0d4a-4c8e-9a51-2f0e7c1d3b6a")]
    [InlineData("order.created:42_v-1")]
    [InlineData("a")]
    public void ClientEventId_Valid_IsKept(string value) =>
        ClientEventId.Create(value).Value.Value.ShouldBe(value);

    [Theory]
    [InlineData(null, "required")]
    [InlineData("", "required")]
    [InlineData("has space", "only letters")]
    [InlineData("slash/", "only letters")]
    [InlineData("é", "only letters")]
    public void ClientEventId_Invalid_FailsOnEventId(string? value, string messagePart)
    {
        var error = ClientEventId.Create(value).Error!;

        error.Target.ShouldBe("eventId");
        error.Message.ShouldContain(messagePart);
    }

    [Fact]
    public void ClientEventId_Length_IsLimitedTo64()
    {
        ClientEventId.Create(new string('a', 64)).IsSuccess.ShouldBeTrue();
        ClientEventId.Create(new string('a', 65)).Error!.Message.ShouldContain("64");
    }

    [Fact]
    public void ClientEventId_Rehydrate_KeepsTheValue()
    {
        var id = ClientEventId.Rehydrate("abc");

        id.Value.ShouldBe("abc");
        id.ToString().ShouldBe("abc");
        id.ShouldBe(ClientEventId.Create("abc").Value);
        Should.Throw<ArgumentException>(() => ClientEventId.Rehydrate(string.Empty));
    }

    [Theory]
    [InlineData("c0a8012e-7f3b-4d2a")]
    [InlineData("00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01")]
    [InlineData("!~")]
    public void CorrelationId_VisibleAscii_IsKept(string value) =>
        CorrelationId.Create(value).Value.Value.ShouldBe(value);

    [Theory]
    [InlineData(null, "must not be empty")]
    [InlineData("", "must not be empty")]
    [InlineData("with space", "visible ASCII")]
    [InlineData("tab\t", "visible ASCII")]
    [InlineData("ü", "visible ASCII")]
    public void CorrelationId_Invalid_FailsOnCorrelationId(string? value, string messagePart)
    {
        var error = CorrelationId.Create(value).Error!;

        error.Target.ShouldBe("correlationId");
        error.Message.ShouldContain(messagePart);
    }

    [Fact]
    public void CorrelationId_Length_IsLimitedTo128()
    {
        CorrelationId.Create(new string('x', 128)).IsSuccess.ShouldBeTrue();
        CorrelationId.Create(new string('x', 129)).Error!.Message.ShouldContain("128");
    }

    [Fact]
    public void CorrelationId_Rehydrate_KeepsTheValue()
    {
        CorrelationId.Rehydrate("abc").ToString().ShouldBe("abc");
        Should.Throw<ArgumentException>(() => CorrelationId.Rehydrate(string.Empty));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void EnvironmentName_Blank_IsNone(string? value)
    {
        var environment = EnvironmentName.Create(value).Value;

        environment.ShouldBeSameAs(EnvironmentName.None);
        environment.IsNone.ShouldBeTrue();
        environment.Value.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("production", "production")]
    [InlineData(" Production ", "production")]
    [InlineData("eu-west.1_blue", "eu-west.1_blue")]
    public void EnvironmentName_Valid_IsTrimmedAndLowercased(string value, string expected)
    {
        var environment = EnvironmentName.Create(value).Value;

        environment.Value.ShouldBe(expected);
        environment.IsNone.ShouldBeFalse();
        environment.ToString().ShouldBe(expected);
    }

    [Theory]
    [InlineData("prod env", "only letters")]
    [InlineData("prod/1", "only letters")]
    [InlineData("çevre", "only letters")]
    public void EnvironmentName_Invalid_FailsOnEnvironment(string value, string messagePart)
    {
        var error = EnvironmentName.Create(value).Error!;

        error.Target.ShouldBe("environment");
        error.Message.ShouldContain(messagePart);
    }

    [Fact]
    public void EnvironmentName_Length_IsLimitedTo32()
    {
        EnvironmentName.Create(new string('e', 32)).IsSuccess.ShouldBeTrue();
        EnvironmentName.Create(new string('e', 33)).Error!.Message.ShouldContain("32");
    }

    [Fact]
    public void EnvironmentName_Rehydrate_MapsEmptyToNone()
    {
        EnvironmentName.Rehydrate(string.Empty).ShouldBeSameAs(EnvironmentName.None);
        EnvironmentName.Rehydrate("staging").Value.ShouldBe("staging");
        Should.Throw<ArgumentNullException>(() => EnvironmentName.Rehydrate(null!));
    }

    [Fact]
    public void ExceptionDetails_Valid_KeepsValuesAndNormalizesTheLocation()
    {
        var details = ExceptionDetails.Create(
            "  Npgsql.PostgresException ",
            "23505: duplicate key",
            "   at Orders.OrderService.CreateAsync(Order order) in /src/Orders/OrderService.cs:line 42",
            reportedLocation: null).Value;

        details.Type.ShouldBe("Npgsql.PostgresException");
        details.Message.ShouldBe("23505: duplicate key");
        details.StackTrace.ShouldStartWith("   at Orders");
        details.Location.ShouldBe("Orders.OrderService.CreateAsync");
    }

    [Fact]
    public void ExceptionDetails_ReportedLocation_WinsOverTheStackTrace() =>
        ExceptionDetails.Create("E", null, "at A.B()", "Orders.OrderService.Create").Value.Location
            .ShouldBe("Orders.OrderService.Create");

    [Fact]
    public void ExceptionDetails_EmptyOptionalParts_AreNull()
    {
        var details = ExceptionDetails.Create("E", string.Empty, string.Empty, string.Empty).Value;

        details.Message.ShouldBeNull();
        details.StackTrace.ShouldBeNull();
        details.Location.ShouldBeNull();
    }

    [Theory]
    [InlineData(null, "exception.type", "required")]
    [InlineData("  ", "exception.type", "required")]
    [InlineData("Bad\u0001Type", "exception.type", "control characters")]
    public void ExceptionDetails_InvalidType_Fails(string? type, string target, string messagePart)
    {
        var error = ExceptionDetails.Create(type, null, null, null).Error!;

        error.Target.ShouldBe(target);
        error.Message.ShouldContain(messagePart);
    }

    [Fact]
    public void ExceptionDetails_Lengths_AreLimited()
    {
        ExceptionDetails.Create(new string('T', 512), null, null, null).IsSuccess.ShouldBeTrue();
        ExceptionDetails.Create(new string('T', 513), null, null, null).Error!.Target.ShouldBe("exception.type");
        ExceptionDetails.Create("E", new string('m', 4_000), null, null).IsSuccess.ShouldBeTrue();
        ExceptionDetails.Create("E", new string('m', 4_001), null, null).Error!.Target.ShouldBe("exception.message");
        ExceptionDetails.Create("E", null, new string('s', 32_000), null).IsSuccess.ShouldBeTrue();
        ExceptionDetails.Create("E", null, new string('s', 32_001), null).Error!.Target.ShouldBe("exception.stackTrace");
        ExceptionDetails.Create("E", null, null, new string('l', 1_024)).IsSuccess.ShouldBeTrue();
        ExceptionDetails.Create("E", null, null, new string('l', 1_025)).Error!.Target.ShouldBe("exception.location");
    }

    [Fact]
    public void ExceptionDetails_Rehydrate_KeepsStoredValues()
    {
        var details = ExceptionDetails.Rehydrate("E", "m", "s", "A.B");

        details.ShouldBe(ExceptionDetails.Rehydrate("E", "m", "s", "A.B"));
        details.Location.ShouldBe("A.B");
        Should.Throw<ArgumentException>(() => ExceptionDetails.Rehydrate(string.Empty, null, null, null));
    }

    [Fact]
    public void ValueObjects_FailWithTheValidationCode()
    {
        new[]
        {
            ClientEventId.Create(null).Error!,
            CorrelationId.Create(null).Error!,
            EnvironmentName.Create("bad value").Error!,
            ExceptionDetails.Create(null, null, null, null).Error!,
        }.ShouldAllBe(error => error.Code == DomainErrorCodes.ValidationFailed);
    }
}
