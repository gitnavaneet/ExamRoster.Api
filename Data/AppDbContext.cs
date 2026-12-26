using ExamRosterSystem.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace ExamRosterSystem.Api.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<Student> Students => Set<Student>();
    public DbSet<Course> Courses => Set<Course>();
    public DbSet<StudentCourseMapping> StudentCourseMappings => Set<StudentCourseMapping>();
    public DbSet<Room> Rooms => Set<Room>();
    public DbSet<Invigilator> Invigilators => Set<Invigilator>();
    public DbSet<InvigilatorUnavailability> InvigilatorUnavailabilities => Set<InvigilatorUnavailability>();
    public DbSet<ExamSchedule> ExamSchedules => Set<ExamSchedule>();
    public DbSet<ExamRoom> ExamRooms => Set<ExamRoom>();
    public DbSet<ExamRoster> ExamRosters => Set<ExamRoster>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<AttendanceRecord> AttendanceRecords => Set<AttendanceRecord>();
    public DbSet<UserCredential> UserCredentials => Set<UserCredential>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<AuditLog>().HasIndex(x => x.At);
        b.Entity<Notification>().HasIndex(x => new { x.Role, x.RefId });
        b.Entity<AttendanceRecord>().HasIndex(x => new { x.ExamRoomId, x.StudentId }).IsUnique();
        b.Entity<AttendanceRecord>().HasOne<ExamRoom>().WithMany().HasForeignKey(x => x.ExamRoomId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<UserCredential>().HasIndex(x => new { x.Role, x.RefId }).IsUnique();

        b.Entity<Student>().HasIndex(x => x.RollNo).IsUnique();
        b.Entity<Course>().HasIndex(x => x.Code).IsUnique();
        b.Entity<Room>().HasIndex(x => x.Name).IsUnique();
        b.Entity<Invigilator>().HasIndex(x => x.Email).IsUnique();

        b.Entity<StudentCourseMapping>(e =>
        {
            e.HasIndex(x => new { x.StudentId, x.CourseId }).IsUnique();
            e.HasOne(x => x.Student).WithMany(s => s.Enrollments).HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Course).WithMany(c => c.Enrollments).HasForeignKey(x => x.CourseId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<InvigilatorUnavailability>(e =>
        {
            e.HasIndex(x => new { x.InvigilatorId, x.Date, x.Slot }).IsUnique();
            e.HasOne(x => x.Invigilator).WithMany().HasForeignKey(x => x.InvigilatorId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ExamSchedule>(e =>
        {
            e.HasIndex(x => x.CourseId).IsUnique(); // one exam sitting per course
            e.HasOne(x => x.Course).WithMany().HasForeignKey(x => x.CourseId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<ExamRoom>(e =>
        {
            e.HasIndex(x => new { x.RoomId, x.Date, x.Slot }).IsUnique();            // room clash safeguard
            e.HasIndex(x => new { x.ExamScheduleId, x.RoomId }).IsUnique();
            e.HasIndex(x => new { x.InvigilatorId, x.Date, x.Slot }).IsUnique();     // invigilator double-booking safeguard
            e.HasOne(x => x.ExamSchedule).WithMany().HasForeignKey(x => x.ExamScheduleId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Room).WithMany().HasForeignKey(x => x.RoomId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Invigilator).WithMany().HasForeignKey(x => x.InvigilatorId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<ExamRoster>(e =>
        {
            e.HasIndex(x => new { x.ExamScheduleId, x.StudentId }).IsUnique();       // idempotency
            e.HasIndex(x => new { x.StudentId, x.Date, x.Slot }).IsUnique();         // student clash safeguard
            e.HasIndex(x => new { x.ExamRoomId, x.SeatNo }).IsUnique();              // seat uniqueness
            e.HasOne(x => x.ExamSchedule).WithMany().HasForeignKey(x => x.ExamScheduleId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.ExamRoom).WithMany(r => r.Rosters).HasForeignKey(x => x.ExamRoomId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
