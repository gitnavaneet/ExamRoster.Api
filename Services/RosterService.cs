using ExamRosterSystem.Api.Data;
using ExamRosterSystem.Api.Domain;
using ExamRosterSystem.Api.Dtos;
using Microsoft.EntityFrameworkCore;

namespace ExamRosterSystem.Api.Services;

/// <summary>
/// Conflict validation engine + roster allocation service.
/// Hard constraints: room capacity, student non-overlap, invigilator non-overlap, room non-overlap.
/// Unique indexes in the database act as a second safeguard.
/// </summary>
public class RosterService
{
    private readonly AppDbContext _db;
    public RosterService(AppDbContext db) => _db = db;

    // ---------- automated allocation ----------

    public async Task<GenerateResult> GenerateAsync(int examId, GenerateRequest? req)
    {
        req ??= new GenerateRequest(null);
        var exam = await LoadExam(examId);

        var existing = await _db.ExamRosters.CountAsync(r => r.ExamScheduleId == examId);
        if (existing > 0 && !req.Regenerate)
            return new GenerateResult(true, $"Roster already generated ({existing} seats). No duplicate rows were created; use regenerate=true to rebuild.",
                await GetRosterAsync(examId));

        var students = await _db.StudentCourseMappings.Where(m => m.CourseId == exam.CourseId)
            .Select(m => m.Student!).AsNoTracking().OrderBy(s => s.RollNo).ToListAsync();
        if (students.Count == 0) throw new ValidationFailedException("The course has no enrolled students.", "NO_ENROLLMENTS");

        await using var tx = await _db.Database.BeginTransactionAsync();
        await ClearInternal(examId);

        await EnsureNoStudentClashes(exam, students.Select(s => s.Id).ToList());

        // --- rooms ---
        var busyRoomIds = await _db.ExamRooms.Where(x => x.Date == exam.Date && x.Slot == exam.Slot && x.ExamScheduleId != examId)
            .Select(x => x.RoomId).ToListAsync();
        List<Room> chosen;
        if (req.RoomIds is { Length: > 0 })
        {
            var ids = req.RoomIds.Distinct().ToList();
            var found = await _db.Rooms.Where(r => ids.Contains(r.Id)).ToListAsync();
            var missing = ids.Except(found.Select(f => f.Id)).ToList();
            if (missing.Count > 0) throw new ValidationFailedException($"Invalid foreign key: Room(s) {string.Join(", ", missing)} do not exist.", "INVALID_FK");
            var clash = found.Where(r => busyRoomIds.Contains(r.Id)).ToList();
            if (clash.Count > 0) throw new ConflictException($"Room clash: {string.Join(", ", clash.Select(c => c.Name))} already booked on {exam.Date:yyyy-MM-dd} ({exam.Slot}).", "ROOM_CLASH");
            var total = found.Sum(r => r.Capacity);
            if (total < students.Count) throw new ConflictException($"Room capacity overflow: {students.Count} students but the selected rooms seat only {total}.", "CAPACITY_OVERFLOW", new { students = students.Count, capacity = total });
            chosen = found.OrderByDescending(r => r.Capacity).ThenBy(r => r.Name).ToList();
            // drop unnecessary trailing rooms
            var need = students.Count; var keep = new List<Room>();
            foreach (var r in chosen) { if (need <= 0) break; keep.Add(r); need -= r.Capacity; }
            chosen = keep;
        }
        else
        {
            var pool = await _db.Rooms.Where(r => !busyRoomIds.Contains(r.Id)).AsNoTracking().ToListAsync();
            var total = pool.Sum(r => r.Capacity);
            if (total < students.Count)
                throw new ConflictException($"Room capacity overflow: {students.Count} students but only {total} seats are free on {exam.Date:yyyy-MM-dd} ({exam.Slot}). Reschedule the slot.", "CAPACITY_OVERFLOW", new { students = students.Count, capacity = total });
            chosen = PickRooms(pool, students.Count);
        }

        // --- invigilators ---
        var invigilators = await FreeInvigilators(exam.Date, exam.Slot, examId);
        if (invigilators.Count < chosen.Count)
            throw new ConflictException($"Not enough available invigilators: {chosen.Count} rooms need cover but only {invigilators.Count} invigilators are free on {exam.Date:yyyy-MM-dd} ({exam.Slot}).", "INVIGILATOR_SHORTAGE");

        // --- commit ---
        int idx = 0;
        for (int i = 0; i < chosen.Count; i++)
        {
            var er = new ExamRoom { ExamScheduleId = examId, RoomId = chosen[i].Id, InvigilatorId = invigilators[i].Id, Date = exam.Date, Slot = exam.Slot };
            _db.ExamRooms.Add(er);
            int seat = 1;
            while (seat <= chosen[i].Capacity && idx < students.Count)
                er.Rosters.Add(new ExamRoster { ExamScheduleId = examId, StudentId = students[idx++].Id, SeatNo = seat++, Date = exam.Date, Slot = exam.Slot });
        }
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        return new GenerateResult(false, $"Roster generated: {students.Count} students seated in {chosen.Count} room(s).", await GetRosterAsync(examId));
    }

