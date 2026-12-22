using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using ObservabilityPlatform.Application.Identity;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.Domain.Common;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.Infrastructure.Audit;
using ObservabilityPlatform.Infrastructure.Identity;
using ObservabilityPlatform.Infrastructure.Persistence;
using ObservabilityPlatform.IntegrationTests.Persistence.Support;
using ObservabilityPlatform.Testing.Builders;
using ObservabilityPlatform.Testing.Database;

namespace ObservabilityPlatform.IntegrationTests.Identity;

/// <summary>
/// The user repository and the unit of work against PostgreSQL: owned roles and grants load with the user, the
/// super-administrator lookup ignores disabled people, and two first sign-ins of the same person at once store one user.
/// </summary>
public sealed class PlatformUserStoreTests(PostgresServerFixture server)
{
    private const string Issuer = "https://idp.test/realms/observability";

    [Fact]
    public async Task FindByIdentity_LoadsTheUserWithRolesAndSourceGrants_ByIssuerAndSubject()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await server.CreateDatabaseAsync(cancellationToken);
        var source = await Seed.SourceAsync(database, cancellationToken);
        var user = TestData.User("person-1", issuer: Issuer);
        user.SetRoles([Role.Operator, Role.Auditor]).IsSuccess.ShouldBeTrue();
        user.SetSourceScope(allSources: false, [source.Id]).IsSuccess.ShouldBeTrue();
        await Seed.SaveAsync(database, user, cancellationToken);

        await using var context = database.CreateApplicationDbContext();
        var repository = new PlatformUserRepository(context);
        var found = (await repository.FindByIdentityAsync(Issuer, "person-1", cancellationToken))!;

