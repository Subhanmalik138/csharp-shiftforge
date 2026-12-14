using ShiftForge.Core;

namespace ShiftForge.Tests;

internal static class TestData
{
    public static readonly DateOnly Monday = new(2026, 12, 14);

    public static Employee Emp(
        string id,
        string skill = "cashier",
        double maxHours = 40,
        DateOnly[]? unavailable = null,
        string[]? prefers = null,
        string[]? extraSkills = null) =>
        new(id, id.ToUpperInvariant(),
            new[] { skill }.Concat(extraSkills ?? Array.Empty<string>()).ToArray(),
            maxHours,
            unavailable ?? Array.Empty<DateOnly>(),
            prefers ?? Array.Empty<string>());

    public static Shift Shift(
        string id,
        int dayOffset = 0,
        int start = 6,
        int end = 14,
        string skill = "cashier",
        int headcount = 1,
        string kind = "morning") =>
        new(id, Monday.AddDays(dayOffset), start, end, skill, headcount, kind);

    public static Problem Problem(Employee[] employees, Shift[] shifts, Rules? rules = null) =>
        new() { Employees = employees.ToList(), Shifts = shifts.ToList(), Rules = rules ?? new Rules() };
}
