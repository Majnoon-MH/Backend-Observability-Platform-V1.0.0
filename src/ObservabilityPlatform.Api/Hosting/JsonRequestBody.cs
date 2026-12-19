using System.Buffers;
using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using ObservabilityPlatform.Contracts.Errors;

namespace ObservabilityPlatform.Api.Hosting;

/// <summary>
/// Reads a JSON request body for endpoints that parse it themselves (ingestion reads each event on its own, D-042):
/// <c>415</c> unless the content type is JSON, <c>413</c> as soon as the body passes the limit (whatever the host),
/// <c>400</c> for malformed JSON or nesting deeper than <see cref="JsonConventions.MaxDepth"/>.
/// </summary>
public static class JsonRequestBody
{
    private const int ReadSize = 16 * 1_024;

    /// <summary>The parsed document (the caller disposes it), or the problem to answer with.</summary>
    public static async Task<(JsonDocument? Document, IResult? Problem)> ReadAsync(
        HttpRequest request, long maxBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.HasJsonContentType())
        {
            return (null, Problem(
                StatusCodes.Status415UnsupportedMediaType,
                ProblemCodes.UnsupportedMediaType,
                "Unsupported media type",
                "Send the body as JSON, with the content type application/json."));
        }

        if (request.ContentLength > maxBytes)
        {
            return (null, TypedResults.Problem(RequestBodyLimitMiddleware.TooLarge(maxBytes)));
        }

        var body = new ArrayBufferWriter<byte>((int)Math.Clamp(request.ContentLength ?? ReadSize, 1, Math.Min(maxBytes, int.MaxValue)));
        try
        {
            int read;
            while ((read = await request.Body.ReadAsync(body.GetMemory(ReadSize), cancellationToken)) > 0)
            {
                body.Advance(read);
                if (body.WrittenCount > maxBytes)
                {
                    return (null, TypedResults.Problem(RequestBodyLimitMiddleware.TooLarge(maxBytes)));
                }
            }
        }
        catch (BadHttpRequestException exception) when (exception.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            // Kestrel enforces the same limit while reading (RequestBodyLimitMiddleware).
            return (null, TypedResults.Problem(RequestBodyLimitMiddleware.TooLarge(maxBytes)));
        }

        try
        {
            return (JsonDocument.Parse(body.WrittenMemory, new JsonDocumentOptions { MaxDepth = JsonConventions.MaxDepth }), null);
        }
        catch (JsonException exception)
        {
            // The position helps the sender find the mistake; the exception's own message is not shown.
            return (null, Problem(
                StatusCodes.Status400BadRequest,
                ProblemCodes.BadRequest,
                "Malformed JSON",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The body is not valid JSON, or is nested more than {JsonConventions.MaxDepth} levels deep (line {(exception.LineNumber ?? 0) + 1}, position {exception.BytePositionInLine ?? 0}).")));
        }
    }

    private static ProblemHttpResult Problem(int status, string code, string title, string detail) =>
        TypedResults.Problem(new ProblemDetails { Status = status, Title = title, Detail = detail, Extensions = { ["code"] = code } });
}
