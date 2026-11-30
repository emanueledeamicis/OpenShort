using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using OpenShort.Infrastructure.Data;

namespace OpenShort.Api;

/// <summary>
/// Answers 503 when a request failed because the database was busy: the client can try again,
/// which a 500 does not say.
/// </summary>
public sealed class DatabaseBusyExceptionHandler : IExceptionHandler
{
    public const int RetryAfterSeconds = 5;
    public const string DatabaseBusyMessage = "The database is busy: try again in a few seconds.";

    private readonly IProblemDetailsService _problemDetails;
    private readonly ILogger<DatabaseBusyExceptionHandler> _logger;

    public DatabaseBusyExceptionHandler(IProblemDetailsService problemDetails, ILogger<DatabaseBusyExceptionHandler> logger)
    {
        _problemDetails = problemDetails;
        _logger = logger;
    }

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (!DatabaseBusyException.IsCauseOf(exception))
        {
            return false;
        }

        _logger.LogWarning("{Method} {Path} was not done because the database was busy: answered 503", httpContext.Request.Method, httpContext.Request.Path.Value);

        httpContext.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        httpContext.Response.Headers.RetryAfter = RetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);

        // Not written for a client that does not accept JSON: the status and the header say it all the same
        await _problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = new ProblemDetails { Status = StatusCodes.Status503ServiceUnavailable, Detail = DatabaseBusyMessage }
        });

        return true;
    }
}
