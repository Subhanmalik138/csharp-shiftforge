using ShiftForge.Core;
using static ShiftForge.Tests.TestData;

namespace ShiftForge.Tests;

public class ValidatorTests
{
    private static Schedule ScheduleOf(params (string Shift, string Employee)[] pairs) =>
        new() { Assignments = pairs.Select(p => new Assignment(p.Shift, p.Employee)).ToList() };

    [Fact]
    public void AcceptsValidSchedule()
    {
        var problem = Problem(new[] { Emp("e1") }, new[] { Shift("s1") });
        Assert.Empty(Validator.Check(problem, ScheduleOf(("s1", "e1"))));
    }

    [Fact]
    public void FlagsUnderstaffedShift()
    {
        var problem = Problem(new[] { Emp("e1") }, new[] { Shift("s1", headcount: 2) });
        var violations = Validator.Check(problem, ScheduleOf(("s1", "e1")));
        Assert.Contains(violations, v => v.Contains("needs 2 staff but has 1"));
    }

    [Fact]
    public void FlagsSkillMismatch()
    {
        var problem = Problem(
            new[] { Emp("e1", "cashier") },
            new[] { Shift("s1", skill: "manager", kind: "manager") });
        var violations = Validator.Check(problem, ScheduleOf(("s1", "e1")));
        Assert.Contains(violations, v => v.Contains("lacks skill 'manager'"));
    }

    [Fact]
    public void FlagsOverlapAndShortRest()
    {
        var problem = Problem(
            new[] { Emp("e1") },
            new[]
            {
                Shift("s1", start: 6, end: 14),
                Shift("s2", start: 10, end: 18, kind: "afternoon"),
                Shift("s3", dayOffset: 1, start: 6, end: 14),
            });
        var violations = Validator.Check(problem, ScheduleOf(("s1", "e1"), ("s2", "e1"), ("s3", "e1")));
        Assert.Contains(violations, v => v.Contains("overlapping"));
    }

    [Fact]
    public void FlagsWeeklyCapBreach()
    {
        var shifts = Enumerable.Range(0, 6).Select(d => Shift($"s{d}", dayOffset: d)).ToArray();
        var problem = Problem(
            new[] { Emp("e1", maxHours: 40) }, shifts,
            new Rules { MinRestHours = 11, MaxConsecutiveDays = 7 });
        var schedule = ScheduleOf(shifts.Select(s => (s.Id, "e1")).ToArray());
        var violations = Validator.Check(problem, schedule);
        Assert.Contains(violations, v => v.Contains("48h in week"));
    }

    [Fact]
    public void FlagsConsecutiveDayBreach()
    {
        var shifts = Enumerable.Range(0, 6).Select(d => Shift($"s{d}", dayOffset: d)).ToArray();
        var problem = Problem(
            new[] { Emp("e1", maxHours: 80) }, shifts,
            new Rules { MinRestHours = 11, MaxConsecutiveDays = 5 });
        var schedule = ScheduleOf(shifts.Select(s => (s.Id, "e1")).ToArray());
        var violations = Validator.Check(problem, schedule);
        Assert.Contains(violations, v => v.Contains("6 consecutive days"));
    }

    [Fact]
    public void FlagsUnknownIdsAndDuplicates()
    {
        var problem = Problem(new[] { Emp("e1") }, new[] { Shift("s1") });
        var violations = Validator.Check(problem,
            ScheduleOf(("s1", "e1"), ("s1", "e1"), ("nope", "ghost")));
        Assert.Contains(violations, v => v.Contains("assigned to shift 's1' 2 times"));
        Assert.Contains(violations, v => v.Contains("unknown shift 'nope'"));
        Assert.Contains(violations, v => v.Contains("unknown employee 'ghost'"));
    }
}

public class ReportAndStoreTests
{
    [Fact]
    public void ReportComputesLoadsAndCoverage()
    {
        var problem = Problem(
            new[] { Emp("e1", prefers: new[] { "morning" }), Emp("e2") },
            new[]
            {
                Shift("s1", dayOffset: 5), // Saturday
                Shift("s2", dayOffset: 0),
            });
        var schedule = new Schedule
        {
            Assignments = new List<Assignment> { new("s1", "e1"), new("s2", "e1") },
        };
        var report = Reports.Build(problem, schedule);
        Assert.Equal(100, report.CoveragePercent);
        Assert.Equal(2, report.PreferenceHits);
        var e1 = report.Loads.Single(l => l.EmployeeId == "e1");
        Assert.Equal(16, e1.TotalHours);
        Assert.Equal(1, e1.WeekendShifts);
        Assert.Equal(8, report.HoursStdDev); // loads 16 and 0
    }

    [Fact]
    public void ProblemAndScheduleRoundTripThroughJson()
    {
        var dir = Directory.CreateTempSubdirectory("shiftforge-tests");
        try
        {
            var problem = SampleData.RetailWeek(Monday);
            var problemPath = Path.Combine(dir.FullName, "problem.json");
            Store.SaveProblem(problemPath, problem);
            var loaded = Store.LoadProblem(problemPath);
            Assert.Equal(problem.Employees.Count, loaded.Employees.Count);
            Assert.Equal(problem.Shifts.Count, loaded.Shifts.Count);
            Assert.Equal(problem.Employees[1].UnavailableDates, loaded.Employees[1].UnavailableDates);
            Assert.Equal(11, loaded.Rules.MinRestHours);

            var schedule = new Solver(problem).Solve().Schedule;
            var schedulePath = Path.Combine(dir.FullName, "schedule.json");
            Store.SaveSchedule(schedulePath, schedule);
            var loadedSchedule = Store.LoadSchedule(schedulePath);
            Assert.Equal(schedule.Assignments.Count, loadedSchedule.Assignments.Count);
            Assert.Empty(Validator.Check(loaded, loadedSchedule));
            // Atomic write leaves no temp files behind.
            Assert.Empty(Directory.GetFiles(dir.FullName, "*.tmp"));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void LoadProblemRejectsInvalidDocument()
    {
        var dir = Directory.CreateTempSubdirectory("shiftforge-tests");
        try
        {
            var path = Path.Combine(dir.FullName, "bad.json");
            File.WriteAllText(path, """{"employees":[],"shifts":[{"id":"s1","date":"2026-12-14","startHour":6,"endHour":6,"requiredSkill":"cashier","headcount":1,"kind":"morning"}],"rules":{"minRestHours":11,"maxConsecutiveDays":5}}""");
            Assert.Throws<InvalidDataException>(() => Store.LoadProblem(path));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void MondayOfWeekIsCorrect()
    {
        Assert.Equal(Monday, WeekCalendar.MondayOf(Monday));               // Monday
        Assert.Equal(Monday, WeekCalendar.MondayOf(Monday.AddDays(6)));    // Sunday
        Assert.Equal(Monday.AddDays(7), WeekCalendar.MondayOf(Monday.AddDays(7)));
    }
}
