using System.Security.Claims;
using System.Security.Cryptography;
using ExamRosterSystem.Api.Data;
using ExamRosterSystem.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace ExamRosterSystem.Api.Services;

// ============================== Audit trail ==============================

public record AuditPage(List<AuditLog> Items, int Total, int Page, int PageSize);

public class AuditService
{
    private readonly AppDbContext _db;
    public AuditService(AppDbContext db) => _db = db;

    public async Task LogAsync(string user, string role, string action, string? detail, string? method, string? path, int status)
    {
        _db.AuditLogs.Add(new AuditLog
        {
            At = DateTime.UtcNow, UserName = user, Role = role, Action = action, Detail = detail?.Length > 300 ? detail[..300] : detail,
            Method = method, Path = path, StatusCode = status
        });
        await _db.SaveChangesAsync();
    }

    public async Task<AuditPage> ListAsync(string? q, string? role, int page, int size)
    {
        page = Math.Max(1, page); size = Math.Clamp(size, 5, 200);
        var query = _db.AuditLogs.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(role)) query = query.Where(a => a.Role == role);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var s = q.Trim();
            query = query.Where(a => a.UserName.Contains(s) || a.Action.Contains(s) || (a.Detail != null && a.Detail.Contains(s)));
        }
        var total = await query.CountAsync();
        var items = await query.OrderByDescending(a => a.Id).Skip((page - 1) * size).Take(size).ToListAsync();
        return new AuditPage(items, total, page, size);
    }

    /// <summary>Turns a mutating API call into a readable action/detail pair; null = not worth logging.</summary>
    public async Task<(string Action, string? Detail)?> DescribeAsync(string method, string path)
    {
        var p = path.Trim('/').ToLowerInvariant();
        if (p.StartsWith("api/")) p = p[4..];
        var seg = p.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (seg.Length == 0 || seg[0] is "auth" or "notifications") return null;

        string Verb(string noun) => method switch { "POST" => "Created " + noun, "PUT" => "Updated " + noun, "DELETE" => "Deleted " + noun, _ => method + " " + noun };
        string? Id(int i) => seg.Length > i && int.TryParse(seg[i], out var n) ? "#" + n : null;

        switch (seg[0])
        {
            case "roster" when seg.Length >= 3 && int.TryParse(seg[2], out var examId):
            {
                var code = await _db.ExamSchedules.Where(e => e.Id == examId).Select(e => e.Course!.Code).FirstOrDefaultAsync() ?? "#" + examId;
                var act = seg.Length == 3 ? "Cleared roster"
                    : seg[3] switch { "generate" => "Generated roster", "rooms" => "Booked room", "students" => "Assigned seat", "invigilator" => "Assigned invigilator", _ => Verb("roster") };
                return (act, "Exam " + code);
            }
            case "students" when seg.Length >= 3 && seg[2] == "courses": return (method == "DELETE" ? "Removed enrollment" : "Enrolled student", "Student " + Id(1) + ", course " + Id(3));
            case "invigilators" when seg.Length >= 2 && seg[1] == "unavailability": return ("Removed unavailability", Id(2));
            case "invigilators" when seg.Length >= 3 && seg[2] == "unavailability": return ("Recorded unavailability", "Invigilator " + Id(1));
            case "enrollments": return ("Bulk enrollment", null);
            case "admin": return (seg.Length > 1 ? seg[1] switch { "run-tests" => "Ran self-test", "seed" => "Seeded demo data", "reset" => "Reset data", _ => "Admin action" } : "Admin action", null);
            case "me" when seg.Length >= 3 && seg[2] == "unavailability": return (method == "DELETE" ? "Marked available" : "Marked unavailable", null);
            case "me" when seg.Length >= 2 && seg[1] == "password": return ("Changed password", null);
            case "me" when seg.Contains("attendance"): return ("Marked attendance", "Duty " + Id(3));
            case "students": return (Verb("student"), Id(1));
            case "courses": return (Verb("course"), Id(1));
            case "rooms": return (Verb("room"), Id(1));
            case "invigilators": return (Verb("invigilator"), Id(1));
            case "exams":
            {
                string? code = null;
                if (seg.Length > 1 && int.TryParse(seg[1], out var id)) code = await _db.ExamSchedules.Where(e => e.Id == id).Select(e => e.Course!.Code).FirstOrDefaultAsync();
                return (Verb("exam"), code ?? Id(1));
            }
            case "roster" when seg.Length >= 2 && seg[1] == "simulate": return null;
            default: return (Verb(seg[0]), null);
        }
    }
}

