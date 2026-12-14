using System.Text;

namespace ShiftForge.Core;

public sealed record EmployeeLoad(
    string EmployeeId,
    string Name,
    int ShiftCount,
    double TotalHours,
    int WeekendShifts,
    int PreferenceHits);

public sealed record RosterReport(
    IReadOnlyList<EmployeeLoad> Loads,
    int TotalSlots,
    int FilledSlots,
    double CoveragePercent,
    int PreferenceHits,
    double PreferenceHitPercent,
    double HoursStdDev);

public static class Reports
{
    public static RosterReport Build(Problem problem, Schedule schedule)
    {
        var shifts = problem.Shifts.ToDictionary(s => s.Id);
        var loads = new List<EmployeeLoad>();
        var preferenceHits = 0;

        foreach (var employee in problem.Employees.OrderBy(e => e.Id, StringComparer.Ordinal))
        {
            var mine = schedule.Assignments
                .Where(a => a.EmployeeId == employee.Id && shifts.ContainsKey(a.ShiftId))
                .Select(a => shifts[a.ShiftId])
                .ToList();
            var hits = mine.Count(s => employee.Prefers(s.Kind));
            preferenceHits += hits;
            loads.Add(new EmployeeLoad(
                employee.Id,
                employee.Name,
                mine.Count,
                mine.Sum(s => s.DurationHours),
                mine.Count(s => s.Date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday),
                hits));
        }

        var totalSlots = problem.Shifts.Sum(s => s.Headcount);
        var filled = schedule.Assignments.Count;
        var mean = loads.Count == 0 ? 0 : loads.Average(l => l.TotalHours);
        var stdDev = loads.Count == 0
            ? 0
            : Math.Sqrt(loads.Average(l => Math.Pow(l.TotalHours - mean, 2)));

        return new RosterReport(
            loads,
            totalSlots,
            filled,
            totalSlots == 0 ? 100 : 100.0 * filled / totalSlots,
            preferenceHits,
            filled == 0 ? 0 : 100.0 * preferenceHits / filled,
            stdDev);
    }

    public static string RenderText(Problem problem, Schedule schedule)
    {
        var report = Build(problem, schedule);
        var shifts = problem.Shifts.ToDictionary(s => s.Id);
        var names = problem.Employees.ToDictionary(e => e.Id, e => e.Name);
        var sb = new StringBuilder();

        sb.AppendLine("Roster");
        sb.AppendLine("------");
        foreach (var shift in problem.Shifts.OrderBy(s => s.Start).ThenBy(s => s.Id, StringComparer.Ordinal))
        {
            var crew = schedule.Assignments
                .Where(a => a.ShiftId == shift.Id)
                .Select(a => names.GetValueOrDefault(a.EmployeeId, a.EmployeeId))
                .OrderBy(n => n, StringComparer.Ordinal);
            sb.AppendLine(
                $"{shift.Date:yyyy-MM-dd} {shift.StartHour:00}:00-{shift.EndHour:00}:00 " +
                $"{shift.Kind,-10} [{shift.RequiredSkill}] {string.Join(", ", crew)}");
        }

        sb.AppendLine();
        sb.AppendLine("Load per employee");
        sb.AppendLine("-----------------");
        foreach (var load in report.Loads)
            sb.AppendLine(
                $"{load.Name,-16} {load.ShiftCount,2} shifts  {load.TotalHours,5:0.#}h  " +
                $"weekend {load.WeekendShifts}  preference hits {load.PreferenceHits}");

        sb.AppendLine();
        sb.AppendLine(
            $"Coverage {report.FilledSlots}/{report.TotalSlots} slots ({report.CoveragePercent:0.#}%), " +
            $"preference hits {report.PreferenceHits} ({report.PreferenceHitPercent:0.#}%), " +
            $"hours std-dev {report.HoursStdDev:0.##}h");
        _ = shifts;
        return sb.ToString();
    }
}
