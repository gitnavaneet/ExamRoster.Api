using ExamRosterSystem.Api.Data;
using ExamRosterSystem.Api.Domain;
using ExamRosterSystem.Api.Dtos;
using Microsoft.EntityFrameworkCore;

namespace ExamRosterSystem.Api.Services;

public static class SlotInfo
{
    public static string Time(TimeSlot s) => s switch
    {
        TimeSlot.Morning => "09:00 - 12:00",
        TimeSlot.Afternoon => "14:00 - 17:00",
        _ => "18:00 - 21:00"
    };
}

/// <summary>Enrollments (StudentCourseMapping) and invigilator availability.</summary>
public class EnrollmentService
{
    private readonly AppDbContext _db;
    public EnrollmentService(AppDbContext db) => _db = db;

    public async Task<List<Course>> CoursesOfStudentAsync(int studentId)
    {
        if (!await _db.Students.AnyAsync(s => s.Id == studentId)) throw new NotFoundException($"Student {studentId} was not found.");
        return await _db.StudentCourseMappings.Where(m => m.StudentId == studentId)
            .Select(m => m.Course!).AsNoTracking().OrderBy(c => c.Code).ToListAsync();
    }

    public async Task<List<Student>> StudentsOfCourseAsync(int courseId)
    {
        if (!await _db.Courses.AnyAsync(c => c.Id == courseId)) throw new NotFoundException($"Course {courseId} was not found.");
        return await _db.StudentCourseMappings.Where(m => m.CourseId == courseId)
            .Select(m => m.Student!).AsNoTracking().OrderBy(s => s.RollNo).ToListAsync();
    }

    public async Task EnrollAsync(int studentId, int courseId)
    {
        if (!await _db.Students.AnyAsync(s => s.Id == studentId))
            throw new ValidationFailedException($"Invalid foreign key: Student {studentId} does not exist.", "INVALID_FK");
        if (!await _db.Courses.AnyAsync(c => c.Id == courseId))
            throw new ValidationFailedException($"Invalid foreign key: Course {courseId} does not exist.", "INVALID_FK");
        if (await _db.StudentCourseMappings.AnyAsync(m => m.StudentId == studentId && m.CourseId == courseId))
            throw new ConflictException("The student is already enrolled in this course.", "DUPLICATE");
        _db.StudentCourseMappings.Add(new StudentCourseMapping { StudentId = studentId, CourseId = courseId });
        await _db.SaveChangesAsync();
    }

    public async Task UnenrollAsync(int studentId, int courseId)
    {
        var m = await _db.StudentCourseMappings.FirstOrDefaultAsync(x => x.StudentId == studentId && x.CourseId == courseId)
            ?? throw new NotFoundException("Enrollment was not found.");
        if (await _db.ExamRosters.AnyAsync(r => r.StudentId == studentId && r.ExamSchedule!.CourseId == courseId))
            throw new ConflictException("The student is already seated for this course's exam. Clear the roster entry first.", "ROSTER_EXISTS");
        _db.StudentCourseMappings.Remove(m);
        await _db.SaveChangesAsync();
    }

    public async Task<object> BulkEnrollAsync(List<BulkEnrollmentItem> items)
    {
        if (items == null || items.Count == 0) throw new ValidationFailedException("At least one enrollment is required.");
        int added = 0, skipped = 0; var errors = new List<string>();
        foreach (var it in items)
        {
            var s = await _db.Students.FirstOrDefaultAsync(x => x.RollNo == it.RollNo);
            var c = await _db.Courses.FirstOrDefaultAsync(x => x.Code == it.CourseCode);
            if (s == null || c == null) { errors.Add($"{it.RollNo}/{it.CourseCode}: unknown " + (s == null ? "student" : "course")); continue; }
            if (await _db.StudentCourseMappings.AnyAsync(m => m.StudentId == s.Id && m.CourseId == c.Id)) { skipped++; continue; }
            _db.StudentCourseMappings.Add(new StudentCourseMapping { StudentId = s.Id, CourseId = c.Id });
            await _db.SaveChangesAsync();
            added++;
        }
        return new { added, skipped, errors };
    }

    public async Task<List<InvigilatorUnavailability>> UnavailabilityAsync(int invigilatorId)
    {
        if (!await _db.Invigilators.AnyAsync(i => i.Id == invigilatorId)) throw new NotFoundException($"Invigilator {invigilatorId} was not found.");
        return await _db.InvigilatorUnavailabilities.AsNoTracking().Where(u => u.InvigilatorId == invigilatorId)
            .OrderBy(u => u.Date).ThenBy(u => u.Slot).ToListAsync();
    }

    public async Task<InvigilatorUnavailability> AddUnavailabilityAsync(int invigilatorId, UnavailabilityRequest r)
    {
        if (!Enum.IsDefined(r.Slot!.Value)) throw new ValidationFailedException("Slot must be Morning, Afternoon or Evening.");
        if (!await _db.Invigilators.AnyAsync(i => i.Id == invigilatorId))
            throw new ValidationFailedException($"Invalid foreign key: Invigilator {invigilatorId} does not exist.", "INVALID_FK");
        if (await _db.InvigilatorUnavailabilities.AnyAsync(u => u.InvigilatorId == invigilatorId && u.Date == r.Date!.Value && u.Slot == r.Slot!.Value))
            throw new ConflictException("This unavailability window is already recorded.", "DUPLICATE");
        if (await _db.ExamRooms.AnyAsync(x => x.InvigilatorId == invigilatorId && x.Date == r.Date!.Value && x.Slot == r.Slot!.Value))
            throw new ConflictException("The invigilator already has a duty in this slot; remove the duty first.", "INVIGILATOR_BOOKED");
        var u = new InvigilatorUnavailability { InvigilatorId = invigilatorId, Date = r.Date!.Value, Slot = r.Slot!.Value, Reason = r.Reason };
        _db.InvigilatorUnavailabilities.Add(u);
        await _db.SaveChangesAsync();
        return u;
    }