// ============================== Notifications ==============================

public record NotificationList(List<Notification> Items, int Unread);

public class NotificationService
{
    private readonly AppDbContext _db;
    public NotificationService(AppDbContext db) => _db = db;

    /// <summary>Rebuilds the notifications of one exam from its current roster (idempotent).</summary>
    public async Task NotifyExamAsync(int examId)
    {
        _db.ChangeTracker.Clear();
        _db.Notifications.RemoveRange(_db.Notifications.Where(n => n.ExamId == examId));
        var exam = await _db.ExamSchedules.AsNoTracking().Include(e => e.Course).FirstOrDefaultAsync(e => e.Id == examId);
        if (exam != null)
        {
            var rooms = await _db.ExamRooms.AsNoTracking().Include(r => r.Room).Where(r => r.ExamScheduleId == examId).ToListAsync();
            var seats = await _db.ExamRosters.AsNoTracking().Where(r => r.ExamScheduleId == examId).ToListAsync();
            var now = DateTime.UtcNow;
            string when = $"{exam.Date:dd MMM yyyy}, {SlotInfo.Time(exam.Slot)}";
            string code = exam.Course!.Code;
            var roomById = rooms.ToDictionary(r => r.Id);

            foreach (var s in seats)
            {
                var r = roomById[s.ExamRoomId];
                _db.Notifications.Add(new Notification
                {
                    Role = Roles.Student, RefId = s.StudentId, ExamId = examId, CreatedAt = now, Title = $"Seat allotted - {code}",
                    Message = $"{code} {exam.Course.Title} on {when}. Room {r.Room!.Name}{(r.Room.Building == null ? "" : ", " + r.Room.Building)}, seat {s.SeatNo}."
                });
            }
            foreach (var r in rooms.Where(x => x.InvigilatorId != null))
            {
                var n = seats.Count(s => s.ExamRoomId == r.Id);
                _db.Notifications.Add(new Notification
                {
                    Role = Roles.Invigilator, RefId = r.InvigilatorId!.Value, ExamId = examId, CreatedAt = now, Title = $"Invigilation duty - {code}",
                    Message = $"{code} on {when}. Room {r.Room!.Name}, {n} student(s)."
                });
            }
            if (rooms.Count > 0)
                _db.Notifications.Add(new Notification
                {
                    Role = Roles.Admin, RefId = 0, ExamId = examId, CreatedAt = now, Title = $"Roster updated - {code}",
                    Message = $"{seats.Count} student(s) seated in {rooms.Count} room(s) for {when}."
                });
        }
        await _db.SaveChangesAsync();
    }

    public async Task<NotificationList> ListAsync(string role, int refId)
    {
        var q = _db.Notifications.AsNoTracking().Where(n => n.Role == role && n.RefId == refId);
        return new NotificationList(await q.OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id).Take(100).ToListAsync(), await q.CountAsync(n => !n.IsRead));
    }

    public async Task MarkReadAsync(string role, int refId, int? id)
    {
        var items = await _db.Notifications.Where(n => n.Role == role && n.RefId == refId && !n.IsRead && (id == null || n.Id == id)).ToListAsync();
        items.ForEach(n => n.IsRead = true);
        await _db.SaveChangesAsync();
    }
}

// ============================== Account: profile & password ==============================

public record Field(string Label, string Value);
public record ProfileView(string Role, string Name, string Username, string? Email, string Subtitle, List<Field> Details, List<Field> Stats);
public record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);

public class AccountService
{
    private readonly AppDbContext _db;
    private readonly IConfiguration _cfg;
    private readonly AuthService _auth;
    public AccountService(AppDbContext db, IConfiguration cfg, AuthService auth) { _db = db; _cfg = cfg; _auth = auth; }

