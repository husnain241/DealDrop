using DealDrop.Application.Accounts;
using DealDrop.Application.Deals;
using DealDrop.Application.Reservations;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace DealDrop.Api.Security;

internal static class ApiProblems
{
    private static ProblemDetails Details(HttpContext context, int status, string code, string title, string? traceId = null) => new()
    {
        Status = status,
        Title = title,
        Type = "about:blank",
        Extensions = { ["code"] = code, ["traceId"] = traceId ?? context.TraceIdentifier }
    };

    internal static ObjectResult Result(HttpContext context, int status, string code, string title, string? traceId = null) =>
        new(Details(context, status, code, title, traceId))
        {
            StatusCode = status,
            ContentTypes = { "application/problem+json" }
        };

    internal static Task WriteAsync(HttpContext context, int status, string code, string title)
    {
        context.Response.StatusCode = status;
        return context.Response.WriteAsJsonAsync(Details(context, status, code, title),
            options: null, contentType: "application/problem+json", cancellationToken: context.RequestAborted);
    }

    internal static async Task HandleAsync(HttpContext context, RequestDelegate next)
    {
        try
        {
            await next(context);
        }
        catch (BadHttpRequestException exception) when (!context.Response.HasStarted && exception.StatusCode == 413)
        {
            await WriteAsync(context, 413, "REQUEST_TOO_LARGE", "The request body is too large");
        }
        catch (DealException exception) when (!context.Response.HasStarted)
        {
            await WriteAsync(context, exception.Status, exception.Code, exception.Message);
        }
        catch (ReservationException exception) when (!context.Response.HasStarted)
        {
            await WriteAsync(context, exception.Status, exception.Code, exception.Message);
        }
        catch (AccountException exception) when (!context.Response.HasStarted)
        {
            var status = exception.Code switch
            {
                "INVALID_CREDENTIALS" => 401,
                "FORBIDDEN" => 403,
                "RESOURCE_NOT_FOUND" => 404,
                "EMAIL_ALREADY_EXISTS" or "ADMIN_STATE_CONFLICT" => 409,
                "RATE_LIMIT_EXCEEDED" => 429,
                _ => 400
            };
            await WriteAsync(context, status, exception.Code, exception.Message);
        }
        catch (Exception exception) when (!context.Response.HasStarted && IsUnavailable(exception))
        {
            await WriteAsync(context, 503, "SERVICE_UNAVAILABLE", "Required infrastructure is unavailable");
        }
    }

    private static bool IsUnavailable(Exception exception) =>
        exception is NpgsqlException { IsTransient: true } ||
        (exception.InnerException is { } inner && IsUnavailable(inner));
}
