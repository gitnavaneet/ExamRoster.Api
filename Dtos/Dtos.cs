using System.ComponentModel.DataAnnotations;
using ExamRosterSystem.Api.Domain;

namespace ExamRosterSystem.Api.Dtos;

public record ExamRequest([Required] int? CourseId, [Required] DateOnly? Date, [Required] TimeSlot? Slot);

public record UnavailabilityRequest([Required] DateOnly? Date, [Required] TimeSlot? Slot, string? Reason);

public record GenerateRequest(int[]? RoomIds, bool Regenerate = false);

public record BookRoomRequest([Required] int? RoomId, int? InvigilatorId);

public record AssignStudentRequest([Required] int? StudentId, [Required] int? RoomId);

public record AssignInvigilatorRequest([Required] int? RoomId, [Required] int? InvigilatorId);

public record BulkEnrollmentItem(string RollNo, string CourseCode);

public record ExamView(
    int Id, int CourseId, string CourseCode, string CourseTitle, DateOnly Date, TimeSlot Slot, string SlotTime,
    int EnrolledStudents, int SeatedStudents, int RoomCount, string Status);

public record SeatView(int SeatNo, int StudentId, string RollNo, string StudentName);

public record RoomRosterView(
    int ExamRoomId, int RoomId, string RoomName, string? Building, int Capacity, int Allocated, double UtilizationPercent,
    int? InvigilatorId, string? InvigilatorName, List<SeatView> Seats);

public record RosterView(
    int ExamId, string CourseCode, string CourseTitle, DateOnly Date, TimeSlot Slot, string SlotTime,
    int EnrolledStudents, int SeatedStudents, List<RoomRosterView> Rooms);

public record GenerateResult(bool AlreadyGenerated, string Message, RosterView Roster);

public record UtilizationRow(
    int ExamRoomId, string RoomName, int ExamId, string CourseCode, DateOnly Date, TimeSlot Slot,
    int Capacity, int Allocated, double UtilizationPercent);

public record SlotLoad(DateOnly Date, TimeSlot Slot, int RoomsUsed, int Allocated, int BookedCapacity, int CampusCapacity,
    double BookedUtilizationPercent, double CampusUtilizationPercent);

public record UtilizationReport(
    List<UtilizationRow> Rows, List<SlotLoad> Slots, int TotalAllocated, int TotalCapacity, double OverallUtilizationPercent,
    string Formula);

public record DutyRow(int InvigilatorId, string InvigilatorName, string? Department, DateOnly Date, TimeSlot Slot,
    string SlotTime, string RoomName, string CourseCode);

public record DashboardView(
    int Students, int Courses, int Rooms, int Invigilators, int Exams, int ExamsAllocated, int ExamsPending,
    int SeatsAllocated, double OverallUtilizationPercent, string Database);

public record TestCaseResult(string Id, string Scenario, string Expected, string Actual, bool Passed, long DurationMs);