    public async Task<ProfileView> ProfileAsync(string role, int refId)
    {
        if (role == Roles.Student)
        {
            var s = await _db.Students.AsNoTracking().FirstOrDefaultAsync(x => x.Id == refId) ?? throw new NotFoundException("Student not found.");
            var courses = await _db.StudentCourseMappings.CountAsync(m => m.StudentId == refId);
            var seats = await _db.ExamRosters.CountAsync(r => r.StudentId == refId);
            return new ProfileView(role, s.Name, s.RollNo, s.Email, "Student", new() { new("Roll number", s.RollNo), new("Batch", s.Batch ?? "-"), new("E-mail", s.Email ?? "-") },
                new() { new("Courses enrolled", courses.ToString()), new("Exams with seat allotted", seats.ToString()) });
        }
        if (role == Roles.Invigilator)
        {
            var i = await _db.Invigilators.AsNoTracking().FirstOrDefaultAsync(x => x.Id == refId) ?? throw new NotFoundException("Invigilator not found.");
            var duties = await _db.ExamRooms.CountAsync(r => r.InvigilatorId == refId);
            var off = await _db.InvigilatorUnavailabilities.CountAsync(u => u.InvigilatorId == refId);
            return new ProfileView(role, i.Name, i.Email ?? "", i.Email, "Invigilator", new() { new("E-mail", i.Email ?? "-"), new("Department", i.Department ?? "-") },
                new() { new("Duties assigned", duties.ToString()), new("Unavailable slots", off.ToString()) });
        }
        return new ProfileView(role, _cfg["Auth:AdminDisplayName"] ?? "Administrator", _cfg["Auth:AdminUsername"] ?? "admin", null, "Administrator",
            new() { new("Username", _cfg["Auth:AdminUsername"] ?? "admin"), new("Role", "Examination Cell Administrator") },
            new() { new("Students", (await _db.Students.CountAsync()).ToString()), new("Exams scheduled", (await _db.ExamSchedules.CountAsync()).ToString()),
                    new("Rooms", (await _db.Rooms.CountAsync()).ToString()), new("Invigilators", (await _db.Invigilators.CountAsync()).ToString()) });
    }

    public async Task ChangePasswordAsync(string role, int refId, ChangePasswordRequest r)
    {
        var cur = r.CurrentPassword ?? ""; var neu = r.NewPassword ?? "";
        if (!await _auth.PasswordOkAsync(role, refId, cur)) throw new ValidationFailedException("Current password is incorrect.", "WRONG_PASSWORD");
        if (neu.Length < 8 || !neu.Any(char.IsLetter) || !neu.Any(char.IsDigit))
            throw new ValidationFailedException("New password must be at least 8 characters and contain a letter and a digit.", "WEAK_PASSWORD");
        if (neu == cur) throw new ValidationFailedException("New password must differ from the current password.", "SAME_PASSWORD");
        var c = await _db.UserCredentials.FirstOrDefaultAsync(x => x.Role == role && x.RefId == refId);
        if (c == null) _db.UserCredentials.Add(c = new UserCredential { Role = role, RefId = refId });
        c.PasswordHash = AuthService.Hash(neu); c.ChangedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
    }
}

// ============================== Search ==============================

public record SearchHit(string Type, int Id, string Title, string Subtitle, string Page);

public class SearchService
{
    private readonly AppDbContext _db;
    public SearchService(AppDbContext db) => _db = db;

    public async Task<List<SearchHit>> SearchAsync(string? q)
    {
        var s = (q ?? "").Trim();
        if (s.Length < 2) return new();
        var hits = new List<SearchHit>();
        hits.AddRange((await _db.Students.AsNoTracking().Where(x => x.RollNo.Contains(s) || x.Name.Contains(s)).OrderBy(x => x.RollNo).Take(5).ToListAsync())
            .Select(x => new SearchHit("Student", x.Id, x.Name, x.RollNo + (x.Batch == null ? "" : " - " + x.Batch), "students")));
        hits.AddRange((await _db.Courses.AsNoTracking().Where(x => x.Code.Contains(s) || x.Title.Contains(s)).Take(5).ToListAsync())
            .Select(x => new SearchHit("Course", x.Id, x.Code + " " + x.Title, x.Credits + " credits", "courses")));
        hits.AddRange((await _db.Rooms.AsNoTracking().Where(x => x.Name.Contains(s) || (x.Building != null && x.Building.Contains(s))).Take(5).ToListAsync())
            .Select(x => new SearchHit("Room", x.Id, x.Name, $"{x.Building} - capacity {x.Capacity}", "rooms")));
        hits.AddRange((await _db.Invigilators.AsNoTracking().Where(x => x.Name.Contains(s) || (x.Email != null && x.Email.Contains(s)) || (x.Department != null && x.Department.Contains(s))).Take(5).ToListAsync())
            .Select(x => new SearchHit("Invigilator", x.Id, x.Name, x.Email ?? x.Department ?? "", "invigilators")));
        hits.AddRange((await _db.ExamSchedules.AsNoTracking().Include(e => e.Course).Where(e => e.Course!.Code.Contains(s) || e.Course.Title.Contains(s)).Take(5).ToListAsync())
            .Select(x => new SearchHit("Exam", x.Id, x.Course!.Code + " exam", $"{x.Date:dd MMM yyyy} - {x.Slot}", "roster")));
        return hits;
    }
}

