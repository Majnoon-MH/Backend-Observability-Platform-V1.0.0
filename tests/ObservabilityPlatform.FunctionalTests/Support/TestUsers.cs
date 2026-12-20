using Microsoft.EntityFrameworkCore;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.Testing.Identity;

namespace ObservabilityPlatform.FunctionalTests.Support;

/// <summary>Arranges people directly in the database, for states the API can't create yet (user administration is Step 8).</summary>
public static class TestUsers
{
    public const string MePath = "/api/v1/me";

    /// <summary>Signs <paramref name="persona"/> in once (provisioning them), then disables their account. Idempotent.</summary>
    public static async Task DisableAsync(ApiFixture api, TestPersona persona)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(persona);
        var cancellationToken = TestContext.Current.CancellationToken;
        using (var client = api.CreateClientFor(persona))
        {
            using var signIn = await client.GetAsync(MePath, cancellationToken);
        }

        await using var context = api.Database.CreateApplicationDbContext();
        var user = await context.PlatformUsers.SingleAsync(
            candidate => candidate.Issuer == TestTokenIssuer.Issuer && candidate.Subject == persona.Subject, cancellationToken);
        if (user.Status == UserStatus.Active)
        {
            user.Disable(Guid.CreateVersion7(), DateTimeOffset.UtcNow).IsSuccess.ShouldBeTrue();
            await context.SaveChangesAsync(cancellationToken);
        }
    }

    /// <summary>
    /// Signs <paramref name="persona"/> in once (provisioning them), then gives them <paramref name="roles"/> and an explicit
    /// list of sources, as user administration will (Step 8).
    /// </summary>
    public static async Task GrantAsync(ApiFixture api, TestPersona persona, IReadOnlyCollection<Role> roles, IReadOnlyCollection<Guid> sourceIds)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(persona);
        var cancellationToken = TestContext.Current.CancellationToken;
        await IdOfAsync(api, persona);

        await using var context = api.Database.CreateApplicationDbContext();
        var user = await context.PlatformUsers.SingleAsync(
            candidate => candidate.Issuer == TestTokenIssuer.Issuer && candidate.Subject == persona.Subject, cancellationToken);
        user.SetRoles(roles).IsSuccess.ShouldBeTrue();
        user.SetSourceScope(allSources: false, sourceIds).IsSuccess.ShouldBeTrue();
        await context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>The platform user ID of <paramref name="persona"/>, signing them in first if needed.</summary>
    public static async Task<Guid> IdOfAsync(ApiFixture api, TestPersona persona)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(persona);
        using var client = api.CreateClientFor(persona);
        using var response = await client.GetAsync(MePath, TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        return (await response.ReadJsonAsync<Contracts.Identity.MeResponse>()).Id;
    }
}
