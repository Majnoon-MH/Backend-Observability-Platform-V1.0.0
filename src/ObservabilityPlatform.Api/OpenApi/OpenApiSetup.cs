using Microsoft.Extensions.Options;
using Scalar.AspNetCore;

namespace ObservabilityPlatform.Api.OpenApi;

internal static class OpenApiSetup
{
    public const string DocumentName = "v1";
    public const string Title = "Backend Observability & Operations Platform API";

    public static IServiceCollection AddPlatformOpenApi(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<OpenApiSettings>().Bind(configuration.GetSection(OpenApiSettings.SectionName));
        services.AddOpenApi(DocumentName, options => options
            .AddDocumentTransformer((document, _, _) =>
            {
                document.Info.Title = Title;
                document.Info.Version = DocumentName;
                document.Info.Description =
                    "Collects operational events from backend applications, groups repeated failures into incidents, " +
                    "and supports investigation and review. This document is the contract for the front-end (docs/hand-off.md).";
                return Task.CompletedTask;
            })
            .AddDocumentTransformer(OpenApiSecurity.AddSchemesAsync)
            .AddOperationTransformer(OpenApiSecurity.DescribeAccessAsync)
            .AddSchemaTransformer(OpenApiSchemas.DescribeAsync));
        return services;
    }

    public static WebApplication MapPlatformOpenApi(this WebApplication app)
    {
        if (!app.Services.GetRequiredService<IOptions<OpenApiSettings>>().Value.Enabled)
        {
            return app;
        }

        // The documentation is public when enabled (Development by default); everything else needs a policy.
        app.MapOpenApi().AllowAnonymous();
        app.MapScalarApiReference().AllowAnonymous();
        return app;
    }
}
