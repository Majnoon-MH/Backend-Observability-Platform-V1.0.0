using Microsoft.EntityFrameworkCore;
using ObservabilityPlatform.Infrastructure.Persistence;

namespace ObservabilityPlatform.UnitTests.Infrastructure.Persistence;

public sealed class PlatformDbContextDesignTimeFactoryTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Create_WithoutConnectionString_UsesThePlaceholder(string? connectionString)
    {
        using var context = PlatformDbContextDesignTimeFactory.Create(connectionString);

        context.Database.GetConnectionString().ShouldBe(PlatformDbContextDesignTimeFactory.PlaceholderConnection);
    }

    [Fact]
    public void Create_WithConnectionString_UsesIt()
    {
        using var context = PlatformDbContextDesignTimeFactory.Create("Host=db;Database=x");

        context.Database.GetConnectionString().ShouldBe("Host=db;Database=x");
    }

    [Fact]
    public void CreateDbContext_UsesTheEnvironmentVariableWhenSet()
    {
        var fromEnvironment = Environment.GetEnvironmentVariable(PlatformDbContextDesignTimeFactory.ConnectionVariable);

        using var context = new PlatformDbContextDesignTimeFactory().CreateDbContext([]);

        context.Database.GetConnectionString().ShouldBe(
            string.IsNullOrWhiteSpace(fromEnvironment) ? PlatformDbContextDesignTimeFactory.PlaceholderConnection : fromEnvironment);
    }
}
