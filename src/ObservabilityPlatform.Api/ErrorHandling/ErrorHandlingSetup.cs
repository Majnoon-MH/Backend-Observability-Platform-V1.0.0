namespace ObservabilityPlatform.Api.ErrorHandling;

internal static class ErrorHandlingSetup
{
    public static IServiceCollection AddPlatformErrorHandling(this IServiceCollection services)
    {
        services.AddProblemDetails(options => options.CustomizeProblemDetails = ProblemDetailsEnricher.Enrich);
        services.AddExceptionHandler<GlobalExceptionHandler>();
        return services;
    }
}
