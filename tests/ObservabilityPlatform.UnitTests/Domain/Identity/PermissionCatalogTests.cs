using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.Testing;

namespace ObservabilityPlatform.UnitTests.Domain.Identity;

public sealed class PermissionCatalogTests
{
    private static readonly Role[] RoleColumns = [Role.Operator, Role.Auditor, Role.Administrator, Role.SuperAdministrator];

    public static TheoryData<Role> Roles => [.. Enum.GetValues<Role>()];

    [Fact]
    public void Roles_HaveStableNumbers() =>
        Enum.GetValues<Role>().Select(role => (int)role).ShouldBe([0, 1, 2, 3]);

    [Fact]
    public void Permissions_AreUniqueAndDotted()
    {
        PlatformPermissions.All.ShouldBeUnique();
        PlatformPermissions.All.ShouldAllBe(permission => permission.Contains('.') && !permission.Any(char.IsUpper));
    }

    /// <summary>The catalog must be exactly the table in ARCHITECTURE section 9.2 (✓ = granted, 🔐 = MFA).</summary>
    [Fact]
    public void Catalog_MatchesTheArchitectureTable()
    {
        var rows = ReadCatalogTable();

        rows.Select(row => row.Permission).ShouldBe(PlatformPermissions.All);
        foreach (var row in rows)
        {
            for (var column = 0; column < RoleColumns.Length; column++)
            {
                PermissionCatalog.For(RoleColumns[column]).Contains(row.Permission)
                    .ShouldBe(row.Granted[column], $"{RoleColumns[column]} / {row.Permission}");
            }

            PermissionCatalog.SourcePermissions.Contains(row.Permission).ShouldBe(row.Granted[^1], $"Source / {row.Permission}");
            PermissionCatalog.RequiresMfa(row.Permission).ShouldBe(row.NeedsMfa, $"MFA / {row.Permission}");
        }
    }

    [Fact]
    public void Ingestion_BelongsToSourcesOnly()
    {
        PermissionCatalog.SourcePermissions.ShouldBe([PlatformPermissions.EventsIngest]);
        foreach (var role in Enum.GetValues<Role>())
        {
            PermissionCatalog.For(role).ShouldNotContain(PlatformPermissions.EventsIngest);
        }
    }

    [Fact]
    public void Auditor_CannotChangeAnything_NorSeeExceptionDetails_WhileP002IsOpen()
    {
        var auditor = PermissionCatalog.For(Role.Auditor);

        auditor.ShouldNotContain(PlatformPermissions.IncidentsChangeStatus);
        auditor.ShouldNotContain(PlatformPermissions.EventsReadExceptionDetails);
        auditor.ShouldAllBe(permission => permission.EndsWith(".read", StringComparison.Ordinal) || permission == PlatformPermissions.IncidentsReadHistory);
    }

    [Fact]
    public void Administrator_DoesNotSeeOperationalData()
    {
        var administrator = PermissionCatalog.For(Role.Administrator);

        administrator.ShouldNotContain(PlatformPermissions.EventsRead);
        administrator.ShouldNotContain(PlatformPermissions.IncidentsRead);
        administrator.ShouldNotContain(PlatformPermissions.UsersManagePrivileged);
    }

    [Fact]
    public void SuperAdministrator_HasEveryPersonPermission() =>
        PermissionCatalog.For(Role.SuperAdministrator).ShouldBe(
            PlatformPermissions.All.Where(permission => permission != PlatformPermissions.EventsIngest), ignoreOrder: true);

    [Fact]
    public void Roles_AreAdditive()
    {
        var combined = PermissionCatalog.For([Role.Operator, Role.Administrator]);

        combined.ShouldBe(PermissionCatalog.For(Role.Operator).Union(PermissionCatalog.For(Role.Administrator)), ignoreOrder: true);
        PermissionCatalog.For(Array.Empty<Role>()).ShouldBeEmpty();
        Should.Throw<ArgumentNullException>(() => PermissionCatalog.For((IEnumerable<Role>)null!));
    }

    [Fact]
    public void UndefinedRole_HasNoPermissions() =>
        PermissionCatalog.For((Role)42).ShouldBeEmpty();

    [Theory]
    [MemberData(nameof(Roles))]
    public void EveryRole_GrantsOnlyKnownPermissions(Role role) =>
        PermissionCatalog.For(role).ShouldAllBe(permission => PlatformPermissions.All.Contains(permission));

    private static List<CatalogRow> ReadCatalogTable()
    {
        var architecture = File.ReadAllText(RepositoryRoot.Combine("docs", "ARCHITECTURE.md"));
        var start = architecture.IndexOf("### 9.2 Permission catalog", StringComparison.Ordinal);
        var end = architecture.IndexOf("### 9.3", start, StringComparison.Ordinal);
        start.ShouldBeGreaterThanOrEqualTo(0);
        end.ShouldBeGreaterThan(start);

        return architecture[start..end]
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.StartsWith("| `", StringComparison.Ordinal))
            .Select(line =>
            {
                var cells = line.Split('|')[1..^1].Select(cell => cell.Trim()).ToArray();
                var permission = cells[0].Split('`')[1];
                return new CatalogRow(permission, cells[0].Contains("🔐", StringComparison.Ordinal), [.. cells[1..].Select(cell => cell == "✓")]);
            })
            .ToList();
    }

    private sealed record CatalogRow(string Permission, bool NeedsMfa, bool[] Granted);
}
