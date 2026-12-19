using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.Time.Testing;
using ObservabilityPlatform.Api.Security;
using ObservabilityPlatform.Application.Identity;
using ObservabilityPlatform.Domain.Identity;
using ObservabilityPlatform.Testing.Builders;
using ObservabilityPlatform.UnitTests.Application;
using static ObservabilityPlatform.Domain.Identity.PlatformPermissions;

namespace ObservabilityPlatform.UnitTests.Api.Security;

public sealed class AccessDecisionTests
{
    [Theory]
    [InlineData(UserStatus.Disabled, null, true, "account-disabled")]
    [InlineData(UserStatus.Disabled, EventsRead, true, "account-disabled")]
    [InlineData(UserStatus.Active, null, false, null)]
    [InlineData(UserStatus.Active, EventsRead, false, null)]
    [InlineData(UserStatus.Active, SourcesRead, false, "forbidden")]
    [InlineData(UserStatus.Active, UsersManage, true, "forbidden")]
    public void AnOperator_GetsTheAccessOfTheirRole(UserStatus status, string? permission, bool mfa, string? expected) =>
        PlatformAccessHandler.Evaluate(User([Role.Operator], status, mfa), permission).ShouldBe(expected);

    [Theory]
    [InlineData(SourcesRead, false, null)]
    [InlineData(SourcesManage, false, "mfa-required")]
    [InlineData(SourcesManage, true, null)]
    [InlineData(UsersManagePrivileged, true, "forbidden")]
    public void AnAdministrator_NeedsMfa_ForMfaPermissionsOnly(string permission, bool mfa, string? expected) =>
        PlatformAccessHandler.Evaluate(User([Role.Administrator], UserStatus.Active, mfa), permission).ShouldBe(expected);

    [Fact]
    public void Evaluate_NeedsAUser() =>
        Should.Throw<ArgumentNullException>(() => PlatformAccessHandler.Evaluate(null!, EventsRead));

    [Fact]
    public async Task TheHandler_SucceedsOrFailsWithTheProblemCode_ForASignedInPerson()
    {
        var currentUser = await SignedInAsync([Role.Administrator], mfa: false);
        var handler = new PlatformAccessHandler(currentUser);

        var allowed = await AuthorizeAsync(handler, new PlatformAccessRequirement(SourcesRead), Authenticated());
        var refused = await AuthorizeAsync(handler, new PlatformAccessRequirement(SourcesManage), Authenticated());

        allowed.HasSucceeded.ShouldBeTrue();
        refused.HasFailed.ShouldBeTrue();
        refused.FailureReasons.ShouldHaveSingleItem().Message.ShouldBe("mfa-required");
        refused.FailureReasons.Single().Handler.ShouldBe(handler);
    }

    [Fact]
    public async Task TheHandler_DecidesNothing_ForAnonymousCallers_OrWhenNobodySignedIn()
    {
        var signedIn = new PlatformAccessHandler(await SignedInAsync([Role.Operator], mfa: true));
        var nobody = new PlatformAccessHandler(new CurrentUser(SignInHandler(new InMemoryPlatformUsers())));

        var anonymous = await AuthorizeAsync(signedIn, new PlatformAccessRequirement(null), new ClaimsPrincipal(new ClaimsIdentity()));
        var withoutUser = await AuthorizeAsync(nobody, new PlatformAccessRequirement(null), Authenticated());

        anonymous.HasSucceeded.ShouldBeFalse();
        anonymous.HasFailed.ShouldBeFalse();
        withoutUser.HasSucceeded.ShouldBeFalse();
        withoutUser.HasFailed.ShouldBeFalse();
    }

    [Fact]
    public async Task CurrentUser_IsRequired_OnlyBehindAUserPolicy()
    {
        var currentUser = new CurrentUser(SignInHandler(new InMemoryPlatformUsers()));

        Should.Throw<InvalidOperationException>(() => currentUser.Required);
        (await currentUser.SignInAsync(new SignInIdentity("https://idp", new string('s', 300), null, null, false), TestContext.Current.CancellationToken))
            .ShouldBeFalse();
        currentUser.User.ShouldBeNull();
    }

