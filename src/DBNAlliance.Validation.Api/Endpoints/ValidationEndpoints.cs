using System.Net.Mime;
using DBNAlliance.Validation.Profiles;
using DBNAlliance.Validation.Reports;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace DBNAlliance.Validation.Api.Endpoints;

/// <summary>The <c>POST /api/v1/validate</c> endpoint.</summary>
public static class ValidationEndpoints
{
    public const string RateLimitPolicy = "validate";

    /// <summary>Response header with the overall result, handy for scripts and CI: <c>valid</c> or <c>invalid</c>.</summary>
    public const string ResultHeader = "X-DBNA-Validation";

    private const string SvrlMediaType = "application/svrl+xml";

    public static IEndpointRouteBuilder MapValidationEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/validate", ValidateAsync)
            .WithName("ValidateDocument")
            .WithTags("Validation")
            .WithSummary("Validate a DBNAlliance document")
            .WithDescription(
                "Validates one XML document. Send it as the raw request body (`Content-Type: application/xml`) " +
                "or as a multipart upload in a field named `file`. The document type is detected from the root " +
                "element and CustomizationID unless `profile` is given. The response is always a validation " +
                "report (HTTP 200), whether the document is valid or not; check `valid` in the body or the " +
                "`X-DBNA-Validation` header. Use `format=svrl` (or `Accept: application/svrl+xml`) for a standard " +
                "Schematron SVRL report instead of JSON.")
            // One Accepts declaration: routing uses it to reject other content types with 415.
            .Accepts<string>(isOptional: true, MediaTypeNames.Application.Xml, MediaTypeNames.Text.Xml,
                "multipart/form-data", MediaTypeNames.Application.Octet)
            .Produces<ValidationReport>(StatusCodes.Status200OK, MediaTypeNames.Application.Json)
            .Produces<string>(StatusCodes.Status200OK, SvrlMediaType)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .RequireRateLimiting(RateLimitPolicy);

        return app;
    }

    /// <param name="request">The incoming request.</param>
    /// <param name="validator">The validator.</param>
    /// <param name="profile">Optional profile ID from <c>GET /api/v1/profiles</c>, for example <c>dbna-core-invoice-1.0</c>. Omit to detect it from the document.</param>
    /// <param name="format">Report format: <c>json</c> (default) or <c>svrl</c>.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    internal static async Task<Results<Ok<ValidationReport>, ContentHttpResult, ProblemHttpResult>> ValidateAsync(
        HttpRequest request,
        DbnaValidator validator,
        [FromQuery] string? profile,
        [FromQuery] string? format,
        CancellationToken cancellationToken)
    {
        var wantSvrl = string.Equals(format, "svrl", StringComparison.OrdinalIgnoreCase)
            || (format is null && request.GetTypedHeaders().Accept.Any(a => a.MediaType.Equals(SvrlMediaType, StringComparison.OrdinalIgnoreCase)));
        if (format is not null && !wantSvrl && !string.Equals(format, "json", StringComparison.OrdinalIgnoreCase))
        {
            return Problem(StatusCodes.Status400BadRequest, "Unknown format", $"'{format}' is not a supported format. Use 'json' or 'svrl'.");
        }

        ValidationReport report;
        try
        {
            await using var document = await OpenDocumentAsync(request, cancellationToken);
            if (document.Stream is null)
            {
                return document.Problem!;
            }

            report = await validator.ValidateAsync(document.Stream, profile, cancellationToken);
        }
        catch (UnknownProfileException ex)
        {
            return TypedResults.Problem(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Unknown profile",
                Detail = ex.Message,
                Extensions = { ["supportedProfiles"] = DocumentProfiles.All.Select(p => p.Id).ToArray() },
            });
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return Problem(StatusCodes.Status413PayloadTooLarge, "Document too large", "The document exceeds the maximum size accepted by this server.");
        }

        request.HttpContext.Response.Headers[ResultHeader] = report.Valid ? "valid" : "invalid";

        return wantSvrl
            ? TypedResults.Content(SvrlWriter.Write(report), SvrlMediaType + "; charset=utf-8")
            : TypedResults.Ok(report);
    }

    private static async Task<IncomingDocument> OpenDocumentAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (request.HasFormContentType)
        {
            var form = await request.ReadFormAsync(cancellationToken);
            var file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();
            return file is null || file.Length == 0
                ? new IncomingDocument(null, Problem(StatusCodes.Status400BadRequest, "No file", "Attach the XML document in a form field named 'file'."))
                : new IncomingDocument(file.OpenReadStream(), null);
        }

        if (!IsXmlOrUnspecified(request.ContentType))
        {
            return new IncomingDocument(null, Problem(StatusCodes.Status415UnsupportedMediaType, "Unsupported content type",
                "Send the document as application/xml, text/xml or multipart/form-data."));
        }

        if (request.ContentLength == 0)
        {
            return new IncomingDocument(null, Problem(StatusCodes.Status400BadRequest, "Empty request", "The request body is empty."));
        }

        return new IncomingDocument(request.Body, null, ownsStream: false);
    }

    private static bool IsXmlOrUnspecified(string? contentType)
    {
        if (string.IsNullOrEmpty(contentType))
        {
            return true;
        }

        if (!MediaTypeHeaderValue.TryParse(contentType, out var media))
        {
            return false;
        }

        var type = media.MediaType.Value ?? string.Empty;
        return type.Equals(MediaTypeNames.Application.Xml, StringComparison.OrdinalIgnoreCase)
            || type.Equals(MediaTypeNames.Text.Xml, StringComparison.OrdinalIgnoreCase)
            || type.EndsWith("+xml", StringComparison.OrdinalIgnoreCase)
            || type.Equals(MediaTypeNames.Application.Octet, StringComparison.OrdinalIgnoreCase);
    }

    private static ProblemHttpResult Problem(int status, string title, string detail) =>
        TypedResults.Problem(statusCode: status, title: title, detail: detail);

    private sealed class IncomingDocument(Stream? stream, ProblemHttpResult? problem, bool ownsStream = true) : IAsyncDisposable
    {
        public Stream? Stream { get; } = stream;

        public ProblemHttpResult? Problem { get; } = problem;

        public ValueTask DisposeAsync() => ownsStream && Stream is not null ? Stream.DisposeAsync() : ValueTask.CompletedTask;
    }
}
