using ExamRosterSystem.Api.Data;
using ExamRosterSystem.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace ExamRosterSystem.Api.Services;

public record StudentProfile(int Id, string RollNo, string Name, string? Email, string? Batch);
public record MyExam(int ExamId, string CourseCode, string CourseTitle, DateOnly Date, string Slot, string Time,
    string? Room, string? Building, int? SeatNo, string? Invigilator, string Status);
public record MyDuty(int ExamRoomId, int ExamId, string CourseCode, string CourseTitle, DateOnly Date, string Slot, string Time,
    string Room, string? Building, int Capacity, int Students);
public record AttendanceRow(int StudentId, int SeatNo, string RollNo, string Name, string? Batch, string Status);
public record DutyRoster(MyDuty Duty, List<AttendanceRow> Students);
public record MarkRequest(int? StudentId, string? Status);
public record AttendanceSummaryRow(int ExamRoomId, string CourseCode, DateOnly Date, string Slot, string Room, string? Invigilator, int Total, int Present, int Absent, int Pending);

/// <summary>Self-service views for the Student and Invigilator roles; every query is scoped to the signed-in user.</summary>
public class PortalService
{
    private readonly AppDbContext _db;
    public PortalService(AppDbContext db) => _db = db;

    public async Task<StudentProfile> StudentProfileAsync(int id)
    {
        var s = await _db.Students.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) ?? throw new NotFoundException("Student not found.");
        return new StudentProfile(s.Id, s.RollNo, s.Name, s.Email, s.Batch);
    }

    public async Task<List<MyExam>> StudentExamsAsync(int studentId)
    {
        var courseIds = await _db.StudentCourseMappings.Where(m => m.StudentId == studentId).Select(m => m.CourseId).ToListAsync();
        var exams = await _db.ExamSchedules.AsNoTracking().Include(e => e.Course).Where(e => courseIds.Contains(e.CourseId)).ToListAsync();
        var seats = await _db.ExamRosters.AsNoTracking().Include(r => r.ExamRoom!.Room).Include(r => r.ExamRoom!.Invigilator)
            .Where(r => r.StudentId == studentId).ToDictionaryAsync(r => r.ExamScheduleId);
        return exams.OrderBy(e => e.Date).ThenBy(e => e.Slot).Select(e =>
        {
            seats.TryGetValue(e.Id, out var r);
            return new MyExam(e.Id, e.Course!.Code, e.Course.Title, e.Date, e.Slot.ToString(), SlotInfo.Time(e.Slot),
                r?.ExamRoom?.Room?.Name, r?.ExamRoom?.Room?.Building, r?.SeatNo, r?.ExamRoom?.Invigilator?.Name,
                r == null ? "Seat not yet allotted" : "Allotted");
        }).ToList();
    }

    public async Task<List<MyDuty>> InvigilatorDutiesAsync(int invigilatorId)
    {
        var rooms = await _db.ExamRooms.AsNoTracking().Include(x => x.Room).Include(x => x.ExamSchedule!.Course)
            .Where(x => x.InvigilatorId == invigilatorId).ToListAsync();
        var ids = rooms.Select(x => x.Id).ToList();
        var counts = await _db.ExamRosters.Where(r => ids.Contains(r.ExamRoomId)).GroupBy(r => r.ExamRoomId)
            .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        return rooms.OrderBy(x => x.Date).ThenBy(x => x.Slot).Select(x => ToDuty(x, counts.GetValueOrDefault(x.Id))).ToList();
    }

    public async Task<DutyRoster> DutyRosterAsync(int invigilatorId, int examRoomId)
    {
        var er = await _db.ExamRooms.AsNoTracking().Include(x => x.Room).Include(x => x.ExamSchedule!.Course)
            .FirstOrDefaultAsync(x => x.Id == examRoomId && x.InvigilatorId == invigilatorId)
            ?? throw new NotFoundException("Duty not found.");
        var marks = await _db.AttendanceRecords.AsNoTracking().Where(a => a.ExamRoomId == examRoomId).ToDictionaryAsync(a => a.StudentId, a => a.Status);
        var rows = await _db.ExamRosters.AsNoTracking().Include(r => r.Student).Where(r => r.ExamRoomId == examRoomId).OrderBy(r => r.SeatNo).ToListAsync();
        var students = rows.Select(r => new AttendanceRow(r.StudentId, r.SeatNo, r.Student!.RollNo, r.Student.Name, r.Student.Batch,
            marks.TryGetValue(r.StudentId, out var st) ? st.ToString() : "Pending")).ToList();
        return new DutyRoster(ToDuty(er, students.Count), students);
    }

    private static AttendanceStatus ParseStatus(string? s) =>
        Enum.TryParse<AttendanceStatus>(s, true, out var v) && Enum.IsDefined(v) ? v
        : throw new ValidationFailedException("Status must be Present or Absent.");

    /// <summary>Marks one student (StudentId set) or the whole room (StudentId null) for a duty owned by this invigilator.</summary>
    public async Task<DutyRoster> MarkAttendanceAsync(int invigilatorId, int examRoomId, MarkRequest req, string markedBy)
    {
        var status = ParseStatus(req.Status);
        var er = await _db.ExamRooms.FirstOrDefaultAsync(x => x.Id == examRoomId && x.InvigilatorId == invigilatorId) ?? throw new NotFoundException("Duty not found.");
        var seated = await _db.ExamRosters.Where(r => r.ExamRoomId == examRoomId).Select(r => r.StudentId).ToListAsync();
        var targets = req.StudentId == null ? seated : seated.Contains(req.StudentId.Value) ? new List<int> { req.StudentId.Value }
            : throw new ValidationFailedException("Student is not seated in this room.");
        var existing = await _db.AttendanceRecords.Where(a => a.ExamRoomId == examRoomId).ToDictionaryAsync(a => a.StudentId);
        foreach (var sid in targets)
        {
            if (!existing.TryGetValue(sid, out var rec)) _db.AttendanceRecords.Add(rec = new AttendanceRecord { ExamRoomId = examRoomId, StudentId = sid });
            rec.Status = status; rec.MarkedAt = DateTime.UtcNow; rec.MarkedBy = markedBy;
        }
        await _db.SaveChangesAsync();
        return await DutyRosterAsync(invigilatorId, examRoomId);
    }

    public async Task<List<AttendanceSummaryRow>> AttendanceSummaryAsync()
    {
        var rooms = await _db.ExamRooms.AsNoTracking().Include(x => x.Room).Include(x => x.Invigilator).Include(x => x.ExamSchedule!.Course).ToListAsync();
        var seats = await _db.ExamRosters.GroupBy(r => r.ExamRoomId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        var marks = (await _db.AttendanceRecords.Select(a => new { a.ExamRoomId, a.Status }).ToListAsync()).GroupBy(a => a.ExamRoomId).ToDictionary(g => g.Key, g => g.ToList());
        return rooms.Where(r => seats.ContainsKey(r.Id)).OrderBy(r => r.Date).ThenBy(r => r.Slot).Select(r =>
        {
            var m = marks.GetValueOrDefault(r.Id) ?? new(); int total = seats[r.Id];
            int p = m.Count(x => x.Status == AttendanceStatus.Present), a = m.Count(x => x.Status == AttendanceStatus.Absent);
            return new AttendanceSummaryRow(r.Id, r.ExamSchedule!.Course!.Code, r.Date, r.Slot.ToString(), r.Room!.Name, r.Invigilator?.Name, total, p, a, Math.Max(0, total - p - a));
        }).ToList();
    }

    private static MyDuty ToDuty(ExamRoom x, int n) => new(x.Id, x.ExamScheduleId, x.ExamSchedule!.Course!.Code, x.ExamSchedule.Course.Title,
        x.Date, x.Slot.ToString(), SlotInfo.Time(x.Slot), x.Room!.Name, x.Room.Building, x.Room.Capacity, n);
}
