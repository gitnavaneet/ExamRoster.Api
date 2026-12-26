using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace ExamRosterSystem.Api.Domain;

public interface IEntity { int Id { get; set; } }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TimeSlot
{
    Morning = 1,    // 09:00 - 12:00
    Afternoon = 2,  // 14:00 - 17:00
    Evening = 3     // 18:00 - 21:00
}

public class Student : IEntity
{
    public int Id { get; set; }
    [Required, MaxLength(30)] public string RollNo { get; set; } = "";
    [Required, MaxLength(100)] public string Name { get; set; } = "";
    [MaxLength(150), EmailAddress] public string? Email { get; set; }
    [MaxLength(60)] public string? Batch { get; set; }
    [JsonIgnore] public List<StudentCourseMapping> Enrollments { get; set; } = new();
}

public class Course : IEntity
{
    public int Id { get; set; }
    [Required, MaxLength(20)] public string Code { get; set; } = "";
    [Required, MaxLength(150)] public string Title { get; set; } = "";
    [Range(1, 10)] public int Credits { get; set; } = 3;
    [JsonIgnore] public List<StudentCourseMapping> Enrollments { get; set; } = new();
}

public class StudentCourseMapping
{
    public int Id { get; set; }
    public int StudentId { get; set; }
    public int CourseId { get; set; }
    [JsonIgnore] public Student? Student { get; set; }
    [JsonIgnore] public Course? Course { get; set; }
}

public class Room : IEntity
{
    public int Id { get; set; }
    [Required, MaxLength(40)] public string Name { get; set; } = "";
    [MaxLength(60)] public string? Building { get; set; }
    [Range(1, 2000)] public int Capacity { get; set; }
}

public class Invigilator : IEntity
{
    public int Id { get; set; }
    [Required, MaxLength(100)] public string Name { get; set; } = "";
    [MaxLength(150), EmailAddress] public string? Email { get; set; }
    [MaxLength(80)] public string? Department { get; set; }
}

/// <summary>A date/slot on which an invigilator is NOT available (leave, own exam duty, etc.).</summary>
public class InvigilatorUnavailability
{
    public int Id { get; set; }
    public int InvigilatorId { get; set; }
    public DateOnly Date { get; set; }
    public TimeSlot Slot { get; set; }
    [MaxLength(200)] public string? Reason { get; set; }
    [JsonIgnore] public Invigilator? Invigilator { get; set; }
}

public class ExamSchedule
{
    public int Id { get; set; }
    public int CourseId { get; set; }
    public DateOnly Date { get; set; }
    public TimeSlot Slot { get; set; }
    [JsonIgnore] public Course? Course { get; set; }
}

/// <summary>A room booked for an exam in a date/slot, with its invigilator.</summary>
public class ExamRoom
{
    public int Id { get; set; }
    public int ExamScheduleId { get; set; }
    public int RoomId { get; set; }
    public int? InvigilatorId { get; set; }
    public DateOnly Date { get; set; }
    public TimeSlot Slot { get; set; }
    [JsonIgnore] public ExamSchedule? ExamSchedule { get; set; }
    [JsonIgnore] public Room? Room { get; set; }
    [JsonIgnore] public Invigilator? Invigilator { get; set; }
    [JsonIgnore] public List<ExamRoster> Rosters { get; set; } = new();
}

public class ExamRoster
{
    public int Id { get; set; }
    public int ExamScheduleId { get; set; }
    public int ExamRoomId { get; set; }
    public int StudentId { get; set; }
    public int SeatNo { get; set; }
    public DateOnly Date { get; set; }
    public TimeSlot Slot { get; set; }
    [JsonIgnore] public ExamSchedule? ExamSchedule { get; set; }
    [JsonIgnore] public ExamRoom? ExamRoom { get; set; }
    [JsonIgnore] public Student? Student { get; set; }
}
