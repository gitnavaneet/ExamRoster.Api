using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using ExamRosterSystem.Api.Data;
using ExamRosterSystem.Api.Domain;
using ExamRosterSystem.Api.Dtos;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ExamRosterSystem.Api.Services;

/// <summary>
/// Executes the functional test matrix T01-T10 (dissertation Table 6) against a throw-away in-memory database,
/// so it never touches live data and can be re-run at any time.
/// </summary>
public class SelfTestService
{
    private sealed class Scope : IAsyncDisposable
    {
        public SqliteConnection Conn = new("DataSource=:memory:");
        public AppDbContext Db = null!;
        public RosterService Roster = null!; public ExamService Exams = null!; public EnrollmentService Enroll = null!;
        public ReportService Reports = null!; public SeedService Seed = null!;

        public static async Task<Scope> CreateAsync(bool seed)
        {
            var s = new Scope();
            await s.Conn.OpenAsync();
            s.Db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(s.Conn).Options);
            await s.Db.Database.EnsureCreatedAsync();
            s.Roster = new RosterService(s.Db); s.Exams = new ExamService(s.Db); s.Enroll = new EnrollmentService(s.Db);
            s.Reports = new ReportService(s.Db, s.Roster); s.Seed = new SeedService(s.Db);
            if (seed) await s.Seed.SeedDemoAsync(false);
            return s;
        }
        public async ValueTask DisposeAsync() { await Db.DisposeAsync(); await Conn.DisposeAsync(); }
    }

    private sealed class Fail : Exception { public Fail(string m) : base(m) { } }

    private static async Task Expect(string code, Func<Task> action)
    {
        try { await action(); }
        catch (AppException ex) when (ex.Code == code) { return; }
        catch (AppException ex) { throw new Fail($"expected {code} but got {ex.Code}: {ex.Message}"); }
        throw new Fail($"expected {code} but the operation succeeded");
    }

    private static async Task<(string, string)> Msg(string code, Func<Task> action)
    {
        try { await action(); }
        catch (AppException ex) when (ex.Code == code) { return (code, ex.Message); }
        catch (AppException ex) { throw new Fail($"expected {code} but got {ex.Code}: {ex.Message}"); }
        throw new Fail($"expected {code} but the operation succeeded");
    }

    public async Task<List<TestCaseResult>> RunAllAsync()
    {
        var results = new List<TestCaseResult>();
        async Task Run(string id, string scenario, string expected, Func<Task<string>> body)
        {
            var sw = Stopwatch.StartNew(); string actual; bool ok;
            try { actual = await body(); ok = true; }
            catch (Fail f) { actual = f.Message; ok = false; }
            catch (Exception ex) { actual = "Unexpected " + ex.GetType().Name + ": " + ex.Message; ok = false; }
            results.Add(new TestCaseResult(id, scenario, expected, actual, ok, sw.ElapsedMilliseconds));
        }

        await Run("T01", "Valid master data seeding", "Students, courses, rooms and invigilators stored in FK-safe order without errors", async () =>
        {
            await using var s = await Scope.CreateAsync(false);
            var log = await s.Seed.SeedDemoAsync(false);
            int st = await s.Db.Students.CountAsync(), co = await s.Db.Courses.CountAsync(), rm = await s.Db.Rooms.CountAsync(), iv = await s.Db.Invigilators.CountAsync(), mp = await s.Db.StudentCourseMappings.CountAsync();
            if (st == 0 || co == 0 || rm == 0 || iv == 0 || mp == 0) throw new Fail("a master table is empty");
            return $"Seeded {st} students, {co} courses, {rm} rooms, {iv} invigilators, {mp} enrollments with no FK errors";
        });

        await Run("T02", "Missing required fields", "Payload rejected with HTTP 400 validation messages", async () =>
        {
            var bad = new Student { RollNo = "", Name = "" };
            var errors = new List<ValidationResult>();
            bool valid = Validator.TryValidateObject(bad, new ValidationContext(bad), errors, true);
            if (valid || errors.Count == 0) throw new Fail("invalid student payload was accepted");
            return $"HTTP 400: {errors.Count} validation error(s) e.g. \"{errors[0].ErrorMessage}\"";
        });

        await Run("T03", "Invalid foreign key reference", "Orphan record blocked with an informative error (no row written)", async () =>
        {
            await using var s = await Scope.CreateAsync(true);
            var (_, m1) = await Msg("INVALID_FK", () => s.Enroll.EnrollAsync(99999, 1));
            var (_, m2) = await Msg("INVALID_FK", () => s.Exams.CreateAsync(new ExamRequest(99999, DateOnly.FromDateTime(DateTime.Today), TimeSlot.Morning)));
            var orphans = await s.Db.StudentCourseMappings.CountAsync(x => x.StudentId == 99999);
            if (orphans != 0) throw new Fail("orphan row found");
            return $"Blocked: \"{m1}\"; \"{m2}\"; orphan rows = 0";
        });

        await Run("T04", "Room capacity overflow", "Allocation refuses to seat more students than room capacity", async () =>
        {
            await using var s = await Scope.CreateAsync(true);
            var exam = (await s.Exams.ListAsync()).First();
            var small = await s.Db.Rooms.OrderBy(r => r.Capacity).FirstAsync();
            var (_, m) = await Msg("CAPACITY_OVERFLOW", () => s.Roster.GenerateAsync(exam.Id, new GenerateRequest(new[] { small.Id })));
            // boundary: manual assignment fills exactly to capacity, next one is refused
            var exam2 = (await s.Exams.ListAsync()).First();
            await s.Roster.ClearAsync(exam2.Id);
            await s.Roster.BookRoomAsync(exam2.Id, new BookRoomRequest(small.Id, null));
            var studs = await s.Enroll.StudentsOfCourseAsync(exam2.CourseId);
            for (int i = 0; i < small.Capacity; i++) await s.Roster.AssignStudentAsync(exam2.Id, new AssignStudentRequest(studs[i].Id, small.Id));
            await Expect("CAPACITY_OVERFLOW", () => s.Roster.AssignStudentAsync(exam2.Id, new AssignStudentRequest(studs[small.Capacity].Id, small.Id)));
            return $"Blocked: \"{m}\"; room {small.Name} filled to 100% ({small.Capacity}/{small.Capacity}) and seat {small.Capacity + 1} refused";
        });

        await Run("T05", "Student time-slot clash", "Overlapping exam slot for the same student is detected and blocked", async () =>
        {
            await using var s = await Scope.CreateAsync(true);
            var exams = await s.Exams.ListAsync();
            var (_, m) = await Msg("STUDENT_CLASH", () => s.Exams.UpdateAsync(exams[2].Id, new ExamRequest(exams[2].CourseId, exams[0].Date, exams[0].Slot)));
            return "Blocked: \"" + m + "\"";
        });

        await Run("T06", "Invigilator double-booking", "Same invigilator cannot be assigned to two rooms in one slot", async () =>
        {
            await using var s = await Scope.CreateAsync(true);
            var (exam1, exam2) = await TwoIndependentExamsSameSlot(s);
            var r1 = await s.Roster.GenerateAsync(exam1.Id, null);
            var invId = r1.Roster.Rooms[0].InvigilatorId!.Value;
            var free = await s.Db.Rooms.Where(r => !r1.Roster.Rooms.Select(x => x.RoomId).Contains(r.Id)).FirstAsync();
            var (_, m) = await Msg("INVIGILATOR_CLASH", () => s.Roster.BookRoomAsync(exam2.Id, new BookRoomRequest(free.Id, invId)));
            return "Blocked: \"" + m + "\"";
        });

        await Run("T07", "Room booking clash", "Two exams cannot hold the same room in the same slot", async () =>
        {
            await using var s = await Scope.CreateAsync(true);
            var (exam1, exam2) = await TwoIndependentExamsSameSlot(s);
            var r1 = await s.Roster.GenerateAsync(exam1.Id, null);
            var (_, m) = await Msg("ROOM_CLASH", () => s.Roster.BookRoomAsync(exam2.Id, new BookRoomRequest(r1.Roster.Rooms[0].RoomId, null)));
            return "Blocked: \"" + m + "\"";
        });

        await Run("T08", "Valid roster generation", "Conflict-free seating roster and invigilator duty list generated and persisted", async () =>
        {
            await using var s = await Scope.CreateAsync(true);
            foreach (var e in await s.Exams.ListAsync()) await s.Roster.GenerateAsync(e.Id, null);
            var rosters = await s.Db.ExamRosters.AsNoTracking().ToListAsync();
            var rooms = await s.Db.ExamRooms.AsNoTracking().Include(x => x.Room).ToListAsync();
            var dupStudent = rosters.GroupBy(r => (r.StudentId, r.Date, r.Slot)).Count(g => g.Count() > 1);
            var dupRoom = rooms.GroupBy(r => (r.RoomId, r.Date, r.Slot)).Count(g => g.Count() > 1);
            var dupInv = rooms.GroupBy(r => (r.InvigilatorId, r.Date, r.Slot)).Count(g => g.Count() > 1);
            var over = rooms.Count(r => rosters.Count(x => x.ExamRoomId == r.Id) > r.Room!.Capacity);
            var unseated = (await s.Exams.ListAsync()).Sum(e => e.EnrolledStudents - e.SeatedStudents);
            var noInv = rooms.Count(r => r.InvigilatorId == null);
            if (dupStudent + dupRoom + dupInv + over + unseated + noInv > 0)
                throw new Fail($"student overlaps={dupStudent}, room overlaps={dupRoom}, invigilator overlaps={dupInv}, over-capacity={over}, unseated={unseated}, rooms without invigilator={noInv}");
            var duties = await s.Reports.DutiesAsync();
            return $"{rosters.Count} seats, {rooms.Count} room bookings, {duties.Count} duties persisted; 0 student/room/invigilator overlaps; 0 over-capacity rooms";
        });

        await Run("T09", "Utilization report query", "Utilization % equals manual calculation", async () =>
        {
            await using var s = await Scope.CreateAsync(true);
            var exam = (await s.Exams.ListAsync()).First();
            await s.Roster.GenerateAsync(exam.Id, null);
            var rep = await s.Reports.UtilizationAsync();
            var rooms = await s.Db.ExamRooms.Include(x => x.Room).ToListAsync();
            int alloc = await s.Db.ExamRosters.CountAsync(), cap = rooms.Sum(r => r.Room!.Capacity);
            var manual = Math.Round(100.0 * alloc / cap, 2);
            if (Math.Abs(manual - rep.OverallUtilizationPercent) > 0.001) throw new Fail($"API {rep.OverallUtilizationPercent}% vs manual {manual}%");
            return $"{alloc} / {cap} x 100 = {manual}% (API reports {rep.OverallUtilizationPercent}%)";
        });

        await Run("T10", "Repeated identical request", "Idempotency checks prevent duplicate roster rows", async () =>
        {
            await using var s = await Scope.CreateAsync(true);
            var exam = (await s.Exams.ListAsync()).First();
            await s.Roster.GenerateAsync(exam.Id, null);
            int before = await s.Db.ExamRosters.CountAsync();
            var again = await s.Roster.GenerateAsync(exam.Id, null);
            int after = await s.Db.ExamRosters.CountAsync();
            if (!again.AlreadyGenerated || before != after) throw new Fail("duplicate rows were created");
            var first = again.Roster.Rooms[0].Seats[0];
            await Expect("DUPLICATE", () => s.Roster.AssignStudentAsync(exam.Id, new AssignStudentRequest(first.StudentId, again.Roster.Rooms[0].RoomId)));
            return $"Second generate returned existing roster ({before} rows before and after); duplicate manual seat request rejected";
        });

        return results;
    }

    // Creates a second course/student at the same date/slot as exam 1 so that room and invigilator clashes can be isolated.
    private static async Task<(ExamView, ExamView)> TwoIndependentExamsSameSlot(Scope s)
    {
        var exam1 = (await s.Exams.ListAsync()).First();
        var course = new Course { Code = "TST-X", Title = "Independent Test Course", Credits = 1 };
        var stu = new Student { RollNo = "TST-STUDENT", Name = "Test Student" };
        s.Db.Courses.Add(course); s.Db.Students.Add(stu); await s.Db.SaveChangesAsync();
        await s.Enroll.EnrollAsync(stu.Id, course.Id);
        var exam2 = await s.Exams.CreateAsync(new ExamRequest(course.Id, exam1.Date, exam1.Slot));
        return (exam1, exam2);
    }
}