    public async Task RemoveUnavailabilityAsync(int id)
    {
        var u = await _db.InvigilatorUnavailabilities.FindAsync(id) ?? throw new NotFoundException($"Unavailability {id} was not found.");
        _db.InvigilatorUnavailabilities.Remove(u);
        await _db.SaveChangesAsync();
    }
}

/// <summary>Exam schedule management with student-clash detection at scheduling time.</summary>
public class ExamService
{
    private readonly AppDbContext _db;
    public ExamService(AppDbContext db) => _db = db;

    public async Task<List<ExamView>> ListAsync()
    {
        var exams = await _db.ExamSchedules.AsNoTracking().Include(e => e.Course).OrderBy(e => e.Date).ThenBy(e => e.Slot).ToListAsync();
        var enrolled = await _db.StudentCourseMappings.GroupBy(m => m.CourseId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        var seated = await _db.ExamRosters.GroupBy(r => r.ExamScheduleId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        var rooms = await _db.ExamRooms.GroupBy(r => r.ExamScheduleId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        return exams.Select(e => ToView(e, enrolled.GetValueOrDefault(e.CourseId), seated.GetValueOrDefault(e.Id), rooms.GetValueOrDefault(e.Id))).ToList();
    }

    public async Task<ExamView> GetAsync(int id) => (await ListAsync()).FirstOrDefault(e => e.Id == id)
        ?? throw new NotFoundException($"Exam {id} was not found.");

    public async Task<ExamView> CreateAsync(ExamRequest r)
    {
        if (!Enum.IsDefined(r.Slot!.Value)) throw new ValidationFailedException("Slot must be Morning, Afternoon or Evening.");
        var course = await _db.Courses.FindAsync(r.CourseId!.Value)
            ?? throw new ValidationFailedException($"Invalid foreign key: Course {r.CourseId} does not exist.", "INVALID_FK");
        if (await _db.ExamSchedules.AnyAsync(e => e.CourseId == course.Id))
            throw new ConflictException($"An exam for course {course.Code} is already scheduled.", "DUPLICATE");
        if (await _db.StudentCourseMappings.CountAsync(m => m.CourseId == course.Id) == 0)
            throw new ValidationFailedException($"Course {course.Code} has no enrolled students; enrol students before scheduling.", "NO_ENROLLMENTS");
        await EnsureNoStudentClash(course.Id, r.Date!.Value, r.Slot!.Value, null);
        var e = new ExamSchedule { CourseId = course.Id, Date = r.Date!.Value, Slot = r.Slot!.Value };
        _db.ExamSchedules.Add(e);
        await _db.SaveChangesAsync();
        return await GetAsync(e.Id);
    }

    public async Task<ExamView> UpdateAsync(int id, ExamRequest r)
    {
        var e = await _db.ExamSchedules.FindAsync(id) ?? throw new NotFoundException($"Exam {id} was not found.");
        if (!Enum.IsDefined(r.Slot!.Value)) throw new ValidationFailedException("Slot must be Morning, Afternoon or Evening.");
        if (r.CourseId != e.CourseId) throw new ValidationFailedException("The course of an exam cannot be changed; delete and recreate it.");
        if (await _db.ExamRooms.AnyAsync(x => x.ExamScheduleId == id))
            throw new ConflictException("Rooms or seats are already allocated for this exam. Clear the roster before changing its date/slot.", "ROSTER_EXISTS");
        await EnsureNoStudentClash(e.CourseId, r.Date!.Value, r.Slot!.Value, id);
        e.Date = r.Date!.Value; e.Slot = r.Slot!.Value;
        await _db.SaveChangesAsync();
        return await GetAsync(id);
    }

    public async Task DeleteAsync(int id)
    {
        var e = await _db.ExamSchedules.FindAsync(id) ?? throw new NotFoundException($"Exam {id} was not found.");
        await using var tx = await _db.Database.BeginTransactionAsync();
        _db.ExamRosters.RemoveRange(_db.ExamRosters.Where(r => r.ExamScheduleId == id));
        _db.ExamRooms.RemoveRange(_db.ExamRooms.Where(r => r.ExamScheduleId == id));
        _db.ExamSchedules.Remove(e);
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    private async Task EnsureNoStudentClash(int courseId, DateOnly date, TimeSlot slot, int? excludeExamId)
    {
        var clashing = await (
            from a in _db.StudentCourseMappings.Where(m => m.CourseId == courseId)
            join b in _db.StudentCourseMappings on a.StudentId equals b.StudentId
            join ex in _db.ExamSchedules on b.CourseId equals ex.CourseId
            where b.CourseId != courseId && ex.Date == date && ex.Slot == slot && (excludeExamId == null || ex.Id != excludeExamId)
            select new { a.Student!.RollNo, ex.Course!.Code }).Distinct().Take(10).ToListAsync();
        if (clashing.Count > 0)
            throw new ConflictException(
                $"Student clash: {clashing.Count}+ student(s) are enrolled in another exam on {date:yyyy-MM-dd} ({slot}). e.g. " +
                string.Join(", ", clashing.Take(3).Select(c => $"{c.RollNo} (also {c.Code})")),
                "STUDENT_CLASH", clashing);
    }

    private static ExamView ToView(ExamSchedule e, int enrolled, int seated, int rooms) => new(
        e.Id, e.CourseId, e.Course!.Code, e.Course.Title, e.Date, e.Slot, SlotInfo.Time(e.Slot), enrolled, seated, rooms,
        seated == 0 ? "Pending" : seated >= enrolled ? "Allocated" : "Partial");
}
