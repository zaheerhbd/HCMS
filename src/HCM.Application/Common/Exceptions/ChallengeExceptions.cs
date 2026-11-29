namespace HCM.Application.Common.Exceptions;

/// <summary>
/// The record was changed by someone else since it was read (optimistic
/// concurrency). Mapped to HTTP 409 by ExceptionHandlerMiddleware.
/// </summary>
public class ConcurrencyConflictException : Exception
{
    public string? CurrentVersion { get; }

    public ConcurrencyConflictException(string message, string? currentVersion = null) : base(message)
        => CurrentVersion = currentVersion;
}

/// <summary>
/// An external dependency (the challenge FHIR server) failed, timed out or is not
/// configured. Mapped to <see cref="StatusCode"/> (502, 503 or 504) by the middleware.
/// The message is safe to show users — never include tokens or patient data.
/// </summary>
public class UpstreamFhirException : Exception
{
    // ── Status codes this exception may carry ──
    public const int BadGateway = 502;
    public const int ServiceUnavailable = 503;
    public const int GatewayTimeout = 504;

    public int StatusCode { get; }

    public UpstreamFhirException(int statusCode, string message, Exception? inner = null) : base(message, inner)
        => StatusCode = statusCode;
}
