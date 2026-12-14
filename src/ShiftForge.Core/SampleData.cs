namespace ShiftForge.Core;

/// <summary>
/// A realistic one-week retail roster used by `shiftforge demo` and the
/// tests: seven cashiers, three stock staff, two managers, morning /
/// afternoon / night shifts every day plus a weekday manager shift.
/// </summary>
public static class SampleData
{
    public static Problem RetailWeek(DateOnly monday)
    {
        var employees = new List<Employee>
        {
            new("e01", "Ayesha", new[] { "cashier" }, 40, Array.Empty<DateOnly>(), new[] { "morning" }),
            new("e02", "Bilal", new[] { "cashier" }, 40, new[] { monday.AddDays(2) }, new[] { "afternoon" }),
            new("e03", "Chen", new[] { "cashier" }, 40, Array.Empty<DateOnly>(), new[] { "morning" }),
            new("e04", "Dana", new[] { "cashier", "stock" }, 40, Array.Empty<DateOnly>(), new[] { "night" }),
            new("e05", "Elias", new[] { "cashier" }, 40, new[] { monday.AddDays(5), monday.AddDays(6) }, new[] { "afternoon" }),
            new("e06", "Fatima", new[] { "cashier" }, 40, Array.Empty<DateOnly>(), new[] { "morning" }),
            new("e07", "George", new[] { "stock" }, 40, Array.Empty<DateOnly>(), new[] { "night" }),
            new("e08", "Hana", new[] { "stock" }, 40, new[] { monday.AddDays(4) }, new[] { "night" }),
            new("e09", "Ibrahim", new[] { "manager", "cashier" }, 40, Array.Empty<DateOnly>(), new[] { "manager" }),
            new("e10", "Jia", new[] { "manager" }, 40, Array.Empty<DateOnly>(), new[] { "manager" }),
            new("e11", "Kira", new[] { "cashier" }, 32, Array.Empty<DateOnly>(), new[] { "afternoon" }),
        };

        var shifts = new List<Shift>();
        for (var day = 0; day < 7; day++)
        {
            var date = monday.AddDays(day);
            var tag = date.ToString("MMdd");
            shifts.Add(new Shift($"s{tag}-morning", date, 6, 14, "cashier", 2, "morning"));
            shifts.Add(new Shift($"s{tag}-afternoon", date, 14, 22, "cashier", 2, "afternoon"));
            shifts.Add(new Shift($"s{tag}-night", date, 22, 6, "stock", 1, "night"));
            if (day < 5)
                shifts.Add(new Shift($"s{tag}-manager", date, 9, 17, "manager", 1, "manager"));
        }

        return new Problem
        {
            Employees = employees,
            Shifts = shifts,
            Rules = new Rules { MinRestHours = 11, MaxConsecutiveDays = 5 },
        };
    }
}