// ============================== Conflict analysis ==============================

public record ConflictItem(string Severity, string Code, string Title, string Detail, int? ExamId, string? CourseCode, string? Suggestion);
public record ConflictReport(DateTime GeneratedAt, int ExamsChecked, int Errors, int Warnings, int Infos, List<ConflictItem> Items);

public class ConflictService
{
    private readonly AppDbContext _db;
    public ConflictService(AppDbContext db) => _db = db;

    public async Task<ConflictReport> AnalyseAsync()
    {
        var exams = await _db.ExamSchedules.AsNoTracking().Include(e => e.Course).OrderBy(e => e.Date).ThenBy(e => e.Slot).ToListAsync();
        var enrol = (await _db.StudentCourseMappings.AsNoTracking().Select(m => new { m.CourseId, m.StudentId }).ToListAsync())
            .GroupBy(m => m.CourseId).ToDictionary(g => g.Key, g => g.Select(x => x.StudentId).ToHashSet());
        var rooms = await _db.Rooms.AsNoTracking().ToListAsync();
        var invCount = await _db.Invigilators.CountAsync();
        var examRooms = await _db.ExamRooms.AsNoTracking().Include(r => r.Room).Include(r => r.Invigilator).ToListAsync();
        var seats = (await _db.ExamRosters.AsNoTracking().Select(r => new { r.ExamScheduleId, r.ExamRoomId }).ToListAsync());
        var off = await _db.InvigilatorUnavailabilities.AsNoTracking().ToListAsync();
        var items = new List<ConflictItem>();
        var avail = new Availability(exams, enrol, rooms, examRooms, off, invCount);

        foreach (var e in exams)
        {
            var code = e.Course!.Code; var set = enrol.GetValueOrDefault(e.CourseId) ?? new HashSet<int>();
            var seated = seats.Count(s => s.ExamScheduleId == e.Id);
            var myRooms = examRooms.Where(r => r.ExamScheduleId == e.Id).ToList();
            string when = $"{e.Date:dd MMM yyyy} ({e.Slot})";

            if (set.Count == 0) items.Add(new("Warning", "NO_ENROLLMENT", $"{code} has no enrolled students", $"The exam on {when} has nobody to seat.", e.Id, code, "Enrol students in the course or remove the exam."));

            foreach (var o in exams.Where(o => o.Id > e.Id && o.Date == e.Date && o.Slot == e.Slot))
            {
                var shared = set.Intersect(enrol.GetValueOrDefault(o.CourseId) ?? new()).Count();
                if (shared == 0) continue;
                var alt = avail.Alternatives(o, 3);
                items.Add(new("Error", "STUDENT_CLASH", $"Student clash: {code} and {o.Course!.Code}",
                    $"{shared} student(s) are enrolled in both exams, which are both on {when}.", o.Id, o.Course.Code,
                    alt.Count == 0 ? "No clash-free alternative slot found in the next 14 days." : $"Move {o.Course.Code} to " + string.Join(" or ", alt) + "."));
            }

            if (seated == 0 && myRooms.Count == 0)
            {
                var freeCap = avail.FreeCapacity(e);
                var needRooms = RosterService.PickRooms(rooms.Where(r => !avail.BusyRooms(e).Contains(r.Id)).ToList(), Math.Max(1, Math.Min(set.Count, Math.Max(freeCap, 1)))).Count;
                var freeInv = avail.FreeInvigilators(e);
                if (set.Count > freeCap)
                    items.Add(new("Error", "CAPACITY_SHORTAGE", $"{code}: not enough seats", $"{set.Count} students but only {freeCap} free seats on {when}.", e.Id, code, "Reschedule to " + (avail.Alternatives(e, 2).FirstOrDefault() ?? "another slot") + "."));
                else if (freeInv < needRooms)
                    items.Add(new("Error", "INVIGILATOR_SHORTAGE", $"{code}: not enough invigilators", $"{needRooms} room(s) need cover but only {freeInv} invigilator(s) are free on {when}.", e.Id, code, "Reschedule or remove invigilator unavailability."));
                else if (set.Count > 0)
                    items.Add(new("Warning", "NOT_ALLOCATED", $"{code}: roster not generated", $"{set.Count} student(s) still need seats for {when}.", e.Id, code, "Open Exam Schedule and press Generate."));
            }
            else
            {
                if (seated < set.Count) items.Add(new("Warning", "UNSEATED", $"{code}: {set.Count - seated} student(s) unseated", $"{seated} of {set.Count} enrolled students have a seat.", e.Id, code, "Use Roster Allocation > Assign seat, or regenerate."));
                foreach (var r in myRooms)
                {
                    if (r.InvigilatorId == null) items.Add(new("Warning", "NO_INVIGILATOR", $"{code}: room {r.Room!.Name} has no invigilator", $"Room {r.Room.Name} on {when} is uncovered.", e.Id, code, "Assign an invigilator on the Roster Allocation page."));
                    else if (off.Any(u => u.InvigilatorId == r.InvigilatorId && u.Date == r.Date && u.Slot == r.Slot))
                        items.Add(new("Error", "INVIGILATOR_UNAVAILABLE", $"{code}: {r.Invigilator!.Name} is unavailable", $"Assigned to {r.Room!.Name} on {when} but marked unavailable.", e.Id, code, "Assign a different invigilator."));
                }
                var low = myRooms.Select(r => new { r.Room!.Name, r.Room.Capacity, N = seats.Count(s => s.ExamRoomId == r.Id) }).Where(x => x.N > 0 && 100.0 * x.N / x.Capacity < 40).ToList();
                if (low.Count > 0)
                    items.Add(new("Info", "LOW_UTILIZATION", $"{code}: low room utilization", string.Join(", ", low.Select(x => $"{x.Name} {x.N}/{x.Capacity}")) + ".", e.Id, code, "Try the What-if Simulator to compare room strategies."));
            }
        }

        var order = new Dictionary<string, int> { ["Error"] = 0, ["Warning"] = 1, ["Info"] = 2 };
        items = items.OrderBy(i => order[i.Severity]).ThenBy(i => i.CourseCode).ToList();
        return new ConflictReport(DateTime.UtcNow, exams.Count, items.Count(i => i.Severity == "Error"), items.Count(i => i.Severity == "Warning"), items.Count(i => i.Severity == "Info"), items);
    }

