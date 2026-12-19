using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Mvc;
using ObservabilityPlatform.Application.Identity;
using ObservabilityPlatform.Contracts.Errors;
using ObservabilityPlatform.Domain.Audit;
using ObservabilityPlatform.Domain.Identity;

namespace ObservabilityPlatform.Api.Security;

/// <summary>Policy names. Every endpoint names exactly one; the fallback refuses endpoints that name none.</summary>
public static class PlatformPolicies
{
    /// <summary>Any signed-in person whose account is active (for <c>GET /me</c>).</summary>
    public const string SignedIn = "signed-in";

    /// <summary>A reporting application with a valid API key.</summary>
    public const string SourceApiKey = "source-api-key";

    public const string PermissionPrefix = "permission:";

    public static string ForPermission(string permission) => PermissionPrefix + permission;
}

/// <summary>Access for a person: an active account, plus <see cref="Permission"/> (and MFA when the catalog says so) when set.</summary>
public sealed class PlatformAccessRequirement(string? permission) : IAuthorizationRequirement
{
    public string? Permission { get; } = permission;
}

/// <summary>Decides a person's access; the failure reason is the problem code the caller gets.</summary>
public sealed class PlatformAccessHandler(CurrentUser currentUser) : AuthorizationHandler<PlatformAccessRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PlatformAccessRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(requirement);
        if (context.User.Identity?.IsAuthenticated == true && currentUser.User is { } user)
        {
            var refusal = Evaluate(user, requirement.Permission);
            if (refusal is null)
            {
                context.Succeed(requirement);
            }
            else
            {
                context.Fail(new AuthorizationFailureReason(this, refusal));
            }
        }

        return Task.CompletedTask;
    }

    /// <summary>Null when allowed; otherwise <c>account-disabled</c>, <c>forbidden</c> or <c>mfa-required</c>, checked in that order.</summary>
    public static string? Evaluate(SignedInUser user, string? permission)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (!user.IsActive)
        {
            return ProblemCodes.AccountDisabled;
        }

        if (permission is null)
        {
            return null;
        }

        if (!user.HasPermission(permission))
        {
            return ProblemCodes.Forbidden;
        }

        return PermissionCatalog.RequiresMfa(permission) && !user.MfaAuthenticated ? ProblemCodes.MfaRequired : null;
    }
}

/// <summary>
/// The fallback policy's requirement: a route endpoint that declares no policy is refused (deny by default). A request
/// that matched no route is let through, so it still gets its <c>404</c> or <c>405</c> instead of a <c>401</c>.
/// </summary>
public sealed class DeclaredPolicyRequirement : AuthorizationHandler<DeclaredPolicyRequirement>, IAuthorizationRequirement
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, DeclaredPolicyRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);
        var endpoint = context.Resource switch
        {
            HttpContext httpContext => httpContext.GetEndpoint(),
            Endpoint candidate => candidate,
            _ => null,
        };
        if (endpoint is not RouteEndpoint)
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}

/// <summary>
/// Answers refusals in the platform's error format: <c>403</c> with <c>forbidden</c>, <c>mfa-required</c> or
/// <c>account-disabled</c>, recorded as a security event. Challenges keep the default path (<c>401</c>, then the
/// status-code page writes the problem).
/// </summary>
public sealed class PlatformAuthorizationResultHandler(IProblemDetailsService problemDetails, SecurityEventRecorder securityEvents)
    : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    public async Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(authorizeResult);
        if (!authorizeResult.Forbidden)
        {
            await _default.HandleAsync(next, context, policy, authorizeResult);
            return;
        }

        var code = authorizeResult.AuthorizationFailure?.FailureReasons
            .Where(reason => reason.Handler is PlatformAccessHandler)
            .Select(reason => reason.Message)
            .FirstOrDefault() ?? ProblemCodes.Forbidden;
        var permission = policy.Requirements.OfType<PlatformAccessRequirement>().Select(requirement => requirement.Permission).FirstOrDefault();
        RecordRefusal(context, code, permission);

        var (title, detail) = Describe(code);
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await problemDetails.WriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status403Forbidden,
                Title = title,
                Detail = detail,
                Extensions = { ["code"] = code },
            },
        });
    }

    public static (string Title, string Detail) Describe(string code) => code switch
    {
        ProblemCodes.MfaRequired => (
            "Multi-factor sign-in required",
            "This action needs a sign-in with a second factor. Sign in again with your second factor, then retry."),
        ProblemCodes.AccountDisabled => (
            "Account disabled",
            "Your access to the platform has been disabled. Contact an administrator."),
        _ => ("Forbidden", "You don't have permission for this action."),
    };

    private void RecordRefusal(HttpContext context, string code, string? permission)
    {
        var user = context.RequestServices.GetService<CurrentUser>()?.User;
        var actor = user is null ? AuditActor.Anonymous : AuditActor.ForUser(user.Reference);
        var endpoint = DescribeEndpoint(context);
        switch (code)
        {
            case ProblemCodes.MfaRequired:
                securityEvents.MfaRequired(actor, endpoint, $"{permission} needs a multi-factor sign-in");
                break;
            case ProblemCodes.AccountDisabled:
                securityEvents.AccessDenied(actor, endpoint, "account disabled");
                break;
            default:
                securityEvents.AccessDenied(actor, endpoint, permission is null ? "endpoint without access policy" : $"missing permission {permission}");
                break;
        }
    }

    /// <summary>The method and route template, so records group by endpoint rather than by ID.</summary>
    public static string DescribeEndpoint(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        // A group's root route keeps a trailing slash in its template ("/api/v1/admin/sources/"): drop it.
        var route = context.GetEndpoint() is RouteEndpoint routeEndpoint ? routeEndpoint.RoutePattern.RawText?.TrimEnd('/') : null;
        return $"{context.Request.Method} {(string.IsNullOrEmpty(route) ? "(no route)" : route)}";
    }
}
