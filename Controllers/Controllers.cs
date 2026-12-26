using ExamRosterSystem.Api.Domain;
using ExamRosterSystem.Api.Dtos;
using ExamRosterSystem.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ExamRosterSystem.Api.Controllers;

[ApiController]
[Authorize(Roles = Roles.Admin)]
public abstract class CrudController<T> : ControllerBase where T : class, IEntity
{
    protected readonly CrudService<T> Service;
    protected CrudController(CrudService<T> service) => Service = service;

    [HttpGet] public async Task<ActionResult<List<T>>> List() => await Service.ListAsync();

    [HttpGet("{id:int}")] public async Task<ActionResult<T>> Get(int id) => await Service.GetAsync(id);

    [HttpPost]
    public async Task<ActionResult<T>> Create(T entity)
    {
        var created = await Service.CreateAsync(entity);
        return Created($"{Request.Path}/{created.Id}", created);
    }

    [HttpPut("{id:int}")] public async Task<ActionResult<T>> Update(int id, T entity) => await Service.UpdateAsync(id, entity);

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id) { await Service.DeleteAsync(id); return NoContent(); }
}

[Authorize(Roles = Roles.Admin)]
[Route("api/students")]
[Tags("Students")]
public class StudentsController : CrudController<Student>
{
    private readonly EnrollmentService _enroll;
    public StudentsController(CrudService<Student> s, EnrollmentService enroll) : base(s) => _enroll = enroll;

    [HttpGet("{id:int}/courses")] public async Task<List<Course>> Courses(int id) => await _enroll.CoursesOfStudentAsync(id);

    [HttpPost("{id:int}/courses/{courseId:int}")]
    public async Task<IActionResult> Enroll(int id, int courseId) { await _enroll.EnrollAsync(id, courseId); return StatusCode(201, new { studentId = id, courseId }); }

    [HttpDelete("{id:int}/courses/{courseId:int}")]
    public async Task<IActionResult> Unenroll(int id, int courseId) { await _enroll.UnenrollAsync(id, courseId); return NoContent(); }
}

[Authorize(Roles = Roles.Admin)]
[Route("api/courses")]
[Tags("Courses")]
public class CoursesController : CrudController<Course>
{
    private readonly EnrollmentService _enroll;
    public CoursesController(CrudService<Course> s, EnrollmentService enroll) : base(s) => _enroll = enroll;

    [HttpGet("{id:int}/students")] public async Task<List<Student>> Students(int id) => await _enroll.StudentsOfCourseAsync(id);
}

[Authorize(Roles = Roles.Admin)]
[Route("api/rooms")]
[Tags("Rooms")]
public class RoomsController : CrudController<Room>
{
    public RoomsController(CrudService<Room> s) : base(s) { }
}

[Authorize(Roles = Roles.Admin)]
[Route("api/invigilators")]
[Tags("Invigilators")]
public class InvigilatorsController : CrudController<Invigilator>
{
    private readonly EnrollmentService _svc;
    public InvigilatorsController(CrudService<Invigilator> s, EnrollmentService svc) : base(s) => _svc = svc;

    [HttpGet("{id:int}/unavailability")] public async Task<List<InvigilatorUnavailability>> Unavailability(int id) => await _svc.UnavailabilityAsync(id);

    [HttpPost("{id:int}/unavailability")]
    public async Task<IActionResult> AddUnavailability(int id, UnavailabilityRequest r) => StatusCode(201, await _svc.AddUnavailabilityAsync(id, r));

    [HttpDelete("unavailability/{unavailabilityId:int}")]
    public async Task<IActionResult> RemoveUnavailability(int unavailabilityId) { await _svc.RemoveUnavailabilityAsync(unavailabilityId); return NoContent(); }
}

[ApiController]
[Authorize(Roles = Roles.Admin)]
[Route("api/enrollments")]
[Tags("Courses")]
public class EnrollmentsController : ControllerBase
{
    private readonly EnrollmentService _svc;
    public EnrollmentsController(EnrollmentService svc) => _svc = svc;

    [HttpPost("bulk")] public async Task<object> Bulk(List<BulkEnrollmentItem> items) => await _svc.BulkEnrollAsync(items);
}

[ApiController]
[Authorize(Roles = Roles.Admin)]
[Route("api/exams")]
[Tags("Exams")]
public class ExamsController : ControllerBase
{
    private readonly ExamService _svc;
    public ExamsController(ExamService svc) => _svc = svc;

    [HttpGet] public async Task<List<ExamView>> List() => await _svc.ListAsync();
    [HttpGet("{id:int}")] public async Task<ExamView> Get(int id) => await _svc.GetAsync(id);