    /// <summary>Slot availability helper (free rooms, free invigilators, clash-free alternative slots).</summary>
    private class Availability
    {
        private readonly List<ExamSchedule> _exams; private readonly Dictionary<int, HashSet<int>> _enrol; private readonly List<Room> _rooms;
        private readonly List<ExamRoom> _er; private readonly List<InvigilatorUnavailability> _off; private readonly int _invCount;
        public Availability(List<ExamSchedule> e, Dictionary<int, HashSet<int>> en, List<Room> r, List<ExamRoom> er, List<InvigilatorUnavailability> off, int inv)
        { _exams = e; _enrol = en; _rooms = r; _er = er; _off = off; _invCount = inv; }

        public HashSet<int> BusyRooms(ExamSchedule e) => BusyRooms(e.Date, e.Slot, e.Id);
        private HashSet<int> BusyRooms(DateOnly d, TimeSlot s, int examId) => _er.Where(x => x.Date == d && x.Slot == s && x.ExamScheduleId != examId).Select(x => x.RoomId).ToHashSet();
        public int FreeCapacity(ExamSchedule e) => FreeCapacity(e.Date, e.Slot, e.Id);
        private int FreeCapacity(DateOnly d, TimeSlot s, int examId) { var b = BusyRooms(d, s, examId); return _rooms.Where(r => !b.Contains(r.Id)).Sum(r => r.Capacity); }
        public int FreeInvigilators(ExamSchedule e) => FreeInvigilators(e.Date, e.Slot, e.Id);
        private int FreeInvigilators(DateOnly d, TimeSlot s, int examId) =>
            _invCount - _er.Where(x => x.Date == d && x.Slot == s && x.ExamScheduleId != examId && x.InvigilatorId != null).Select(x => x.InvigilatorId).Distinct().Count()
                      - _off.Count(u => u.Date == d && u.Slot == s);

