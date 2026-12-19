using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Infrastructure.Audit;
using ObservabilityPlatform.Infrastructure.Persistence;

namespace ObservabilityPlatform.UnitTests.Infrastructure.Persistence;

public sealed class StorageErrorsTests
{
    [Theory]
    [InlineData("ux_sources_name_key", "A source with this name already exists.")]
    [InlineData("ux_platform_users_issuer_subject", "This item already exists.")]
    [InlineData(null, "This item already exists.")]
    public void UniqueViolations_AreConflicts_WithAMessageAPersonCanActOn(string? constraint, string message)
    {
        var error = StorageErrors.ForUniqueViolation(constraint);

        error.Code.ShouldBe(DomainErrorCodes.Conflict);
        error.Message.ShouldBe(message);
    }

    [Fact]
    public void AStaleWrite_IsAConcurrencyConflict() =>
        StorageErrors.ConcurrencyConflict.Code.ShouldBe(DomainErrorCodes.ConcurrencyConflict);

    [Fact]
    public void OutsideARequest_ThereIsNoCorrelationIdOrAddress()
    {
        NoRequestContext.Instance.CorrelationId.ShouldBeNull();
        NoRequestContext.Instance.ClientIp.ShouldBeNull();
    }
}