    [HttpPost]
    public async Task<IActionResult> Create(ExamRequest r) { var e = await _svc.CreateAsync(r); return Created($"/api/exams/{e.Id}", e); }

    [HttpPut("{id:int}")] public async Task<ExamView> Update(int id, ExamRequest r) => await _svc.UpdateAsync(id, r);

    [HttpDelete("{id:int}")] public async Task<IActionResult> Delete(int id) { await _svc.DeleteAsync(id); return NoContent(); }
}

[ApiController]
[Authorize(Roles = Roles.Admin)]
[Route("api/roster")]
[Tags("Roster")]
public class RosterController : ControllerBase
{
    private readonly RosterService _svc;
    public RosterController(RosterService svc) => _svc = svc;

    [HttpGet("exams/{examId:int}")] public async Task<RosterView> Get(int examId) => await _svc.GetRosterAsync(examId);

    /// <summary>Automatically allocates rooms, seats and invigilators. Idempotent unless regenerate=true.</summary>
    [HttpPost("exams/{examId:int}/generate")]
    public async Task<GenerateResult> Generate(int examId, [FromBody] GenerateRequest? req = null) => await _svc.GenerateAsync(examId, req);

    [HttpPost("exams/{examId:int}/rooms")]
    public async Task<IActionResult> BookRoom(int examId, BookRoomRequest r) => StatusCode(201, await _svc.BookRoomAsync(examId, r));

    [HttpPost("exams/{examId:int}/students")]
    public async Task<IActionResult> AssignStudent(int examId, AssignStudentRequest r) => StatusCode(201, await _svc.AssignStudentAsync(examId, r));

    [HttpPut("exams/{examId:int}/invigilator")]
    public async Task<RosterView> AssignInvigilator(int examId, AssignInvigilatorRequest r) => await _svc.AssignInvigilatorAsync(examId, r);

    [HttpDelete("exams/{examId:int}")] public async Task<IActionResult> Clear(int examId) { await _svc.ClearAsync(examId); return NoContent(); }
}

[ApiController]
[Authorize(Roles = Roles.Admin)]
[Route("api/reports")]
[Tags("Reports")]
public class ReportsController : ControllerBase
{
    private readonly ReportService _svc;
    private readonly IConfiguration _cfg;
    public ReportsController(ReportService svc, IConfiguration cfg) { _svc = svc; _cfg = cfg; }

    [HttpGet("dashboard")] public async Task<DashboardView> Dashboard() => await _svc.DashboardAsync(_cfg["Database:Provider"] ?? "Sqlite");
    [HttpGet("utilization")] public async Task<UtilizationReport> Utilization() => await _svc.UtilizationAsync();
    [HttpGet("invigilation-duties")] public async Task<List<DutyRow>> Duties() => await _svc.DutiesAsync();

    [HttpGet("utilization.csv")] public async Task<IActionResult> UtilizationCsv() => Csv(await _svc.UtilizationCsvAsync(), "room-utilization.csv");
    [HttpGet("invigilation-duties.csv")] public async Task<IActionResult> DutiesCsv() => Csv(await _svc.DutiesCsvAsync(), "invigilation-duties.csv");
    [HttpGet("seating/{examId:int}.csv")] public async Task<IActionResult> SeatingCsv(int examId) => Csv(await _svc.SeatingCsvAsync(examId), $"seating-exam-{examId}.csv");

    private FileContentResult Csv(string text, string name) => File(System.Text.Encoding.UTF8.GetBytes(text), "text/csv", name);
}

[ApiController]
[Authorize(Roles = Roles.Admin)]
[Route("api/admin")]
[Tags("Admin")]
public class AdminController : ControllerBase
{
    private readonly SeedService _seed;
    private readonly SelfTestService _tests;
    public AdminController(SeedService seed, SelfTestService tests) { _seed = seed; _tests = tests; }

    /// <summary>Seeds demo master data in FK-safe sequence (only into an empty database).</summary>
    [HttpPost("seed")]
    public async Task<IActionResult> Seed([FromQuery] bool generateRosters = false) => StatusCode(201, new { log = await _seed.SeedDemoAsync(generateRosters) });

    [HttpPost("reset")] public async Task<IActionResult> Reset() { await _seed.ResetAsync(); return NoContent(); }

    /// <summary>Runs test matrix T01-T10 on an isolated in-memory database.</summary>
    [HttpPost("run-tests")] public async Task<object> RunTests()
    {
        var r = await _tests.RunAllAsync();
        return new { passed = r.Count(x => x.Passed), total = r.Count, results = r };
    }
}