        public List<string> Alternatives(ExamSchedule e, int take)
        {
            var mine = _enrol.GetValueOrDefault(e.CourseId) ?? new();
            var start = _exams.Min(x => x.Date);
            var result = new List<(int dist, string text)>();
            for (int day = 0; day < 14; day++)
                foreach (var slot in new[] { TimeSlot.Morning, TimeSlot.Afternoon, TimeSlot.Evening })
                {
                    var d = start.AddDays(day);
                    if (d == e.Date && slot == e.Slot) continue;
                    bool clash = _exams.Any(o => o.Id != e.Id && o.Date == d && o.Slot == slot && mine.Overlaps(_enrol.GetValueOrDefault(o.CourseId) ?? new()));
                    if (clash || FreeCapacity(d, slot, e.Id) < mine.Count) continue;
                    var needRooms = RosterService.PickRooms(_rooms.Where(r => !BusyRooms(d, slot, e.Id).Contains(r.Id)).ToList(), Math.Max(1, mine.Count)).Count;
                    if (FreeInvigilators(d, slot, e.Id) < needRooms) continue;
                    result.Add((Math.Abs(d.DayNumber - e.Date.DayNumber) * 3 + (int)slot, $"{d:dd MMM yyyy} ({slot})"));
                }
            return result.OrderBy(r => r.dist).Take(take).Select(r => r.text).ToList();
        }
    }
}

// ============================== What-if simulation ==============================

public record SimRequest(int? ExamId, int[]? ExcludeRoomIds);
public record SimRoom(string RoomName, int Capacity, int Seats, double UtilizationPercent);
public record SimStrategy(string Name, string Description, bool Feasible, string? Note, List<SimRoom> Rooms, int RoomsUsed, int InvigilatorsNeeded,
    bool InvigilatorsOk, double UtilizationPercent, int SpareSeats, bool CanApply, int[] RoomIds, bool Recommended);
public record SimResult(int ExamId, string CourseCode, int Students, int FreeRooms, int FreeInvigilators, List<SimRoom> Current, double? CurrentUtilization, List<SimStrategy> Strategies);

public class SimulationService
{
    private readonly AppDbContext _db;
    public SimulationService(AppDbContext db) => _db = db;

