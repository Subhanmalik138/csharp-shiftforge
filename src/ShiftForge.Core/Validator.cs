namespace ShiftForge.Core;

/// <summary>
/// Independent schedule checker. Deliberately shares no state or helper
/// code with the solver, so a solver bug cannot rubber-stamp itself:
/// every hard constraint is re-derived from the raw problem and roster.
/// </summary>
public static class Validator
{
    public static IReadOnlyList<string> Check(Problem problem, Schedule schedule)
    {
        var violations = new List<string>();
        var employees = problem.Employees.ToDictionary(e => e.Id);
        var shifts = problem.Shifts.ToDictionary(s => s.Id);

        foreach (var a in schedule.Assignments)
        {
            if (!shifts.ContainsKey(a.ShiftId))
                violations.Add($"assignment references unknown shift '{a.ShiftId}'");
            if (!employees.ContainsKey(a.EmployeeId))
                violations.Add($"assignment references unknown employee '{a.EmployeeId}'");
        }
        var known = schedule.Assignments
            .Where(a => shifts.ContainsKey(a.ShiftId) && employees.ContainsKey(a.EmployeeId))
            .ToList();

        foreach (var group in known.GroupBy(a => (a.ShiftId, a.EmployeeId)).Where(g => g.Count() > 1))
            violations.Add($"employee '{group.Key.EmployeeId}' assigned to shift '{group.Key.ShiftId}' {group.Count()} times");

        foreach (var shift in problem.Shifts)
        {
            var count = known.Count(a => a.ShiftId == shift.Id);
            if (count != shift.Headcount)
                violations.Add($"shift '{shift.Id}' needs {shift.Headcount} staff but has {count}");
        }

        foreach (var employee in problem.Employees)
        {
            var mine = known.Where(a => a.EmployeeId == employee.Id)
                .Select(a => shifts[a.ShiftId])
                .OrderBy(s => s.Start)
                .ToList();

            foreach (var shift in mine)
            {
                if (!employee.HasSkill(shift.RequiredSkill))
                    violations.Add($"employee '{employee.Id}' lacks skill '{shift.RequiredSkill}' for shift '{shift.Id}'");
                if (employee.UnavailableDates.Contains(shift.Date) ||
                    (shift.CrossesMidnight && employee.UnavailableDates.Contains(shift.Date.AddDays(1))))
                    violations.Add($"employee '{employee.Id}' is unavailable on {shift.Date:yyyy-MM-dd} but works shift '{shift.Id}'");
            }

            for (var i = 1; i < mine.Count; i++)
            {
                var prev = mine[i - 1];
                var next = mine[i];
                if (next.Start < prev.End)
                    violations.Add($"employee '{employee.Id}' has overlapping shifts '{prev.Id}' and '{next.Id}'");
                else if ((next.Start - prev.End).TotalHours < problem.Rules.MinRestHours)
                    violations.Add(
                        $"employee '{employee.Id}' gets only {(next.Start - prev.End).TotalHours:0.#}h rest " +
                        $"between '{prev.Id}' and '{next.Id}' (minimum {problem.Rules.MinRestHours:0.#}h)");
            }

            foreach (var week in mine.GroupBy(s => WeekCalendar.MondayOf(s.Date)))
            {
                var hours = week.Sum(s => s.DurationHours);
                if (hours > employee.MaxHoursPerWeek + 1e-9)
                    violations.Add(
                        $"employee '{employee.Id}' works {hours:0.#}h in week of {week.Key:yyyy-MM-dd} " +
                        $"(cap {employee.MaxHoursPerWeek:0.#}h)");
            }

            var dates = mine.Select(s => s.Date).Distinct().OrderBy(d => d).ToList();
            var run = 0;
            DateOnly? previous = null;
            foreach (var date in dates)
            {
                run = previous is { } p && date == p.AddDays(1) ? run + 1 : 1;
                previous = date;
                if (run > problem.Rules.MaxConsecutiveDays)
                {
                    violations.Add(
                        $"employee '{employee.Id}' works {run} consecutive days ending {date:yyyy-MM-dd} " +
                        $"(maximum {problem.Rules.MaxConsecutiveDays})");
                    break;
                }
            }
        }
        return violations;
    }
}
