using ObservabilityPlatform.Contracts.Errors;
using ObservabilityPlatform.Domain.Common;

namespace ObservabilityPlatform.UnitTests.Domain.Common;

public sealed class DomainErrorTests
{
    public static TheoryData<string> DomainCodes => [.. DomainErrorCodes.All];

    [Theory]
    [MemberData(nameof(DomainCodes))]
    public void EveryDomainCode_IsAnApiProblemCode(string code) =>
        typeof(ProblemCodes).GetFields()
            .Where(field => field.IsLiteral)
            .Select(field => (string?)field.GetRawConstantValue())
            .ShouldContain(code);

    [Fact]
    public void DomainCodes_AreUnique() => DomainErrorCodes.All.ShouldBeUnique();

    [Fact]
    public void Validation_WithMessage_HasCodeAndTarget()
    {
        var error = DomainError.Validation("bad", "name");

        error.Code.ShouldBe(DomainErrorCodes.ValidationFailed);
        error.Message.ShouldBe("bad");
        error.Target.ShouldBe("name");
        error.Details.ShouldBeEmpty();
        error.Flatten().ShouldBe([error]);
    }

    [Fact]
    public void Validation_WithOneError_ReturnsThatError()
    {
        var only = DomainError.Validation("bad", "name");

        DomainError.Validation([only]).ShouldBeSameAs(only);
    }

    [Fact]
    public void Validation_WithSeveralErrors_WrapsThem()
    {
        DomainError[] errors = [DomainError.Validation("bad name", "name"), DomainError.Validation("bad label", "label")];

        var error = DomainError.Validation(errors);

        error.Code.ShouldBe(DomainErrorCodes.ValidationFailed);
        error.Message.ShouldBe(DomainError.SeveralInvalidValuesMessage);
        error.Target.ShouldBeNull();
        error.Details.ShouldBe(errors);
        error.Flatten().ShouldBe(errors);
    }

    [Fact]
    public void Validation_WithNoErrors_Throws()
    {
        Should.Throw<ArgumentException>(() => DomainError.Validation(Array.Empty<DomainError>()));
        Should.Throw<ArgumentNullException>(() => DomainError.Validation((IReadOnlyList<DomainError>)null!));
    }

    [Fact]
    public void Conflict_And_NotFound_HaveTheirCodes()
    {
        DomainError.Conflict("taken").Code.ShouldBe(DomainErrorCodes.Conflict);
        DomainError.NotFound("missing").Code.ShouldBe(DomainErrorCodes.NotFound);
    }
}
