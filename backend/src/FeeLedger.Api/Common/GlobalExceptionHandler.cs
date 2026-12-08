using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FeeLedger.Api.Common;

/// <summary>
/// The single place where exceptions become HTTP responses. Every error leaves the API as
/// application/problem+json with a human-readable <c>detail</c> and a stable <c>code</c>.
/// </summary>
public sealed class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            // The client went away; there is nobody to answer.
            return true;
        }

        var problem = ToProblem(exception);
        problem.Instance = httpContext.Request.Path;
        problem.Extensions["traceId"] = httpContext.TraceIdentifier;

        if (problem.Status >= 500)
        {
            logger.LogError(exception, "Request {Method} {Path} failed with {Status}", httpContext.Request.Method, httpContext.Request.Path, problem.Status);
        }
        else
        {
            logger.LogInformation("Request {Method} {Path} rejected with {Status} {Code}: {Detail}",
                httpContext.Request.Method, httpContext.Request.Path, problem.Status, problem.Extensions["code"], problem.Detail);
        }

        if (problem.Status == StatusCodes.Status503ServiceUnavailable)
        {
            httpContext.Response.Headers.RetryAfter = "1";
        }

        httpContext.Response.StatusCode = problem.Status ?? StatusCodes.Status500InternalServerError;
        await httpContext.Response.WriteAsJsonAsync(problem, options: null, contentType: "application/problem+json", cancellationToken);
        return true;
    }

    private static ProblemDetails ToProblem(Exception exception)
    {
        switch (exception)
        {
            case RequestValidationException validation:
            {
                var problem = Problems.Create(validation.StatusCode, validation.Code, validation.Title, validation.Message);
                problem.Extensions["errors"] = validation.Errors;
                return problem;
            }

            case AppException app:
            {
                var problem = Problems.Create(app.StatusCode, app.Code, app.Title, app.Message);
                foreach (var (key, value) in app.Extensions)
                {
                    problem.Extensions[key] = value;
                }

                return problem;
            }

            case BadHttpRequestException badRequest:
                return Problems.Create(badRequest.StatusCode, "bad_request", "Bad request", "The request could not be read. Please check it and try again.");
        }

        var postgres = exception as PostgresException ?? exception.InnerException as PostgresException;
        if (postgres is not null)
        {
            switch (postgres.SqlState)
            {
                case PostgresErrorCodes.LockNotAvailable:
                case PostgresErrorCodes.DeadlockDetected:
                case PostgresErrorCodes.SerializationFailure:
                    return Problems.Create(StatusCodes.Status503ServiceUnavailable, "busy", "Busy",
                        "The system is busy with another transaction for the same record. Nothing was saved - please try again.");

                case PostgresErrorCodes.UniqueViolation when exception is DbUpdateException:
                    return Problems.Create(StatusCodes.Status409Conflict, "duplicate", "Conflict",
                        "This record conflicts with one that already exists.");
            }
        }

        if (exception is NpgsqlException or TimeoutException || exception.InnerException is NpgsqlException)
        {
            return Problems.Create(StatusCodes.Status503ServiceUnavailable, "database_unavailable", "Service unavailable",
                "The database is not reachable right now. Nothing was saved - please try again in a moment.");
        }

        return Problems.Create(StatusCodes.Status500InternalServerError, "internal_error", "Unexpected error",
            "Something went wrong on the server. Nothing was saved - please try again. If it keeps happening, contact support.");
    }
}

public static class Problems
{
    public static ProblemDetails Create(int status, string code, string title, string detail)
    {
        var problem = new ProblemDetails
        {
            Type = $"https://httpstatuses.io/{status}",
            Title = title,
            Status = status,
            Detail = detail,
        };
        problem.Extensions["code"] = code;
        return problem;
    }
}
