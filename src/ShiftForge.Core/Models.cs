using System.Text.Json.Serialization;

namespace ShiftForge.Core;

/// <summary>An employee who can be rostered onto shifts.</summary>
/// <param name="Id">Stable unique identifier, e.g. "e01".</param>
/// <param name="Name">Display name.</param>
/// <param name="Skills">Skills this employee is qualified for. A shift needs exactly one skill.</param>
/// <param name="MaxHoursPerWeek">Hard cap on rostered hours per Monday-Sunday week.</param>
/// <param name="UnavailableDates">Dates the employee cannot work at all (leave, etc.).</param>
/// <param name="PreferredKinds">Shift kinds (e.g. "morning") the employee prefers; soft constraint.</param>
public sealed record Employee(
    string Id,
    string Name,
    IReadOnlyList<string> Skills,
    double MaxHoursPerWeek,
    IReadOnlyList<DateOnly> UnavailableDates,
    IReadOnlyList<string> PreferredKinds)
{
    public bool HasSkill(string skill) =>
        Skills.Any(s => string.Equals(s, skill, StringComparison.OrdinalIgnoreCase));

    public bool Prefers(string kind) =>
        PreferredKinds.Any(k => string.Equals(k, kind, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// One shift to fill. Hours are whole hours on a 24h clock. When
/// <paramref name="EndHour"/> is not after <paramref name="StartHour"/> the
/// shift crosses midnight and ends on the following day (22 -&gt; 6 is an
/// 8-hour night shift).
/// </summary>
public sealed record Shift(
    string Id,
    DateOnly Date,
    int StartHour,
    int EndHour,
    string RequiredSkill,
    int Headcount,
    string Kind)
{
    [JsonIgnore]
    public DateTime Start => Date.ToDateTime(new TimeOnly(StartHour, 0));

    [JsonIgnore]
    public DateTime End
    {
        get
        {
            var end = Date.ToDateTime(new TimeOnly(EndHour, 0));
            return EndHour <= StartHour ? end.AddDays(1) : end;
        }
    }

    [JsonIgnore]
    public double DurationHours => (End - Start).TotalHours;

    [JsonIgnore]
    public bool CrossesMidnight => EndHour <= StartHour;
}

/// <summary>Workplace-wide hard rules applied to every employee.</summary>
public sealed class Rules
{
    /// <summary>Minimum rest between the end of one shift and the start of the next.</summary>
    public double MinRestHours { get; set; } = 11;

    /// <summary>Maximum run of consecutive calendar days with at least one shift.</summary>
    public int MaxConsecutiveDays { get; set; } = 5;
}

/// <summary>Everything the solver needs: who can work, what must be covered, and the rules.</summary>
public sealed class Problem
{
    public List<Employee> Employees { get; set; } = new();
    public List<Shift> Shifts { get; set; } = new();
    public Rules Rules { get; set; } = new();

    /// <summary>Structural problems that make the input meaningless, as opposed to merely hard.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();

        foreach (var group in Employees.GroupBy(e => e.Id).Where(g => g.Count() > 1))
            errors.Add($"duplicate employee id '{group.Key}'");
        foreach (var group in Shifts.GroupBy(s => s.Id).Where(g => g.Count() > 1))
            errors.Add($"duplicate shift id '{group.Key}'");

        foreach (var e in Employees)
        {
            if (string.IsNullOrWhiteSpace(e.Id)) errors.Add("employee with empty id");
            if (e.Skills.Count == 0) errors.Add($"employee '{e.Id}' has no skills");
            if (e.MaxHoursPerWeek <= 0) errors.Add($"employee '{e.Id}' has non-positive MaxHoursPerWeek");
        }

        foreach (var s in Shifts)
        {
            if (string.IsNullOrWhiteSpace(s.Id)) errors.Add("shift with empty id");
            if (s.StartHour is < 0 or > 23) errors.Add($"shift '{s.Id}' StartHour {s.StartHour} outside 0-23");
            if (s.EndHour is < 0 or > 23) errors.Add($"shift '{s.Id}' EndHour {s.EndHour} outside 0-23");
            if (s.StartHour == s.EndHour) errors.Add($"shift '{s.Id}' has zero length (start == end hour)");
            if (s.Headcount < 1) errors.Add($"shift '{s.Id}' Headcount must be at least 1");
            if (string.IsNullOrWhiteSpace(s.RequiredSkill)) errors.Add($"shift '{s.Id}' has no RequiredSkill");
            if (string.IsNullOrWhiteSpace(s.Kind)) errors.Add($"shift '{s.Id}' has no Kind");
        }

        if (Rules.MinRestHours < 0) errors.Add("MinRestHours cannot be negative");
        if (Rules.MaxConsecutiveDays < 1) errors.Add("MaxConsecutiveDays must be at least 1");
        return errors;
    }
}

/// <summary>One employee rostered onto one shift.</summary>
public sealed record Assignment(string ShiftId, string EmployeeId);

/// <summary>A (possibly partial) roster.</summary>
public sealed class Schedule
{
    public List<Assignment> Assignments { get; set; } = new();
}

/// <summary>Monday of the week containing <paramref name="date"/>; weeks run Monday-Sunday.</summary>
public static class WeekCalendar
{
    public static DateOnly MondayOf(DateOnly date)
    {
        var offset = ((int)date.DayOfWeek + 6) % 7; // Monday = 0
        return date.AddDays(-offset);
    }
}
