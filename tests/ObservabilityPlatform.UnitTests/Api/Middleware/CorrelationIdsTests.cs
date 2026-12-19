using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using ObservabilityPlatform.Api.Middleware;

namespace ObservabilityPlatform.UnitTests.Api.Middleware;

public sealed class CorrelationIdsTests
{
    [Theory]
    [InlineData("abc")]
    [InlineData("A-b_c.d:e")]
    [InlineData("0123456789")]
    [InlineData("0af7651916cd43dd8448eb211c80319c")]
    public void IsValid_AllowedCharacters_ReturnsTrue(string value) =>
        CorrelationIds.IsValid(value).ShouldBeTrue();

    [Fact]
    public void IsValid_MaximumLength_ReturnsTrue() =>
        CorrelationIds.IsValid(new string('a', CorrelationIds.MaxLength)).ShouldBeTrue();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("has space")]
    [InlineData("semi;colon")]
    [InlineData("a/b")]
    [InlineData("<script>")]
    [InlineData("ünïcode")]
    [InlineData("line\nbreak")]
    public void IsValid_InvalidValue_ReturnsFalse(string? value) =>
        CorrelationIds.IsValid(value).ShouldBeFalse();

    [Fact]
    public void IsValid_TooLong_ReturnsFalse() =>
        CorrelationIds.IsValid(new string('a', CorrelationIds.MaxLength + 1)).ShouldBeFalse();

    [Fact]
    public void Resolve_SingleValidIncomingValue_KeepsIt() =>
        CorrelationIds.Resolve(new StringValues("client-123"), activity: null).ShouldBe("client-123");

    [Fact]
    public void Resolve_InvalidIncomingValueWithActivity_UsesTraceId()
    {
        using var activity = new Activity("test").Start();

        var resolved = CorrelationIds.Resolve(new StringValues("bad value!"), activity);

        resolved.ShouldBe(activity.TraceId.ToHexString());
    }

    [Fact]
    public void Resolve_SeveralIncomingValues_IgnoresThem()
    {
        using var activity = new Activity("test").Start();

        var resolved = CorrelationIds.Resolve(new StringValues(["one", "two"]), activity);

        resolved.ShouldBe(activity.TraceId.ToHexString());
    }

    [Fact]
    public void Resolve_NoIncomingValueAndNoActivity_GeneratesUuidVersion7()
    {
        var resolved = CorrelationIds.Resolve(StringValues.Empty, activity: null);

        resolved.Length.ShouldBe(32);
        Guid.ParseExact(resolved, "N").Version.ShouldBe(7);
    }

    [Fact]
    public void TryGet_StoredValue_ReturnsIt()
    {
        var context = new DefaultHttpContext();
        context.Items[CorrelationIds.HttpContextItemKey] = "abc";

        CorrelationIds.TryGet(context, out var id).ShouldBeTrue();
        id.ShouldBe("abc");
    }

    [Fact]
    public void TryGet_NoValue_ReturnsFalse()
    {
        CorrelationIds.TryGet(new DefaultHttpContext(), out var id).ShouldBeFalse();
        id.ShouldBeNull();
    }

    [Fact]
    public void TryGet_ValueOfWrongType_ReturnsFalse()
    {
        var context = new DefaultHttpContext();
        context.Items[CorrelationIds.HttpContextItemKey] = 42;

        CorrelationIds.TryGet(context, out _).ShouldBeFalse();
    }
}