    public async Task<SimResult> RunAsync(SimRequest req)
    {
        if (req.ExamId == null) throw new ValidationFailedException("ExamId is required.");
        var exam = await _db.ExamSchedules.AsNoTracking().Include(e => e.Course).FirstOrDefaultAsync(e => e.Id == req.ExamId) ?? throw new NotFoundException("Exam not found.");
        int n = await _db.StudentCourseMappings.CountAsync(m => m.CourseId == exam.CourseId);
        var excluded = (req.ExcludeRoomIds ?? Array.Empty<int>()).ToHashSet();
        var busy = await _db.ExamRooms.Where(x => x.Date == exam.Date && x.Slot == exam.Slot && x.ExamScheduleId != exam.Id).Select(x => x.RoomId).ToListAsync();
        var pool = await _db.Rooms.AsNoTracking().Where(r => !busy.Contains(r.Id) && !excluded.Contains(r.Id)).ToListAsync();
        var busyInv = await _db.ExamRooms.Where(x => x.Date == exam.Date && x.Slot == exam.Slot && x.ExamScheduleId != exam.Id && x.InvigilatorId != null).Select(x => x.InvigilatorId).Distinct().CountAsync();
        var offInv = await _db.InvigilatorUnavailabilities.CountAsync(u => u.Date == exam.Date && u.Slot == exam.Slot);
        int freeInv = Math.Max(0, await _db.Invigilators.CountAsync() - busyInv - offInv);

        var cur = await _db.ExamRooms.AsNoTracking().Include(r => r.Room).Where(r => r.ExamScheduleId == exam.Id).ToListAsync();
        var seats = await _db.ExamRosters.Where(r => r.ExamScheduleId == exam.Id).GroupBy(r => r.ExamRoomId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        var current = cur.Select(r => Room(r.Room!, seats.GetValueOrDefault(r.Id))).ToList();
        double? curUtil = current.Count == 0 ? null : Math.Round(100.0 * current.Sum(c => c.Seats) / current.Sum(c => c.Capacity), 2);

        var list = new List<SimStrategy>();
        var byCap = pool.OrderByDescending(r => r.Capacity).ThenBy(r => r.Name).ToList();

        // 1. engine default
        list.Add(Sequential("Best-fit (current engine)", "Smallest room that fits the remainder, otherwise largest first. This is what Generate uses.",
            n, pool.Sum(r => r.Capacity) >= n ? RosterService.PickRooms(pool, n) : new(), freeInv, 1.0, true, n, pool));

        // 2. fewest rooms
        var few = new List<Room>(); int need = n;
        foreach (var r in byCap) { if (need <= 0) break; few.Add(r); need -= r.Capacity; }
        list.Add(Sequential("Fewest rooms", "Largest rooms first: minimum rooms and invigilators.", n, need > 0 ? new() : few, freeInv, 1.0, true, n, pool));

        // 3. balanced load
        int k = Math.Min(byCap.Count, Math.Max(few.Count, 1) + 1);
        var bal = byCap.Take(k).ToList();
        list.Add(Proportional("Balanced load", $"Spread students over {k} rooms in proportion to capacity: shorter queues, easier supervision.", n, bal, freeInv, 1.0, pool));

        // 4. exam-integrity spacing
        var half = new List<Room>(); int need2 = n;
        foreach (var r in byCap) { if (need2 <= 0) break; half.Add(r); need2 -= r.Capacity / 2; }
        list.Add(Proportional("Alternate-seat spacing (50%)", "Fill at most half of every room so neighbouring seats stay empty (anti-malpractice).", n, need2 > 0 ? new() : half, freeInv, 0.5, pool));

        // recommend the best feasible default-style option
        var best = list.Where(s => s.Feasible && s.InvigilatorsOk && s.Name != "Alternate-seat spacing (50%)")
            .OrderByDescending(s => s.UtilizationPercent).ThenBy(s => s.RoomsUsed).FirstOrDefault();
        list = list.Select(s => best != null && s.Name == best.Name ? s with { Recommended = true } : s).ToList();
        return new SimResult(exam.Id, exam.Course!.Code, n, pool.Count, freeInv, current, curUtil, list);
    }

    private static SimRoom Room(Room r, int seats) => new(r.Name, r.Capacity, seats, Math.Round(100.0 * seats / r.Capacity, 2));

    private static SimStrategy Sequential(string name, string desc, int n, List<Room> rooms, int freeInv, double fill, bool canApply, int students, List<Room> pool)
    {
        if (rooms.Count == 0) return Fail(name, desc, $"Free rooms hold only {pool.Sum(r => r.Capacity)} seats for {n} students.");
        int left = n; var sim = new List<SimRoom>();
        foreach (var r in rooms) { var take = Math.Min(left, r.Capacity); sim.Add(Room(r, take)); left -= take; }
        return Build(name, desc, sim, freeInv, canApply, rooms.Select(r => r.Id).ToArray());
    }

    private static SimStrategy Proportional(string name, string desc, int n, List<Room> rooms, int freeInv, double fill, List<Room> pool)
    {
        if (rooms.Count == 0) return Fail(name, desc, $"Not enough free rooms for {n} students at this seating density.");
        var limits = rooms.Select(r => (int)Math.Floor(r.Capacity * fill)).ToList();
        if (limits.Sum() < n) return Fail(name, desc, "Free rooms cannot hold every student at this density.");
        double total = limits.Sum(); var shares = limits.Select(l => (int)Math.Floor(n * l / total)).ToList();
        int rem = n - shares.Sum();
        foreach (var i in Enumerable.Range(0, rooms.Count).OrderByDescending(i => n * limits[i] / total - shares[i]).Take(rem)) shares[i]++;
        var sim = rooms.Select((r, i) => Room(r, shares[i])).ToList();
        return Build(name, desc, sim, freeInv, false, rooms.Select(r => r.Id).ToArray());
    }

    private static SimStrategy Build(string name, string desc, List<SimRoom> sim, int freeInv, bool canApply, int[] ids)
    {
        int cap = sim.Sum(s => s.Capacity), seats = sim.Sum(s => s.Seats);
        return new SimStrategy(name, desc, true, freeInv < sim.Count ? $"Needs {sim.Count} invigilators but only {freeInv} are free." : null, sim, sim.Count, sim.Count,
            freeInv >= sim.Count, Math.Round(100.0 * seats / cap, 2), cap - seats, canApply && freeInv >= sim.Count, ids, false);
    }

    private static SimStrategy Fail(string name, string desc, string note) => new(name, desc, false, note, new(), 0, 0, false, 0, 0, false, Array.Empty<int>(), false);
}
