using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using ObservabilityPlatform.Domain.Events;
using ObservabilityPlatform.Domain.Incidents;
using ObservabilityPlatform.Infrastructure.Persistence.Configurations;

namespace ObservabilityPlatform.UnitTests.Infrastructure.Persistence;

public sealed class ModelConversionsTests
{
    private enum Gapped
    {
        First = 0,
        Third = 2,
    }

    [Fact]
    public void EnumCheck_CoversTheWholeEnum()
    {
        ModelConversions.EnumCheck<Severity>("severity").ShouldBe("severity BETWEEN 0 AND 3");
        ModelConversions.EnumCheck<ErrorCategory>("error_category").ShouldBe("error_category BETWEEN 0 AND 10");
        ModelConversions.EnumCheck<IncidentStatus>("status").ShouldBe("status BETWEEN 0 AND 3");
    }

    [Fact]
    public void EnumCheck_EnumWithAGap_Throws() =>
        Should.Throw<InvalidOperationException>(() => ModelConversions.EnumCheck<Gapped>("value"))
            .Message.ShouldContain("contiguous");

    [Fact]
    public void ValueObjects_RoundTripThroughTheirConverters()
    {
        RoundTrip(ModelConversions.ClientEventId, ClientEventId.Create("evt-1").Value, "evt-1");
        RoundTrip(ModelConversions.CorrelationId, CorrelationId.Create("c-1").Value, "c-1");
        RoundTrip(ModelConversions.EnvironmentName, EnvironmentName.Create("Production").Value, "production");
        RoundTrip(ModelConversions.EnvironmentName, EnvironmentName.None, string.Empty);
        RoundTrip(ModelConversions.Endpoint, Endpoint.Create("get /api/orders/42").Value, "GET /api/orders/{id}");

        var fingerprint = Fingerprint.Compute("type", "location", "endpoint");
        RoundTrip(ModelConversions.Fingerprint, fingerprint, fingerprint.Value);
    }

    [Fact]
    public void Attributes_RoundTripThroughJson_WithOrdinalKeys()
    {
        var attributes = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Region"] = "eu-1",
            ["region"] = "other",
            ["quote"] = "say \"hi\" \U0001F680",
        };

        var stored = ModelConversions.SerializeAttributes(attributes);
        var restored = ModelConversions.DeserializeAttributes(stored);

        restored.Count.ShouldBe(3);
        restored["Region"].ShouldBe("eu-1");
        restored["region"].ShouldBe("other");
        restored["quote"].ShouldBe("say \"hi\" \U0001F680");
        restored.ContainsKey("REGION").ShouldBeFalse();
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    public void Attributes_EmptyOrNullJson_IsAnEmptyDictionary(string stored) =>
        ModelConversions.DeserializeAttributes(stored).ShouldBeEmpty();

    [Fact]
    public void AttributesComparer_ComparesContentNotOrder_AndSnapshotsACopy()
    {
        var comparer = ModelConversions.AttributesComparer;
        IReadOnlyDictionary<string, string> first = new Dictionary<string, string> { ["a"] = "1", ["b"] = "2" };
        IReadOnlyDictionary<string, string> sameReversed = new Dictionary<string, string> { ["b"] = "2", ["a"] = "1" };
        IReadOnlyDictionary<string, string> otherValue = new Dictionary<string, string> { ["a"] = "1", ["b"] = "3" };
        IReadOnlyDictionary<string, string> fewer = new Dictionary<string, string> { ["a"] = "1" };

        comparer.Equals(first, first).ShouldBeTrue();
        comparer.Equals(first, sameReversed).ShouldBeTrue();
        comparer.GetHashCode(first).ShouldBe(comparer.GetHashCode(sameReversed));
        comparer.Equals(first, otherValue).ShouldBeFalse();
        comparer.Equals(first, fewer).ShouldBeFalse();
        comparer.Equals(first, null).ShouldBeFalse();

        var snapshot = comparer.Snapshot(first);
        snapshot.ShouldNotBeSameAs(first);
        comparer.Equals(snapshot, first).ShouldBeTrue();
    }

    private static void RoundTrip<TModel>(ValueConverter<TModel, string> converter, TModel value, string expectedStored)
    {
        var stored = converter.ConvertToProvider(value).ShouldBeOfType<string>();
        stored.ShouldBe(expectedStored);
        converter.ConvertFromProvider(stored).ShouldBe(value);
    }
}
