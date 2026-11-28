using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace SaasTenant.Api.Middleware;

/// <summary>
/// Minimal APIs can throw BadHttpRequestException while binding a malformed
/// JSON body. In the real Kestrel pipeline that exception can bypass the
/// framework-generated ProblemDetails response and become a 500. This handler
/// maps it to a 400 with the same title the framework uses in TestServer, so
/// local, integration-test and production behaviour match.
/// </summary>
public sealed class BadRequestExceptionHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (exception is not BadHttpRequestException)
            return false;

        if (httpContext.Response.HasStarted)
            return false;

        httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
        await httpContext.Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "Bad Request",
            Detail = "The request body could not be parsed as JSON.",
            Type = "https://tools.ietf.org/html/rfc9110#section-15.5.1"
        }, cancellationToken);

        return true;
    }
}
