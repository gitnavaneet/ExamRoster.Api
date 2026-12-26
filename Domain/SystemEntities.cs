using System.ComponentModel.DataAnnotations;

namespace ExamRosterSystem.Api.Domain;

/// <summary>Immutable record of a user action (who did what, when).</summary>
public class AuditLog
{
    public int Id { get; set; }
    public DateTime At { get; set; }
    [MaxLength(100)] public string UserName { get; set; } = "";
    [MaxLength(20)] public string Role { get; set; } = "";
    [MaxLength(80)] public string Action { get; set; } = "";
    [MaxLength(300)] public string? Detail { get; set; }
    [MaxLength(10)] public string? Method { get; set; }
    [MaxLength(200)] public string? Path { get; set; }
    public int StatusCode { get; set; }
}

/// <summary>In-app message addressed to one user (Role + RefId; admin uses RefId 0).</summary>
public class Notification
{
    public int Id { get; set; }
    [MaxLength(20)] public string Role { get; set; } = "";
    public int RefId { get; set; }
    public int? ExamId { get; set; }
    [MaxLength(120)] public string Title { get; set; } = "";
    [MaxLength(400)] public string Message { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public bool IsRead { get; set; }
}

public enum AttendanceStatus { Present = 1, Absent = 2 }

public class AttendanceRecord
{
    public int Id { get; set; }
    public int ExamRoomId { get; set; }
    public int StudentId { get; set; }
    public AttendanceStatus Status { get; set; }
    public DateTime MarkedAt { get; set; }
    [MaxLength(100)] public string? MarkedBy { get; set; }
}

/// <summary>Password chosen by the user; overrides the configured/default password.</summary>
public class UserCredential
{
    public int Id { get; set; }
    [MaxLength(20)] public string Role { get; set; } = "";
    public int RefId { get; set; }
    [MaxLength(200)] public string PasswordHash { get; set; } = "";
    public DateTime ChangedAt { get; set; }
}
