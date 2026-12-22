using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.OpenApi;
using ObservabilityPlatform.Api.Security;
using ObservabilityPlatform.Domain.Identity;

namespace ObservabilityPlatform.Api.OpenApi;

/// <summary>
/// Puts the access rules into the OpenAPI document (D-047): the two schemes that are never interchangeable, and on each
/// operation the scheme it accepts, the permission it needs (<c>x-required-permission</c>) and whether that permission
/// needs a multi-factor sign-in (<c>x-requires-mfa</c>), with the failures every such operation shares. Public operations
/// have no security requirement.
/// </summary>
internal static class OpenApiSecurity
{
    public const string BearerScheme = "Bearer";
    public const string ApiKeyScheme = "ApiKey";
    public const string PermissionExtension = "x-required-permission";
    public const string MfaExtension = "x-requires-mfa";

    private static readonly int[] FailuresForPeople =
        [StatusCodes.Status401Unauthorized, StatusCodes.Status403Forbidden, StatusCodes.Status429TooManyRequests, StatusCodes.Status504GatewayTimeout];

    private static readonly int[] FailuresForSources =
        [StatusCodes.Status401Unauthorized, StatusCodes.Status429TooManyRequests, StatusCodes.Status504GatewayTimeout];

    public static Task AddSchemesAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        document.AddComponent<IOpenApiSecurityScheme>(BearerScheme, new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            Description = "People: an access token from the platform's OpenID Connect provider (Keycloak).",
        });
        document.AddComponent<IOpenApiSecurityScheme>(ApiKeyScheme, new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.ApiKey,
            In = ParameterLocation.Header,
            Name = "Authorization",
            Description = "Reporting applications: the source's API key, sent as 'Authorization: ApiKey obs_<keyId>_<secret>'.",
        });
        return Task.CompletedTask;
    }

    public static Task DescribeAccessAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(context);
        var metadata = context.Description.ActionDescriptor.EndpointMetadata;
        var policy = metadata.OfType<IAuthorizeData>().Select(data => data.Policy).FirstOrDefault(name => name is not null);
        if (policy is null || metadata.OfType<IAllowAnonymous>().Any())
        {
            return Task.CompletedTask;
        }

        var scheme = policy == PlatformPolicies.SourceApiKey ? ApiKeyScheme : BearerScheme;
        operation.Security ??= [];
        operation.Security.Add(new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(scheme, context.Document)] = [] });
        AddCommonFailures(operation, context.Document, scheme == BearerScheme ? FailuresForPeople : FailuresForSources);

        if (policy.StartsWith(PlatformPolicies.PermissionPrefix, StringComparison.Ordinal))
        {
            var permission = policy[PlatformPolicies.PermissionPrefix.Length..];
            operation.Extensions ??= new Dictionary<string, IOpenApiExtension>();
            operation.Extensions[PermissionExtension] = new JsonNodeExtension(JsonValue.Create(permission));
            operation.Extensions[MfaExtension] = new JsonNodeExtension(JsonValue.Create(PermissionCatalog.RequiresMfa(permission)));
        }

        return Task.CompletedTask;
    }

    /// <summary>What every protected endpoint can answer, whatever it does; an endpoint's own entries stay as they are.</summary>
    private static void AddCommonFailures(OpenApiOperation operation, OpenApiDocument? document, int[] statuses)
    {
        var responses = operation.Responses ?? [];
        foreach (var status in statuses)
        {
            responses.TryAdd(status.ToString(CultureInfo.InvariantCulture), new OpenApiResponse
            {
                Description = ReasonPhrases.GetReasonPhrase(status),
                Content = new Dictionary<string, OpenApiMediaType>(StringComparer.Ordinal)
                {
                    ["application/problem+json"] = new() { Schema = new OpenApiSchemaReference(nameof(ProblemDetails), document) },
                },
            });
        }

        var ordered = new OpenApiResponses();
        foreach (var (status, response) in responses.OrderBy(response => response.Key, StringComparer.Ordinal))
        {
            ordered.Add(status, response);
        }

        operation.Responses = ordered;
    }
}
