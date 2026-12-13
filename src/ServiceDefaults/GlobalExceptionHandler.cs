using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace Microsoft.AspNetCore.Builder;

public class GlobalExceptionHandler : IExceptionHandler
{
    private readonly ILogger<GlobalExceptionHandler> _logger;

    public GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger)
    {
        _logger = logger;
    }

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            _logger.LogDebug("Request was aborted by the client on path {Path}. Trace ID: {TraceId}", httpContext.Request.Path, httpContext.TraceIdentifier);
            httpContext.Response.StatusCode = StatusCodes.Status499ClientClosedRequest;
            return true;
        }

        var traceId = httpContext.TraceIdentifier;

        if (exception is BadHttpRequestException badRequest)
        {
            _logger.LogWarning(badRequest, "Invalid HTTP request on path {Path}. Trace ID: {TraceId}", httpContext.Request.Path, traceId);

            var badRequestProblem = new ProblemDetails
            {
                Status = badRequest.StatusCode,
                Title = "Invalid request",
                Detail = badRequest.Message,
                Instance = httpContext.Request.Path,
            };
            badRequestProblem.Extensions.Add("traceId", traceId);

            httpContext.Response.StatusCode = badRequest.StatusCode;
            httpContext.Response.ContentType = "application/problem+json";
            await httpContext.Response.WriteAsJsonAsync(badRequestProblem, cancellationToken);
            return true;
        }

        _logger.LogError(exception, "An unhandled exception occurred on path {Path}. Trace ID: {TraceId}", httpContext.Request.Path, traceId);

        var problemDetails = new ProblemDetails
        {
            Status = (int)HttpStatusCode.InternalServerError,
            Title = "An unexpected error occurred",
            Detail = $"Please contact system administrator with trace id: {traceId}",
            Instance = httpContext.Request.Path,
        };

        problemDetails.Extensions.Add("traceId", traceId);

        httpContext.Response.StatusCode = problemDetails.Status.Value;
        httpContext.Response.ContentType = "application/problem+json";

        await httpContext.Response.WriteAsJsonAsync(problemDetails, cancellationToken);

        return true;
    }
}
