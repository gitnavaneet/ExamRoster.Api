using System.Text;
using ExamRosterSystem.Api.Data;
using ExamRosterSystem.Api.Domain;
using ExamRosterSystem.Api.Dtos;
using Microsoft.EntityFrameworkCore;

namespace ExamRosterSystem.Api.Services;

public class ReportService
{
    private readonly AppDbContext _db;
    private readonly RosterService _roster;
    public ReportService(AppDbContext db, RosterService roster) { _db = db; _roster = roster; }

    public const string Formula = "Room Utilization (%) = (Allocated Seats / Total Room Capacity) x 100";

    public async Task<UtilizationReport> UtilizationAsync()
    {
        var booked = await _db.ExamRooms.AsNoTracking().Include(x => x.Room).Include(x => x.ExamSchedule!.Course).ToListAsync();
        var seats = await _db.ExamRosters.GroupBy(r => r.ExamRoomId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        var rows = booked.OrderBy(x => x.Date).ThenBy(x => x.Slot).ThenBy(x => x.Room!.Name).Select(x =>
        {
            var n = seats.GetValueOrDefault(x.Id);
            return new UtilizationRow(x.Id, x.Room!.Name, x.ExamScheduleId, x.ExamSchedule!.Course!.Code, x.Date, x.Slot,
                x.Room.Capacity, n, Pct(n, x.Room.Capacity));
        }).ToList();

        var campus = await _db.Rooms.SumAsync(r => (int?)r.Capacity) ?? 0;
        var slots = rows.GroupBy(r => new { r.Date, r.Slot }).Select(g =>
        {
            int alloc = g.Sum(x => x.Allocated), cap = g.Sum(x => x.Capacity);
            return new SlotLoad(g.Key.Date, g.Key.Slot, g.Count(), alloc, cap, campus, Pct(alloc, cap), Pct(alloc, campus));
        }).OrderBy(s => s.Date).ThenBy(s => s.Slot).ToList();

        int ta = rows.Sum(r => r.Allocated), tc = rows.Sum(r => r.Capacity);
        return new UtilizationReport(rows, slots, ta, tc, Pct(ta, tc), Formula);
    }

    public async Task<List<DutyRow>> DutiesAsync()
    {
        var list = await _db.ExamRooms.AsNoTracking().Where(x => x.InvigilatorId != null)
            .Include(x => x.Invigilator).Include(x => x.Room).Include(x => x.ExamSchedule!.Course).ToListAsync();
        return list.OrderBy(x => x.Date).ThenBy(x => x.Slot).ThenBy(x => x.Invigilator!.Name)
            .Select(x => new DutyRow(x.InvigilatorId!.Value, x.Invigilator!.Name, x.Invigilator.Department, x.Date, x.Slot,
                SlotInfo.Time(x.Slot), x.Room!.Name, x.ExamSchedule!.Course!.Code)).ToList();
    }

    public async Task<DashboardView> DashboardAsync(string provider)
    {
        var exams = await _db.ExamSchedules.Select(e => e.Id).ToListAsync();
        var allocated = await _db.ExamRosters.Select(r => r.ExamScheduleId).Distinct().CountAsync();
        var u = await UtilizationAsync();
        return new DashboardView(await _db.Students.CountAsync(), await _db.Courses.CountAsync(), await _db.Rooms.CountAsync(),
            await _db.Invigilators.CountAsync(), exams.Count, allocated, exams.Count - allocated, u.TotalAllocated,
            u.OverallUtilizationPercent, provider);
    }

    public async Task<string> SeatingCsvAsync(int examId)
    {
        var r = await _roster.GetRosterAsync(examId);
        var sb = new StringBuilder("Course,Date,Slot,Room,Invigilator,SeatNo,RollNo,StudentName\n");
        foreach (var room in r.Rooms)
            foreach (var s in room.Seats)
                sb.AppendLine(string.Join(",", Csv(r.CourseCode), r.Date.ToString("yyyy-MM-dd"), r.Slot, Csv(room.RoomName), Csv(room.InvigilatorName), s.SeatNo, Csv(s.RollNo), Csv(s.StudentName)));
        return sb.ToString();
    }

    public async Task<string> DutiesCsvAsync()
    {
        var sb = new StringBuilder("Invigilator,Department,Date,Slot,Time,Room,Course\n");
        foreach (var d in await DutiesAsync())
            sb.AppendLine(string.Join(",", Csv(d.InvigilatorName), Csv(d.Department), d.Date.ToString("yyyy-MM-dd"), d.Slot, Csv(d.SlotTime), Csv(d.RoomName), Csv(d.CourseCode)));
        return sb.ToString();
    }

    public async Task<string> UtilizationCsvAsync()
    {
        var u = await UtilizationAsync();
        var sb = new StringBuilder("Room,Course,Date,Slot,Capacity,Allocated,UtilizationPercent\n");
        foreach (var r in u.Rows)
            sb.AppendLine(string.Join(",", Csv(r.RoomName), Csv(r.CourseCode), r.Date.ToString("yyyy-MM-dd"), r.Slot, r.Capacity, r.Allocated, r.UtilizationPercent.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)));
        sb.AppendLine($"TOTAL,,,,{u.TotalCapacity},{u.TotalAllocated},{u.OverallUtilizationPercent.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}");
        return sb.ToString();
    }

    private static double Pct(int a, int c) => c == 0 ? 0 : Math.Round(100.0 * a / c, 2);

    // prefix formula-injection characters and quote
    private static string Csv(string? v)
    {
        v ??= "";
        if (v.Length > 0 && "=+-@".Contains(v[0])) v = "'" + v;
        return v.Contains(',') || v.Contains('"') || v.Contains('\n') ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
    }
}
