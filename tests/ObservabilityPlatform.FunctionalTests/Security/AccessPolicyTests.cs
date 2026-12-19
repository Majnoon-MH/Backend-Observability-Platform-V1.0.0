using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using ObservabilityPlatform.Api.Security;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.FunctionalTests.Support;
using ObservabilityPlatform.Testing.Identity;

namespace ObservabilityPlatform.FunctionalTests.Security;

/// <summary>"No unprotected endpoint" (TESTING.md section 5) and deny-by-default for endpoints without a policy.</summary>
public sealed class AccessPolicyTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    private static readonly string[] PublicRoutePrefixes = ["/health/", "/openapi/", "/scalar"];

    [Fact]
    public void EveryEndpoint_NamesOneKnownPolicy_OrIsAnAllowlistedPublicEndpoint()
    {
        var endpoints = ApplicationEndpoints();

        endpoints.Count.ShouldBeGreaterThan(PublicRoutePrefixes.Length);
        foreach (var endpoint in endpoints)
        {
            var route = endpoint.RoutePattern.RawText!;
            var policies = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(data => data.Policy).ToList();
            if (endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            {
                PublicRoutePrefixes.ShouldContain(prefix => route.StartsWith(prefix, StringComparison.Ordinal), $"{route} allows anonymous callers.");
                policies.ShouldBeEmpty();
                continue;
            }

            policies.Count.ShouldBe(1, $"{route} must name exactly one policy.");
            IsKnownPolicy(policies[0]).ShouldBeTrue($"{route} names the unknown policy '{policies[0]}'.");
        }
    }

    [Fact]
    public void EveryProtectedEndpoint_IsInTheAuthorizationMatrix_WithTheSamePolicy()
    {
        var mapped = ApplicationEndpoints()
            .Where(endpoint => endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null)
            .Select(endpoint => $"{endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Single()} " +
                                $"{RouteOf(endpoint)} -> {endpoint.Metadata.GetMetadata<IAuthorizeData>()!.Policy}")
            .Order(StringComparer.Ordinal);
        var matrix = AuthorizationMatrixTests.Endpoints
            .Select(endpoint => $"{endpoint} -> {endpoint.Policy}")
            .Order(StringComparer.Ordinal);

        mapped.ShouldBe(matrix);
    }

    [Fact]
    public async Task AnEndpointWithoutPolicy_IsRefused_ToAnonymousAndSignedInCallers()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var anonymous = api.CreateClient();
        using var superAdministrator = api.CreateClientFor(TestPersonas.SuperAdministrator, mfa: true);

        using var anonymousResponse = await anonymous.GetAsync(FunctionalApiFactory.UndeclaredPolicyPath, cancellationToken);
        using var signedInResponse = await superAdministrator.GetAsync(FunctionalApiFactory.UndeclaredPolicyPath, cancellationToken);

        await anonymousResponse.ShouldBeProblemAsync(401, "unauthorized");
        await signedInResponse.ShouldBeProblemAsync(403, "forbidden");
    }

    [Fact]
    public async Task UnknownRoutesAndMethods_KeepTheir404And405_WithOrWithoutCredentials()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var anonymous = api.CreateClient();
        using var operatorClient = api.CreateClientFor(TestPersonas.Operator);

        using var unknownAnonymous = await anonymous.GetAsync("/api/v1/does-not-exist", cancellationToken);
        using var unknownSignedIn = await operatorClient.GetAsync("/api/v1/does-not-exist", cancellationToken);
        using var wrongMethod = await anonymous.DeleteAsync(TestUsers.MePath, cancellationToken);

        await unknownAnonymous.ShouldBeProblemAsync(404, "not-found");
        await unknownSignedIn.ShouldBeProblemAsync(404, "not-found");
        await wrongMethod.ShouldBeProblemAsync(405, "method-not-allowed");
    }

    [Fact]
    public async Task HealthEndpoints_StayPublic()
    {
        using var client = api.CreateClient();

        using var live = await client.GetAsync("/health/live", TestContext.Current.CancellationToken);

        live.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    // A group's root route ("/admin/sources" + "") keeps a trailing slash in its template; requests match either way.
    private static string RouteOf(RouteEndpoint endpoint) => endpoint.RoutePattern.RawText!.TrimEnd('/');

    private static bool IsKnownPolicy(string? policy) =>
        policy is PlatformPolicies.SignedIn or PlatformPolicies.SourceApiKey
        || (policy is not null
            && policy.StartsWith(PlatformPolicies.PermissionPrefix, StringComparison.Ordinal)
            && PlatformPermissions.All.Contains(policy[PlatformPolicies.PermissionPrefix.Length..]));

    private List<RouteEndpoint> ApplicationEndpoints()
    {
        // The host starts with its first client; the endpoints are known from then on.
        using var client = api.CreateClient();
        return
        [
            .. api.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
                .OfType<RouteEndpoint>()
                .Where(endpoint => !endpoint.RoutePattern.RawText!.StartsWith(FunctionalApiFactory.TestPathPrefix, StringComparison.Ordinal)),
        ];
    }
}