    [Fact]
    public async Task TheFallbackRequirement_RefusesRouteEndpointsOnly()
    {
        var requirement = new DeclaredPolicyRequirement();
        var routeEndpoint = new RouteEndpoint(_ => Task.CompletedTask, RoutePatternFactory.Parse("/x"), 0, EndpointMetadataCollection.Empty, "x");
        var withRoute = new DefaultHttpContext();
        withRoute.SetEndpoint(routeEndpoint);

        (await AuthorizeAsync(requirement, requirement, Authenticated(), withRoute)).HasSucceeded.ShouldBeFalse();
        (await AuthorizeAsync(requirement, requirement, Authenticated(), routeEndpoint)).HasSucceeded.ShouldBeFalse();
        (await AuthorizeAsync(requirement, requirement, Authenticated(), new DefaultHttpContext())).HasSucceeded.ShouldBeTrue();
        (await AuthorizeAsync(requirement, requirement, Authenticated(), new Endpoint(null, null, "405"))).HasSucceeded.ShouldBeTrue();
        (await AuthorizeAsync(requirement, requirement, Authenticated(), resource: null)).HasSucceeded.ShouldBeTrue();
    }

    [Theory]
    [InlineData("mfa-required", "Multi-factor sign-in required")]
    [InlineData("account-disabled", "Account disabled")]
    [InlineData("forbidden", "Forbidden")]
    [InlineData("anything-else", "Forbidden")]
    public void Refusals_HaveAFixedTitleAndAHelpfulDetail(string code, string title)
    {
        var (actualTitle, detail) = PlatformAuthorizationResultHandler.Describe(code);

        actualTitle.ShouldBe(title);
        detail.ShouldNotBeNullOrWhiteSpace();
    }

    [Theory]
    [InlineData("/api/v1/admin/sources/", "POST /api/v1/admin/sources")]
    [InlineData("/api/v1/admin/sources/{id:guid}", "POST /api/v1/admin/sources/{id:guid}")]
    [InlineData("/", "POST (no route)")]
    public void Endpoints_AreDescribedByMethodAndRouteTemplate(string template, string expected)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = "POST";
        context.SetEndpoint(new RouteEndpoint(_ => Task.CompletedTask, RoutePatternFactory.Parse(template), 0, EndpointMetadataCollection.Empty, "x"));

        PlatformAuthorizationResultHandler.DescribeEndpoint(context).ShouldBe(expected);
    }

    [Fact]
    public void ARequestWithoutRoute_IsDescribedAsSuch()
    {
        var context = new DefaultHttpContext();
        context.Request.Method = "GET";

        PlatformAuthorizationResultHandler.DescribeEndpoint(context).ShouldBe("GET (no route)");
        Should.Throw<ArgumentNullException>(() => PlatformAuthorizationResultHandler.DescribeEndpoint(null!));
    }

    [Fact]
    public void PolicyNames_ArePrefixedPermissions()
    {
        PlatformPolicies.ForPermission(SourcesRead).ShouldBe("permission:sources.read");
        new PlatformAccessRequirement(SourcesRead).Permission.ShouldBe(SourcesRead);
    }

    private static SignedInUser User(Role[] roles, UserStatus status, bool mfa) => new()
    {
        Id = TestData.NewId(),
        DisplayName = "Pat",
        Status = status,
        Roles = roles.ToHashSet(),
        Permissions = PermissionCatalog.For(roles),
        AllSources = true,
        SourceIds = new HashSet<Guid>(),
        MfaAuthenticated = mfa,
    };

    private static async Task<CurrentUser> SignedInAsync(Role[] roles, bool mfa)
    {
        var users = new InMemoryPlatformUsers();
        var person = TestData.User("person-1", issuer: "https://idp");
        person.SetRoles(roles).IsSuccess.ShouldBeTrue();
        users.Stored.Add(person);
        var currentUser = new CurrentUser(SignInHandler(users));
        (await currentUser.SignInAsync(new SignInIdentity("https://idp", "person-1", "person-1@example.com", "Jane Doe", mfa), TestContext.Current.CancellationToken))
            .ShouldBeTrue();
        currentUser.Required.Id.ShouldBe(person.Id);
        return currentUser;
    }

    private static SignInHandler SignInHandler(InMemoryPlatformUsers users) =>
        new(users, new FakeUnitOfWork(), new FakeAuditTrail(), new BootstrapOptions(), new FakeTimeProvider(TestData.Now));

    private static ClaimsPrincipal Authenticated() => new(new ClaimsIdentity([new Claim("sub", "person-1")], "Bearer"));

    private static async Task<AuthorizationHandlerContext> AuthorizeAsync(
        IAuthorizationHandler handler, IAuthorizationRequirement requirement, ClaimsPrincipal user, object? resource = null)
    {
        var context = new AuthorizationHandlerContext([requirement], user, resource);
        await handler.HandleAsync(context);
        return context;
    }
}
