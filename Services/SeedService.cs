using ExamRosterSystem.Api.Data;
using ExamRosterSystem.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace ExamRosterSystem.Api.Services;

/// <summary>Sequential master-data seeding: masters first, then mappings, then schedules (FK order).</summary>
public class SeedService
{
    private readonly AppDbContext _db;
    public SeedService(AppDbContext db) => _db = db;

    private static readonly string[] First = { "Aarav", "Vivaan", "Aditya", "Ishaan", "Arjun", "Sai", "Krishna", "Rohan", "Karan", "Neel", "Ananya", "Diya", "Isha", "Kavya", "Meera", "Priya", "Riya", "Sneha", "Tanvi", "Zara" };
    private static readonly string[] Last = { "Sharma", "Verma", "Gupta", "Singh", "Yadav", "Patel", "Reddy", "Nair", "Iyer", "Mishra", "Joshi", "Kapoor" };

    public async Task ResetAsync()
    {
        await using var tx = await _db.Database.BeginTransactionAsync();
        _db.AttendanceRecords.RemoveRange(_db.AttendanceRecords);
        _db.Notifications.RemoveRange(_db.Notifications);
        _db.UserCredentials.RemoveRange(_db.UserCredentials);
        _db.ExamRosters.RemoveRange(_db.ExamRosters);
        await _db.SaveChangesAsync();
        _db.ExamRooms.RemoveRange(_db.ExamRooms);
        _db.ExamSchedules.RemoveRange(_db.ExamSchedules);
        _db.InvigilatorUnavailabilities.RemoveRange(_db.InvigilatorUnavailabilities);
        _db.StudentCourseMappings.RemoveRange(_db.StudentCourseMappings);
        await _db.SaveChangesAsync();
        _db.Students.RemoveRange(_db.Students);
        _db.Courses.RemoveRange(_db.Courses);
        _db.Rooms.RemoveRange(_db.Rooms);
        _db.Invigilators.RemoveRange(_db.Invigilators);
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        _db.ChangeTracker.Clear();
    }

    public async Task<List<string>> SeedDemoAsync(bool generateRosters)
    {
        if (await _db.Students.AnyAsync() || await _db.Courses.AnyAsync() || await _db.Rooms.AnyAsync())
            throw new ConflictException("Database already contains master data. Use reset first.", "NOT_EMPTY");
        var log = new List<string>();
        await using var tx = await _db.Database.BeginTransactionAsync();

        // 1. master tables
        var courses = new[]
        {
            ("SS101", "Software Architecture"), ("SS102", "Distributed Systems"), ("SS103", "Cloud Computing"),
            ("SS104", "Database Engineering"), ("SS105", "DevOps & Automation"), ("SS106", "Software Testing")
        }.Select(c => new Course { Code = c.Item1, Title = c.Item2, Credits = 4 }).ToList();
        _db.Courses.AddRange(courses); await _db.SaveChangesAsync(); log.Add($"[1/7] Courses seeded: {courses.Count}");

        var students = Enumerable.Range(1, 180).Select(i => new Student
        {
            RollNo = $"2022WB{15000 + i}",
            Name = $"{First[i % First.Length]} {Last[(i * 7) % Last.Length]}",
            Email = $"student{i}@bits-demo.ac.in",
            Batch = i <= 90 ? "2022-A" : "2022-B"
        }).ToList();
        _db.Students.AddRange(students); await _db.SaveChangesAsync(); log.Add($"[2/7] Students seeded: {students.Count}");

        var rooms = new[] { ("LH-101", "Main Block", 30), ("LH-102", "Main Block", 40), ("LH-201", "Main Block", 40), ("LH-202", "Annex", 60), ("AUD-1", "Annex", 80) }
            .Select(r => new Room { Name = r.Item1, Building = r.Item2, Capacity = r.Item3 }).ToList();
        _db.Rooms.AddRange(rooms); await _db.SaveChangesAsync(); log.Add($"[3/7] Rooms seeded: {rooms.Count} (total capacity {rooms.Sum(r => r.Capacity)})");

        var depts = new[] { "Computer Science", "Information Systems", "Mathematics" };
        var invs = new[] { "Dr. Roshni Menon", "Prof. Neelam Rao", "Dr. Amit Kulkarni", "Prof. Sunita Desai", "Dr. Rakesh Pillai", "Prof. Anil Bhatt", "Dr. Farah Khan", "Prof. Vikram Chauhan" }
            .Select((n, i) => new Invigilator { Name = n, Email = $"faculty{i + 1}@bits-demo.ac.in", Department = depts[i % depts.Length] }).ToList();
        _db.Invigilators.AddRange(invs); await _db.SaveChangesAsync(); log.Add($"[4/7] Invigilators seeded: {invs.Count}");

        // 2. dependent mapping table
        var maps = new List<StudentCourseMapping>();
        for (int i = 0; i < students.Count; i++)
            for (int k = 0; k < 3; k++)
                maps.Add(new StudentCourseMapping { StudentId = students[i].Id, CourseId = courses[(i + k * 2) % courses.Count].Id });
        _db.StudentCourseMappings.AddRange(maps); await _db.SaveChangesAsync(); log.Add($"[5/7] StudentCourseMapping seeded: {maps.Count} enrollments");

        // 3. availability + schedules (6 distinct date/slot pairs -> no student can clash)
        var start = DateOnly.FromDateTime(DateTime.Today.AddDays(14));
        while (start.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) start = start.AddDays(1);
        _db.InvigilatorUnavailabilities.Add(new InvigilatorUnavailability { InvigilatorId = invs[0].Id, Date = start, Slot = TimeSlot.Morning, Reason = "Approved leave" });
        await _db.SaveChangesAsync();

        var pairs = new List<(DateOnly, TimeSlot)>();
        var d = start;
        for (int day = 0; day < 3; day++)
        {
            pairs.Add((d, TimeSlot.Morning)); pairs.Add((d, TimeSlot.Afternoon));
            d = d.AddDays(1); while (d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) d = d.AddDays(1);
        }
        for (int i = 0; i < courses.Count; i++)
            _db.ExamSchedules.Add(new ExamSchedule { CourseId = courses[i].Id, Date = pairs[i].Item1, Slot = pairs[i].Item2 });
        await _db.SaveChangesAsync(); log.Add($"[6/7] ExamSchedules seeded: {courses.Count}");
        await tx.CommitAsync();

        if (generateRosters)
        {
            var rs = new RosterService(_db);
            foreach (var e in await _db.ExamSchedules.AsNoTracking().OrderBy(e => e.Id).ToListAsync())
                await rs.GenerateAsync(e.Id, null);
            log.Add("[7/7] Rosters generated for all exams");
        }
        else log.Add("[7/7] Rosters left empty - generate them from the Exams page");
        return log;
    }
}
