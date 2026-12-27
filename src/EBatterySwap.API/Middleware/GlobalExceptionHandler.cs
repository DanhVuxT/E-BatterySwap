using EBatterySwap.Application.Common.Exceptions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Storage;
using System.ComponentModel;

namespace EBatterySwap.API.Middleware;

/// <summary>Turns unhandled exceptions into RFC 9457 problem details responses.</summary>
public sealed class GlobalExceptionHandler(
    IProblemDetailsService problemDetailsService,
    IHostEnvironment environment,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        // The client disconnected; there is nobody to answer.
        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            return true;
        }

        var problem = exception switch
        {
            _ when IsDatabaseUnavailable(exception) => new ProblemDetails
            {
                Status = StatusCodes.Status503ServiceUnavailable,
                Title = "Database unavailable",
                Detail = "The API could not connect to the database. Please try again later."
            },
            AppException appException => new ProblemDetails
            {
                Status = appException.StatusCode,
                Title = appException.Title,
                Detail = appException.Message
            },
            _ => new ProblemDetails
            {
                Status = StatusCodes.Status500InternalServerError,
                Title = "An unexpected error occurred.",
                Detail = environment.IsDevelopment() ? exception.ToString() : null
            }
        };

        if (exception is ValidationException validationException)
        {
            problem.Extensions["errors"] = validationException.Errors;
        }

        if (problem.Status >= StatusCodes.Status500InternalServerError)
        {
            logger.LogError(exception, "Unhandled exception for {Method} {Path}",
                httpContext.Request.Method, httpContext.Request.Path);
        }
        else
        {
            logger.LogWarning("Request failed with {Status}: {Message}",
                problem.Status, exception.Message);
        }

        httpContext.Response.StatusCode = problem.Status!.Value;

        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem,
            Exception = exception
        });
    }

    private static bool IsDatabaseUnavailable(Exception exception)
    {
        // SqlException may itself wrap a Win32Exception, so GetBaseException loses
        // the SQL error classification. Inspect the chain rather than only its leaf.
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            // A pool acquisition timeout is emitted as InvalidOperationException,
            // without a nested SqlException, when the server is disconnected.
            if (current is InvalidOperationException &&
                current.TargetSite?.DeclaringType?.Assembly == typeof(SqlException).Assembly &&
                current.Message.Contains("prior to obtaining a connection from the pool", StringComparison.OrdinalIgnoreCase))
                return true;
            if (current is SqlException sql && (exception is RetryLimitExceededException ||
                sql.InnerException is Win32Exception || sql.Class >= 20 ||
                sql.Number is -2 or -1 or 0 or 2 or 53 or 64 or 233 or 258 or 4060 or 17142 or 18456 or
                    10053 or 10054 or 10060 or 10061 or 11001 or 40197 or 40501 or 40613)) return true;
        }
        return false;
    }
}
