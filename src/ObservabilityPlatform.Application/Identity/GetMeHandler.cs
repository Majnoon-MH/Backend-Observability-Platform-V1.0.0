using ObservabilityPlatform.Contracts.Identity;
using ObservabilityPlatform.Domain.Identity;

namespace ObservabilityPlatform.Application.Identity;

/// <summary><c>GET /api/v1/me</c>: the signed-in person's profile, roles, effective permissions and source scope.</summary>
public static class GetMeHandler
{
    public static MeResponse Handle(SignedInUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return new MeResponse(
            user.Id,
            user.DisplayName,
            user.Email,
            [.. user.Roles.Order().Select(role => role.ToString())],
            [.. PlatformPermissions.All.Where(user.HasPermission)],
            new SourceScopeResponse(user.AllSources, [.. user.SourceIds.Order()]),
            user.MfaAuthenticated);
    }
}
