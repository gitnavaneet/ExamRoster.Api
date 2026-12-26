using System.Security.Claims;
using ExamRosterSystem.Api.Services;
using Microsoft.AspNetCore.Mvc.Filters;

namespace ExamRosterSystem.Api.Middleware;

/// <summary>
/// Cross-cutting concern: records every successful data-changing call in the audit trail and
/// refreshes the notifications of an exam whenever its schedule or roster changes.
/// </summary>
public class AuditFilter : IAsyncActionFilter
{
    private readonly AuditService _audit;
    private readonly NotificationService _notify;
    public AuditFilter(AuditService audit, NotificationService notify) { _audit = audit; _notify = notify; }

    public async Task OnActionExecutionAsync(ActionExecutingContext ctx, ActionExecutionDelegate next)
    {
        var req = ctx.HttpContext.Request;
        bool mutating = HttpMethods.IsPost(req.Method) || HttpMethods.IsPut(req.Method) || HttpMethods.IsDelete(req.Method);
        // the exam may be deleted by this call, so resolve its description first
        (string Action, string? Detail)? desc = mutating ? await _audit.DescribeAsync(req.Method, req.Path.Value ?? "") : null;
        var done = await next();
        if (!mutating || done.Exception != null || ctx.HttpContext.Response.StatusCode >= 400 || desc == null) return;

        var user = ctx.HttpContext.User;
        await _audit.LogAsync(user.FindFirstValue(ClaimTypes.Name) ?? "anonymous", user.FindFirstValue(ClaimTypes.Role) ?? "-",
            desc.Value.Action, desc.Value.Detail, req.Method, req.Path.Value, ctx.HttpContext.Response.StatusCode);

        var path = (req.Path.Value ?? "").Trim('/').Split('/');
        int? examId = null;
        if (path.Length >= 3 && path[1] == "roster" && path[2] == "exams" && path.Length > 3 && int.TryParse(path[3], out var a)) examId = a;
        else if (path.Length >= 3 && path[1] == "exams" && int.TryParse(path[2], out var b)) examId = b;
        else if (done.Result is Microsoft.AspNetCore.Mvc.ObjectResult { Value: Dtos.ExamView ev } && path.Length >= 2 && path[1] == "exams") examId = ev.Id;
        if (examId != null) await _notify.NotifyExamAsync(examId.Value);
    }
}