    // best-fit: smallest single room that fits the remainder, otherwise largest first
    public static List<Room> PickRooms(List<Room> pool, int students)
    {
        var rooms = pool.OrderBy(r => r.Capacity).ThenBy(r => r.Name).ToList();
        var chosen = new List<Room>(); int remaining = students;
        while (remaining > 0)
        {
            var fit = rooms.FirstOrDefault(r => r.Capacity >= remaining) ?? rooms.Last();
            chosen.Add(fit); rooms.Remove(fit); remaining -= fit.Capacity;
        }
        return chosen.OrderByDescending(r => r.Capacity).ThenBy(r => r.Name).ToList();
    }

    private async Task<List<Invigilator>> FreeInvigilators(DateOnly date, TimeSlot slot, int examId)
    {
        var busy = await _db.ExamRooms.Where(x => x.Date == date && x.Slot == slot && x.ExamScheduleId != examId && x.InvigilatorId != null)
            .Select(x => x.InvigilatorId!.Value).ToListAsync();
        var off = await _db.InvigilatorUnavailabilities.Where(u => u.Date == date && u.Slot == slot).Select(u => u.InvigilatorId).ToListAsync();
        var duty = await _db.ExamRooms.Where(x => x.InvigilatorId != null).GroupBy(x => x.InvigilatorId!.Value)
            .Select(g => new { Id = g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Id, x => x.N);
        var all = await _db.Invigilators.AsNoTracking().ToListAsync();
        return all.Where(i => !busy.Contains(i.Id) && !off.Contains(i.Id))
            .OrderBy(i => duty.GetValueOrDefault(i.Id)).ThenBy(i => i.Id).ToList(); // fair duty distribution
    }

    private async Task EnsureNoStudentClashes(ExamSchedule exam, List<int> studentIds)
    {
        var clash = await _db.ExamRosters.Where(r => r.Date == exam.Date && r.Slot == exam.Slot && r.ExamScheduleId != exam.Id && studentIds.Contains(r.StudentId))
            .Select(r => r.Student!.RollNo).Distinct().Take(5).ToListAsync();
        if (clash.Count > 0)
            throw new ConflictException($"Student clash: {string.Join(", ", clash)} already seated in another exam on {exam.Date:yyyy-MM-dd} ({exam.Slot}).", "STUDENT_CLASH", clash);
    }

    // ---------- manual operations ----------

    public async Task<RosterView> BookRoomAsync(int examId, BookRoomRequest r)
    {
        var exam = await LoadExam(examId);
        var room = await _db.Rooms.FindAsync(r.RoomId!.Value) ?? throw new ValidationFailedException($"Invalid foreign key: Room {r.RoomId} does not exist.", "INVALID_FK");
        if (await _db.ExamRooms.AnyAsync(x => x.ExamScheduleId == examId && x.RoomId == room.Id))
            throw new ConflictException($"Room {room.Name} is already booked for this exam.", "DUPLICATE");
        var other = await _db.ExamRooms.Where(x => x.RoomId == room.Id && x.Date == exam.Date && x.Slot == exam.Slot).Select(x => x.ExamSchedule!.Course!.Code).FirstOrDefaultAsync();
        if (other != null)
            throw new ConflictException($"Room clash: {room.Name} is already booked for {other} on {exam.Date:yyyy-MM-dd} ({exam.Slot}).", "ROOM_CLASH");
        if (r.InvigilatorId != null) await ValidateInvigilator(r.InvigilatorId.Value, exam, examId);
        _db.ExamRooms.Add(new ExamRoom { ExamScheduleId = examId, RoomId = room.Id, InvigilatorId = r.InvigilatorId, Date = exam.Date, Slot = exam.Slot });
        await SaveGuarded();
        return await GetRosterAsync(examId);
    }

    public async Task<RosterView> AssignInvigilatorAsync(int examId, AssignInvigilatorRequest r)
    {
        var exam = await LoadExam(examId);
        var er = await _db.ExamRooms.FirstOrDefaultAsync(x => x.ExamScheduleId == examId && x.RoomId == r.RoomId!.Value)
            ?? throw new ValidationFailedException("The room is not booked for this exam. Book the room first.", "ROOM_NOT_BOOKED");
        await ValidateInvigilator(r.InvigilatorId!.Value, exam, examId, er.Id);
        er.InvigilatorId = r.InvigilatorId;
        await SaveGuarded();
        return await GetRosterAsync(examId);
    }

    private async Task ValidateInvigilator(int invigilatorId, ExamSchedule exam, int examId, int? ignoreExamRoomId = null)
    {
        var inv = await _db.Invigilators.FindAsync(invigilatorId) ?? throw new ValidationFailedException($"Invalid foreign key: Invigilator {invigilatorId} does not exist.", "INVALID_FK");
        if (await _db.InvigilatorUnavailabilities.AnyAsync(u => u.InvigilatorId == invigilatorId && u.Date == exam.Date && u.Slot == exam.Slot))
            throw new ConflictException($"{inv.Name} is marked unavailable on {exam.Date:yyyy-MM-dd} ({exam.Slot}).", "INVIGILATOR_UNAVAILABLE");
        var booked = await _db.ExamRooms.Where(x => x.InvigilatorId == invigilatorId && x.Date == exam.Date && x.Slot == exam.Slot && x.Id != ignoreExamRoomId)
            .Select(x => x.Room!.Name).FirstOrDefaultAsync();
        if (booked != null)
            throw new ConflictException($"Invigilator double-booking: {inv.Name} is already assigned to room {booked} on {exam.Date:yyyy-MM-dd} ({exam.Slot}).", "INVIGILATOR_CLASH");
    }

    public async Task<RosterView> AssignStudentAsync(int examId, AssignStudentRequest r)
    {
        var exam = await LoadExam(examId);
        var student = await _db.Students.FindAsync(r.StudentId!.Value) ?? throw new ValidationFailedException($"Invalid foreign key: Student {r.StudentId} does not exist.", "INVALID_FK");
        var er = await _db.ExamRooms.Include(x => x.Room).FirstOrDefaultAsync(x => x.ExamScheduleId == examId && x.RoomId == r.RoomId!.Value)
            ?? throw new ValidationFailedException("The room is not booked for this exam. Book the room first.", "ROOM_NOT_BOOKED");
        if (!await _db.StudentCourseMappings.AnyAsync(m => m.StudentId == student.Id && m.CourseId == exam.CourseId))
            throw new ValidationFailedException($"{student.RollNo} is not enrolled in this exam's course.", "NOT_ENROLLED");
        if (await _db.ExamRosters.AnyAsync(x => x.ExamScheduleId == examId && x.StudentId == student.Id))
            throw new ConflictException($"{student.RollNo} already has a seat for this exam (duplicate request ignored).", "DUPLICATE");
        var clash = await _db.ExamRosters.Where(x => x.StudentId == student.Id && x.Date == exam.Date && x.Slot == exam.Slot)
            .Select(x => x.ExamSchedule!.Course!.Code).FirstOrDefaultAsync();
        if (clash != null)
            throw new ConflictException($"Student clash: {student.RollNo} already sits {clash} on {exam.Date:yyyy-MM-dd} ({exam.Slot}).", "STUDENT_CLASH");
        var used = await _db.ExamRosters.Where(x => x.ExamRoomId == er.Id).Select(x => x.SeatNo).ToListAsync();
        if (used.Count >= er.Room!.Capacity)
            throw new ConflictException($"Room capacity overflow: {er.Room.Name} is full ({er.Room.Capacity}/{er.Room.Capacity}).", "CAPACITY_OVERFLOW");
        int seat = Enumerable.Range(1, er.Room.Capacity).First(s => !used.Contains(s));
        _db.ExamRosters.Add(new ExamRoster { ExamScheduleId = examId, ExamRoomId = er.Id, StudentId = student.Id, SeatNo = seat, Date = exam.Date, Slot = exam.Slot });
        await SaveGuarded();
        return await GetRosterAsync(examId);
    }

    public async Task ClearAsync(int examId)
    {
        await LoadExam(examId);
        await using var tx = await _db.Database.BeginTransactionAsync();
        await ClearInternal(examId);
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    private async Task ClearInternal(int examId)
    {
        _db.ExamRosters.RemoveRange(_db.ExamRosters.Where(r => r.ExamScheduleId == examId));
        _db.ExamRooms.RemoveRange(_db.ExamRooms.Where(r => r.ExamScheduleId == examId));
        await _db.SaveChangesAsync();
    }

    private async Task SaveGuarded()
    {
        try { await _db.SaveChangesAsync(); }
        catch (DbUpdateException ex) when (ex.InnerException?.Message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase) == true
                                           || ex.InnerException?.Message.Contains("duplicate", StringComparison.OrdinalIgnoreCase) == true)
        {
            throw new ConflictException("Blocked by a database uniqueness constraint (room, student, seat or invigilator already booked).", "DB_CONSTRAINT");
        }
    }

    private async Task<ExamSchedule> LoadExam(int id) =>
        await _db.ExamSchedules.Include(e => e.Course).FirstOrDefaultAsync(e => e.Id == id) ?? throw new NotFoundException($"Exam {id} was not found.");

    // ---------- read ----------

    public async Task<RosterView> GetRosterAsync(int examId)
    {
        var exam = await LoadExam(examId);
        _db.ChangeTracker.Clear();
        var enrolled = await _db.StudentCourseMappings.CountAsync(m => m.CourseId == exam.CourseId);
        var rooms = await _db.ExamRooms.AsNoTracking().Where(x => x.ExamScheduleId == examId)
            .Include(x => x.Room).Include(x => x.Invigilator).OrderByDescending(x => x.Room!.Capacity).ThenBy(x => x.Room!.Name).ToListAsync();
        var seats = await _db.ExamRosters.AsNoTracking().Where(x => x.ExamScheduleId == examId).Include(x => x.Student).OrderBy(x => x.SeatNo).ToListAsync();
        var views = rooms.Select(er =>
        {
            var s = seats.Where(x => x.ExamRoomId == er.Id).Select(x => new SeatView(x.SeatNo, x.StudentId, x.Student!.RollNo, x.Student.Name)).ToList();
            return new RoomRosterView(er.Id, er.RoomId, er.Room!.Name, er.Room.Building, er.Room.Capacity, s.Count,
                Math.Round(100.0 * s.Count / er.Room.Capacity, 2), er.InvigilatorId, er.Invigilator?.Name, s);
        }).ToList();
        return new RosterView(exam.Id, exam.Course!.Code, exam.Course.Title, exam.Date, exam.Slot, SlotInfo.Time(exam.Slot),
            enrolled, seats.Count, views);
    }
}
