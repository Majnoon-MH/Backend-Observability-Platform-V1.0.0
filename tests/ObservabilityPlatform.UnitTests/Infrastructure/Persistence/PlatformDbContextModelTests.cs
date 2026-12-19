using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using ObservabilityPlatform.Infrastructure.Persistence;

namespace ObservabilityPlatform.UnitTests.Infrastructure.Persistence;

/// <summary>The EF Core model without a database: in step with its migrations, and named by the conventions.</summary>
public sealed class PlatformDbContextModelTests
{
    private const string SnakeCase = "^[a-z_][a-z0-9_]*$";

    [Fact]
    public void Model_HasNoChangesMissingFromTheMigrations()
    {
        using var context = CreateContext();

        // If this fails, add a migration (docs/CONVENTIONS.md): the model changed after the last snapshot.
        context.Database.HasPendingModelChanges().ShouldBeFalse();
    }

    [Fact]
    public void EveryDatabaseName_IsSnakeCase_WithThePrefixOfItsKind()
    {
        using var context = CreateContext();
        var model = context.GetService<IDesignTimeModel>().Model;

        model.GetEntityTypes().ShouldNotBeEmpty();
        foreach (var entityType in model.GetEntityTypes())
        {
            var table = entityType.GetTableName().ShouldNotBeNull();
            table.ShouldMatch(SnakeCase);
            var storeObject = StoreObjectIdentifier.Table(table, entityType.GetSchema());

            foreach (var property in entityType.GetFlattenedProperties())
            {
                property.GetColumnName(storeObject).ShouldNotBeNull().ShouldMatch(SnakeCase);
            }

            foreach (var key in entityType.GetKeys())
            {
                key.GetName().ShouldBe(key.IsPrimaryKey() ? $"pk_{table}" : $"ak_{table}_{string.Join('_', key.Properties.Select(p => p.GetColumnName(storeObject)))}");
            }

            foreach (var foreignKey in entityType.GetForeignKeys())
            {
                foreignKey.GetConstraintName().ShouldBe(
                    $"fk_{table}_{foreignKey.PrincipalEntityType.GetTableName()}_{string.Join('_', foreignKey.Properties.Select(p => p.GetColumnName(storeObject)))}");
            }

            foreach (var index in entityType.GetIndexes())
            {
                index.GetDatabaseName().ShouldBe(
                    $"{(index.IsUnique ? "ux" : "ix")}_{table}_{string.Join('_', index.Properties.Select(p => p.GetColumnName(storeObject)))}");
            }

            foreach (var check in entityType.GetCheckConstraints())
            {
                check.Name.ShouldNotBeNull().ShouldStartWith($"ck_{table}_", Case.Sensitive);
                check.Name.ShouldMatch(SnakeCase);
            }
        }
    }

    [Theory]
    [InlineData("Id", "id")]
    [InlineData("OccurredAt", "occurred_at")]
    [InlineData("HTTPStatus", "http_status")]
    [InlineData("Ipv6Address", "ipv6_address")]
    [InlineData("Sha256Hash", "sha256_hash")]
    [InlineData("Already_Snake", "already_snake")]
    [InlineData("_secretHash", "_secret_hash")]
    [InlineData("ABC", "abc")]
    [InlineData("", "")]
    public void ToSnakeCase_SplitsWordsAndAcronyms(string name, string expected) =>
        SnakeCaseNamingConvention.ToSnakeCase(name).ShouldBe(expected);

    [Fact]
    public void ToSnakeCase_Null_Throws() =>
        Should.Throw<ArgumentNullException>(() => SnakeCaseNamingConvention.ToSnakeCase(null!));

    private static PlatformDbContext CreateContext() => PlatformDbContextFactory.Create("Host=localhost;Database=model_only");
}
