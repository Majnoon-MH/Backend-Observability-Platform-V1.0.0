using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using ObservabilityPlatform.Api.ErrorHandling;

namespace ObservabilityPlatform.Api.OpenApi;

/// <summary>
/// Makes the schemas say what the API really sends (D-066), so clients generated from the document get exact types:
/// numbers are numbers, enumerations are texts, and errors have the fields the error contract promises.
/// </summary>
internal static partial class OpenApiSchemas
{
    private const JsonSchemaType Numeric = JsonSchemaType.Integer | JsonSchemaType.Number;

    private static readonly string[] AlwaysPresent = ["type", "title", "status"];

    public static Task DescribeAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(context);

        // The serializer would also read "42" as a number, so the generated schema allows a text with a pattern.
        if (schema.Type is { } type && (type & Numeric) != 0 && type.HasFlag(JsonSchemaType.String))
        {
            schema.Type = type & ~JsonSchemaType.String;
            schema.Pattern = null;
        }

        if (schema.Enum is { Count: > 0 } && schema.Type is null)
        {
            schema.Type = JsonSchemaType.String;
        }

        // Taken from code comments, whose line breaks follow the operating system of the build.
        if (schema.Description is { } description)
        {
            schema.Description = LineBreaks().Replace(description, " ");
        }

        if (context.JsonPropertyInfo is null && context.JsonTypeInfo.Type.IsAssignableTo(typeof(ProblemDetails)))
        {
            AddErrorContract(schema);
        }

        return Task.CompletedTask;
    }

    /// <summary>What <see cref="ProblemDetailsEnricher"/> adds to every error.</summary>
    private static void AddErrorContract(OpenApiSchema schema)
    {
        schema.Properties ??= new Dictionary<string, IOpenApiSchema>(StringComparer.Ordinal);
        schema.Properties[ProblemDetailsEnricher.CodeKey] = Text("A stable, machine-readable error code, such as validation-failed.");
        schema.Properties[ProblemDetailsEnricher.TraceIdKey] = Text("The request's trace ID, for support.");
        schema.Properties[ProblemDetailsEnricher.CorrelationIdKey] = Text("The same value as the X-Correlation-ID response header.");
        foreach (var property in AlwaysPresent)
        {
            if (schema.Properties[property] is OpenApiSchema { Type: { } type } described)
            {
                described.Type = type & ~JsonSchemaType.Null;
            }
        }

        schema.Required = new HashSet<string>([.. AlwaysPresent, ProblemDetailsEnricher.CodeKey, ProblemDetailsEnricher.TraceIdKey], StringComparer.Ordinal);
    }

    private static OpenApiSchema Text(string description) => new() { Type = JsonSchemaType.String, Description = description };

    [GeneratedRegex(@"\s*\r?\n\s*")]
    private static partial Regex LineBreaks();
}
