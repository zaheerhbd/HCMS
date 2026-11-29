using System.Net;
using System.Text.Json;
using FluentValidation;
using HCM.Application.Common.Exceptions;
using Microsoft.AspNetCore.Mvc;


namespace HCM.API.Middleware;

/// <summary>
/// Global exception handler middleware that catches all unhandled exceptions in the request pipeline
/// and returns RFC 7807 ProblemDetails responses with appropriate HTTP status codes.
/// </summary>
public class ExceptionHandlerMiddleware(RequestDelegate next, ILogger<ExceptionHandlerMiddleware> logger)
{
    private readonly RequestDelegate _next = next;
    private readonly ILogger<ExceptionHandlerMiddleware> _logger = logger;

    /// <summary>
    /// Invokes the middleware. Wraps the next middleware in a try-catch to handle all exceptions.
    /// </summary>
    /// <param name="context">The HTTP context for the current request.</param>
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            // Pass control to the next middleware in the pipeline
            await _next(context);
        }
        catch (Exception exception)
        {
            // Catch any unhandled exception and convert it to a standard error response
            await HandleExceptionAsync(context, exception);
        }
    }

    /// <summary>
    /// Converts exceptions to standardized ProblemDetails responses.
    /// Maps different exception types to appropriate HTTP status codes.
    /// </summary>
    private async Task HandleExceptionAsync(HttpContext context, Exception exception)
    {
        // Determine HTTP status code and error details based on exception type
        var (statusCode, title, detail) = exception switch
        {
            // Validation errors (FluentValidation) → 400 Bad Request
            ValidationException validationEx => (
                HttpStatusCode.BadRequest,
                "Validation Failed",
                // Exceptions built from a plain message have no Errors list, so fall back to Message
                validationEx.Errors.Any()
                    ? string.Join("; ", validationEx.Errors.Select(e => e.ErrorMessage))
                    : validationEx.Message
            ),

            // Authentication/authorization failures → 401 Unauthorized
            UnauthorizedAccessException => (
                HttpStatusCode.Unauthorized,
                "Unauthorized",
                exception.Message
            ),

            // Resource not found → 404 Not Found
            KeyNotFoundException => (
                HttpStatusCode.NotFound,
                "Not Found",
                exception.Message
            ),

            // Optimistic-concurrency conflict (record changed since it was read) → 409 Conflict
            ConcurrencyConflictException => (
                HttpStatusCode.Conflict,
                "Conflict",
                exception.Message
            ),

            // External FHIR server failed / timed out / not configured → 502, 503 or 504
            UpstreamFhirException upstream => (
                (HttpStatusCode)upstream.StatusCode,
                "Upstream FHIR server error",
                exception.Message
            ),

            // All other unhandled exceptions → 500 Internal Server Error
            _ => (
                HttpStatusCode.InternalServerError,
                "An unexpected error occurred.",
                "Please try again later."
            )
        };

        // Log 500 errors with full exception details for investigation
        if (statusCode == HttpStatusCode.InternalServerError)
            _logger.LogError(exception, "Unhandled exception: {ExceptionType} - {Message}", exception.GetType().Name, exception.Message);

        // FHIR routes return HL7 OperationOutcome; all other routes return RFC 7807 ProblemDetails
        if (context.Request.Path.StartsWithSegments("/fhir"))
        {
            var issueCode = statusCode switch
            {
                HttpStatusCode.NotFound => "not-found",
                HttpStatusCode.BadRequest => "invalid",
                HttpStatusCode.Unauthorized => "forbidden",
                _ => "exception"
            };

            var operationOutcome = new
            {
                resourceType = "OperationOutcome",
                issue = new[]
                {
                    new
                    {
                        severity = "error",
                        code = issueCode,
                        diagnostics = detail
                    }
                }
            };

            context.Response.StatusCode = (int)statusCode;
            context.Response.ContentType = "application/fhir+json";
            await context.Response.WriteAsync(JsonSerializer.Serialize(operationOutcome));
            return;
        }

        // Build RFC 7807 ProblemDetails response
        var problem = new ProblemDetails
        {
            Status = (int)statusCode,
            Title = title,
            Detail = detail,
            Instance = context.Request.Path,
        };

        // Per-field validation errors ({ "family": ["Family name is required."] }) so forms can
        // show each message under its field. Additive: "detail" is unchanged for existing clients.
        if (exception is ValidationException fieldValidation)
        {
            var fieldErrors = fieldValidation.Errors
                .Where(error => !string.IsNullOrEmpty(error.PropertyName))
                .GroupBy(error => error.PropertyName)
                .ToDictionary(group => group.Key, group => group.Select(error => error.ErrorMessage).ToArray());
            if (fieldErrors.Count > 0)
                problem.Extensions["errors"] = fieldErrors;
        }

        // Set response status code and content type
        context.Response.StatusCode = (int)statusCode;
        context.Response.ContentType = "application/problem+json";

        // Serialize and send the error response
        await context.Response.WriteAsync(JsonSerializer.Serialize(problem));
    }
}
