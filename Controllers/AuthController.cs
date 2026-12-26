using System.Security.Claims;
using ExamRosterSystem.Api.Domain;
using ExamRosterSystem.Api.Dtos;
using ExamRosterSystem.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ExamRosterSystem.Api.Controllers;

[ApiController]
[Route("api/auth")]
[Tags("Authentication")]
public class AuthController : ControllerBase
{
    private readonly AuthService _auth;
    private readonly AuditService _audit;
    public AuthController(AuthService auth, AuditService audit) { _auth = auth; _audit = audit; }

    /// <summary>Signs in as Admin, Student (roll number) or Invigilator (email) and returns a JWT.</summary>
    [HttpPost("login"), AllowAnonymous]
    public async Task<LoginResult> Login(LoginRequest req)
    {
        try
        {
            var res = await _auth.LoginAsync(req);
            await _audit.LogAsync(res.Name, res.Role, "Signed in", null, "POST", "/api/auth/login", 200);
            return res;
        }
        catch (UnauthorizedException)
        {
            await _audit.LogAsync(req.Username ?? "?", "-", "Failed sign-in", "Invalid credentials", "POST", "/api/auth/login", 401);
            throw;
        }
    }
}

[ApiController]
[Authorize]
[Route("api/notifications")]
[Tags("Notifications")]
public class NotificationsController : ControllerBase
{
    private readonly NotificationService _svc;
    public NotificationsController(NotificationService svc) => _svc = svc;
    private string Role => User.FindFirstValue(ClaimTypes.Role) ?? "";
    private int RefId => int.Parse(User.FindFirstValue("refId") ?? "0");

    [HttpGet] public async Task<NotificationList> List() => await _svc.ListAsync(Role, RefId);
    [HttpPost("{id:int}/read")] public async Task<IActionResult> Read(int id) { await _svc.MarkReadAsync(Role, RefId, id); return NoContent(); }
    [HttpPost("read-all")] public async Task<IActionResult> ReadAll() { await _svc.MarkReadAsync(Role, RefId, null); return NoContent(); }
}

[ApiController]
[Authorize(Roles = Roles.Admin)]
[Route("api")]
[Tags("Insights")]
public class InsightsController : ControllerBase
{
    private readonly AuditService _audit;
    private readonly SearchService _search;
    private readonly ConflictService _conflicts;
    private readonly SimulationService _sim;
    private readonly PortalService _portal;
    public InsightsController(AuditService a, SearchService s, ConflictService c, SimulationService sim, PortalService p) { _audit = a; _search = s; _conflicts = c; _sim = sim; _portal = p; }

    [HttpGet("audit")] public async Task<AuditPage> Audit([FromQuery] string? q, [FromQuery] string? role, [FromQuery] int page = 1, [FromQuery] int size = 20) => await _audit.ListAsync(q, role, page, size);
    [HttpGet("search")] public async Task<List<SearchHit>> Search([FromQuery] string? q) => await _search.SearchAsync(q);
    [HttpGet("reports/conflicts")] public async Task<ConflictReport> Conflicts() => await _conflicts.AnalyseAsync();
    [HttpGet("reports/attendance")] public async Task<List<AttendanceSummaryRow>> Attendance() => await _portal.AttendanceSummaryAsync();
    [HttpPost("roster/simulate")] public async Task<SimResult> Simulate(SimRequest r) => await _sim.RunAsync(r);
}

[ApiController]
[Route("api/me")]
[Tags("My Portal")]
public class PortalController : ControllerBase
{
    private readonly PortalService _svc;
    private readonly EnrollmentService _enr;
    private readonly AccountService _acct;
    public PortalController(PortalService svc, EnrollmentService enr, AccountService acct) { _svc = svc; _enr = enr; _acct = acct; }

    private int RefId => int.Parse(User.FindFirstValue("refId") ?? "0");

    [HttpGet("profile"), Authorize]
    public async Task<ProfileView> MyProfile() => await _acct.ProfileAsync(User.FindFirstValue(ClaimTypes.Role) ?? "", RefId);

    [HttpPost("password"), Authorize]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest r)
    {
        await _acct.ChangePasswordAsync(User.FindFirstValue(ClaimTypes.Role) ?? "", RefId, r);
        return NoContent();
    }

    [HttpPost("invigilator/duties/{examRoomId:int}/attendance"), Authorize(Roles = Roles.Invigilator)]
    public async Task<DutyRoster> Mark(int examRoomId, MarkRequest r) => await _svc.MarkAttendanceAsync(RefId, examRoomId, r, User.FindFirstValue(ClaimTypes.Name) ?? "");

    [HttpGet("student/profile"), Authorize(Roles = Roles.Student)]
    public async Task<StudentProfile> Profile() => await _svc.StudentProfileAsync(RefId);

    [HttpGet("student/exams"), Authorize(Roles = Roles.Student)]
    public async Task<List<MyExam>> Exams() => await _svc.StudentExamsAsync(RefId);

    [HttpGet("invigilator/duties"), Authorize(Roles = Roles.Invigilator)]
    public async Task<List<MyDuty>> Duties() => await _svc.InvigilatorDutiesAsync(RefId);

    [HttpGet("invigilator/duties/{examRoomId:int}"), Authorize(Roles = Roles.Invigilator)]
    public async Task<DutyRoster> Duty(int examRoomId) => await _svc.DutyRosterAsync(RefId, examRoomId);

    [HttpGet("invigilator/unavailability"), Authorize(Roles = Roles.Invigilator)]
    public async Task<List<InvigilatorUnavailability>> MyUnavailability() => await _enr.UnavailabilityAsync(RefId);

    [HttpPost("invigilator/unavailability"), Authorize(Roles = Roles.Invigilator)]
    public async Task<IActionResult> AddMyUnavailability(UnavailabilityRequest r) => StatusCode(201, await _enr.AddUnavailabilityAsync(RefId, r));

    [HttpDelete("invigilator/unavailability/{id:int}"), Authorize(Roles = Roles.Invigilator)]
    public async Task<IActionResult> RemoveMyUnavailability(int id)
    {
        if (!(await _enr.UnavailabilityAsync(RefId)).Any(u => u.Id == id)) throw new NotFoundException($"Unavailability {id} was not found.");
        await _enr.RemoveUnavailabilityAsync(id);
        return NoContent();
    }
}