        found.Id.ShouldBe(user.Id);
        found.Roles.ShouldBe([Role.Operator, Role.Auditor], ignoreOrder: true);
        found.ExplicitSourceIds.ShouldBe([source.Id]);
        (await repository.FindByIdentityAsync(Issuer, "person-2", cancellationToken)).ShouldBeNull();
        (await repository.FindByIdentityAsync("https://other-idp.test", "person-1", cancellationToken)).ShouldBeNull();
    }

    [Fact]
    public async Task AnyActiveSuperAdministrator_IgnoresDisabledOnes_AndOtherRoles()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await server.CreateDatabaseAsync(cancellationToken);

        (await AnyActiveSuperAdministratorAsync(database)).ShouldBeFalse();

        var disabled = WithRole(Role.SuperAdministrator);
        disabled.Disable(TestData.Operator.UserId, TestData.Now).IsSuccess.ShouldBeTrue();
        await Seed.SaveAsync(database, disabled, cancellationToken);
        await Seed.SaveAsync(database, WithRole(Role.Administrator), cancellationToken);
        (await AnyActiveSuperAdministratorAsync(database)).ShouldBeFalse();

        await Seed.SaveAsync(database, WithRole(Role.SuperAdministrator), cancellationToken);
        (await AnyActiveSuperAdministratorAsync(database)).ShouldBeTrue();
    }

    [Fact]
    public async Task TwoFirstSignInsAtOnce_StoreOnePerson_AndBothGetThatRecord()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await server.CreateDatabaseAsync(cancellationToken);
        var identity = new SignInIdentity(Issuer, "racer-1", "racer@example.com", "Rae Racer", MfaAuthenticated: false);
        await using var winnerContext = database.CreateApplicationDbContext();
        await using var loserContext = database.CreateApplicationDbContext();
        SignedInUser? winner = null;

        // The loser looks the person up, finds nobody, and only then lets the winner sign in and store them; the
        // loser's own insert then hits the unique (issuer, subject) key.
        var loserUsers = new InterleavingUsers(
            new PlatformUserRepository(loserContext),
            async () => winner = (await Handler(winnerContext, new PlatformUserRepository(winnerContext)).HandleAsync(identity, cancellationToken)).Value);
        var loser = await Handler(loserContext, loserUsers).HandleAsync(identity, cancellationToken);

        loser.IsSuccess.ShouldBeTrue();
        winner.ShouldNotBeNull();
        loser.Value.Id.ShouldBe(winner.Id);
        await using var reader = database.CreateApplicationDbContext();
        (await reader.PlatformUsers.CountAsync(cancellationToken)).ShouldBe(1);
        var provisioned = await reader.AuditLog.Where(entry => entry.Action == AuditActions.UserProvisioned).ToListAsync(cancellationToken);
        provisioned.ShouldHaveSingleItem().TargetId.ShouldBe(winner.Id.ToString());
    }

    [Fact]
    public async Task UnitOfWork_TurnsUniqueKeysIntoConflicts_NamingTheSourceName()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await server.CreateDatabaseAsync(cancellationToken);
        var name = Seed.Unique("Orders");
        await Seed.SaveAsync(database, TestData.Source(name), cancellationToken);
        await Seed.SaveAsync(database, TestData.User("person-1", issuer: Issuer), cancellationToken);

        await using var context = database.CreateApplicationDbContext();
        var unitOfWork = new UnitOfWork(context);
        context.Sources.Add(TestData.Source(name.ToUpperInvariant()));
        var sameName = await unitOfWork.SaveChangesAsync(cancellationToken);
        unitOfWork.DiscardChanges();
        context.PlatformUsers.Add(TestData.User("person-1", issuer: Issuer));
        var samePerson = await unitOfWork.SaveChangesAsync(cancellationToken);

        sameName.Error!.Code.ShouldBe(DomainErrorCodes.Conflict);
        sameName.Error.Message.ShouldBe("A source with this name already exists.");
        samePerson.Error!.Code.ShouldBe(DomainErrorCodes.Conflict);
        samePerson.Error.Message.ShouldBe("This item already exists.");
    }

    [Fact]
    public async Task UnitOfWork_TurnsAStaleWriteIntoAConcurrencyConflict_AndDiscardDropsPendingChanges()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await server.CreateDatabaseAsync(cancellationToken);
        var source = await Seed.SourceAsync(database, cancellationToken);
        await using var context = database.CreateApplicationDbContext();
        var unitOfWork = new UnitOfWork(context);
        var tracked = await context.Sources.SingleAsync(candidate => candidate.Id == source.Id, cancellationToken);

        // Someone else removes the row (only the owner can) before this context writes its change.
        await Sql.ExecuteAsync(database.OwnerConnectionString, $"DELETE FROM sources WHERE id = '{source.Id}'", cancellationToken);
        tracked.Disable(TestData.Operator.UserId, TestData.Now).IsSuccess.ShouldBeTrue();
        var stale = await unitOfWork.SaveChangesAsync(cancellationToken);

        stale.Error!.Code.ShouldBe(DomainErrorCodes.ConcurrencyConflict);
        unitOfWork.DiscardChanges();
        context.ChangeTracker.Entries().ShouldBeEmpty();
        (await unitOfWork.SaveChangesAsync(cancellationToken)).IsSuccess.ShouldBeTrue();
    }

    private static PlatformUser WithRole(Role role)
    {
        var user = Seed.User();
        user.SetRoles([role]).IsSuccess.ShouldBeTrue();
        return user;
    }

    private static async Task<bool> AnyActiveSuperAdministratorAsync(TestDatabase database)
    {
        await using var context = database.CreateApplicationDbContext();
        return await new PlatformUserRepository(context).AnyActiveSuperAdministratorAsync(TestContext.Current.CancellationToken);
    }

    private static SignInHandler Handler(PlatformDbContext context, IPlatformUserRepository users)
    {
        var clock = new FakeTimeProvider(TestData.Now);
        return new SignInHandler(users, new UnitOfWork(context), new AuditTrail(context, NoRequestContext.Instance, clock), new BootstrapOptions(), clock);
    }

    /// <summary>Runs <paramref name="interleave"/> once, after the first lookup has read the database.</summary>
    private sealed class InterleavingUsers(IPlatformUserRepository inner, Func<Task> interleave) : IPlatformUserRepository
    {
        private Func<Task>? _pending = interleave;

        public async Task<PlatformUser?> FindByIdentityAsync(string issuer, string subject, CancellationToken cancellationToken)
        {
            var found = await inner.FindByIdentityAsync(issuer, subject, cancellationToken);
            if (_pending is { } pending)
            {
                _pending = null;
                await pending();
            }

            return found;
        }

        public Task<bool> AnyActiveSuperAdministratorAsync(CancellationToken cancellationToken) =>
            inner.AnyActiveSuperAdministratorAsync(cancellationToken);

        public Task<PlatformUser?> FindByIdAsync(Guid id, CancellationToken cancellationToken) => inner.FindByIdAsync(id, cancellationToken);

        public Task<int> LockAndCountOtherActiveSuperAdministratorsAsync(Guid exceptUserId, CancellationToken cancellationToken) =>
            inner.LockAndCountOtherActiveSuperAdministratorsAsync(exceptUserId, cancellationToken);

        public void Add(PlatformUser user) => inner.Add(user);
    }
}
