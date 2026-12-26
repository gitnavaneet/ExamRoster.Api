using ExamRosterSystem.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace ExamRosterSystem.Api.Middleware;

/// <summary>Converts exceptions into consistent JSON problem responses; no unhandled crashes reach the client.</summary>
public class ExceptionHandlingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ExceptionHandlingMiddleware> _log;

    public ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> log)
    {
        _next = next; _log = log;
    }

    public async Task InvokeAsync(HttpContext ctx)
    {
        try
        {
            await _next(ctx);
        }
        catch (AppException ex)
        {
            await Write(ctx, ex.Status, ex.Code, ex.Message, ex.Details);
        }
        catch (DbUpdateException ex)
        {
            var msg = (ex.InnerException?.Message ?? ex.Message);
            if (msg.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase) || msg.Contains("duplicate", StringComparison.OrdinalIgnoreCase))
                await Write(ctx, 409, "DUPLICATE", "A record with the same unique value already exists (database constraint).", null);
            else if (msg.Contains("FOREIGN KEY", StringComparison.OrdinalIgnoreCase) || msg.Contains("REFERENCE", StringComparison.OrdinalIgnoreCase))
                await Write(ctx, 409, "FOREIGN_KEY", "The operation violates a relationship: the record is referenced by, or refers to, another record.", null);
            else
            {
                _log.LogError(ex, "Database update failure");
                await Write(ctx, 500, "DB_ERROR", "A database error occurred.", null);
            }
        }
        catch (BadHttpRequestException ex)
        {
            await Write(ctx, 400, "BAD_REQUEST", "Malformed request body: " + ex.Message, null);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Unhandled exception");
            await Write(ctx, 500, "INTERNAL_ERROR", "An unexpected error occurred.", null);
        }
    }

    private static async Task Write(HttpContext ctx, int status, string code, string message, object? details)
    {
        if (ctx.Response.HasStarted) return;
        ctx.Response.Clear();
        ctx.Response.StatusCode = status;
        await ctx.Response.WriteAsJsonAsync(new { status, code, message, details });
    }
}
