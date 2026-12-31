using System.Net;
using Microsoft.AspNetCore.Mvc;

namespace SmartFactory.Api.Middleware;

public sealed class GlobalExceptionMiddleware(RequestDelegate next, ILogger<GlobalExceptionMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (Exception ex) when (!context.Response.HasStarted)
        {
            var (statusCode, title) = ex switch
            {
                ArgumentException => ((int)HttpStatusCode.BadRequest, "Validation error"),
                KeyNotFoundException => ((int)HttpStatusCode.NotFound, "Resource not found"),
                InvalidOperationException => ((int)HttpStatusCode.Conflict, "Operation conflict"),
                UnauthorizedAccessException => ((int)HttpStatusCode.Forbidden, "Access denied"),
                _ => ((int)HttpStatusCode.InternalServerError, "Internal server error")
            };

            if (statusCode >= 500)
            {
                logger.LogError(ex, "Unhandled exception on {Method} {Path}", context.Request.Method, context.Request.Path);
            }
            else
            {
                logger.LogWarning("Request error ({StatusCode}) on {Method} {Path}: {Message}",
                    statusCode, context.Request.Method, context.Request.Path, ex.Message);
            }

            context.Response.StatusCode = statusCode;
            context.Response.ContentType = "application/problem+json";

            var problem = new ProblemDetails
            {
                Status = statusCode,
                Title = title,
                Detail = statusCode >= 500 ? "An unexpected error occurred. Check server logs with the traceId." : ex.Message,
                Instance = context.Request.Path
            };
            problem.Extensions["traceId"] = context.TraceIdentifier;
            if (context.Items.TryGetValue(CorrelationIdMiddleware.HeaderName, out var cid) && cid is string correlationId)
            {
                problem.Extensions["correlationId"] = correlationId;
            }

            await context.Response.WriteAsJsonAsync(problem, options: null, contentType: "application/problem+json");
        }
    }
}
