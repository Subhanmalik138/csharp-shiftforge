using ShiftForge.Core;
using static ShiftForge.Tests.TestData;

namespace ShiftForge.Tests;

public class SolverTests
{
    [Fact]
    public void SolvesTrivialProblem()
    {
        var problem = Problem(new[] { Emp("e1") }, new[] { Shift("s1") });
        var result = new Solver(problem).Solve();
        Assert.Equal(SolveStatus.Optimal, result.Status);
        Assert.Single(result.Schedule.Assignments);
        Assert.Empty(Validator.Check(problem, result.Schedule));
    }

    [Fact]
    public void RespectsSkillRequirement()
    {
        var problem = Problem(
            new[] { Emp("e1", "cashier"), Emp("e2", "manager") },
            new[] { Shift("s1", skill: "manager", kind: "manager") });
        var result = new Solver(problem).Solve();
        Assert.Equal("e2", Assert.Single(result.Schedule.Assignments).EmployeeId);
    }

    [Fact]
    public void RespectsUnavailability()
    {
        var problem = Problem(
            new[] { Emp("e1", unavailable: new[] { Monday }), Emp("e2") },
            new[] { Shift("s1") });
        var result = new Solver(problem).Solve();
        Assert.Equal("e2", Assert.Single(result.Schedule.Assignments).EmployeeId);
    }

    [Fact]
    public void HeadcountNeedsDistinctEmployees()
    {
        var problem = Problem(
            new[] { Emp("e1"), Emp("e2"), Emp("e3") },
            new[] { Shift("s1", headcount: 2) });
        var result = new Solver(problem).Solve();
        Assert.Equal(2, result.Schedule.Assignments.Select(a => a.EmployeeId).Distinct().Count());
    }

    [Fact]
    public void InfeasibleWhenHeadcountExceedsStaff()
    {
        var problem = Problem(new[] { Emp("e1") }, new[] { Shift("s1", headcount: 2) });
        var result = new Solver(problem).Solve();
        Assert.Equal(SolveStatus.Infeasible, result.Status);
        Assert.Contains("s1", result.UnfilledShiftIds);
    }

    [Fact]
    public void EnforcesMinimumRestBetweenShifts()
    {
        // Afternoon ends 22:00, next morning starts 06:00: only 8h rest,
        // so one employee cannot do both even though they do not overlap.
        var problem = Problem(
            new[] { Emp("e1") },
            new[]
            {
                Shift("s1", dayOffset: 0, start: 14, end: 22, kind: "afternoon"),
                Shift("s2", dayOffset: 1, start: 6, end: 14, kind: "morning"),
            });
        var result = new Solver(problem).Solve();
        Assert.Equal(SolveStatus.Infeasible, result.Status);
    }

    [Fact]
    public void AllowsShiftsWithEnoughRest()
    {
        var problem = Problem(
            new[] { Emp("e1") },
            new[]
            {
                Shift("s1", dayOffset: 0, start: 6, end: 14),
                Shift("s2", dayOffset: 1, start: 6, end: 14),
            });
        var result = new Solver(problem).Solve();
        Assert.Equal(SolveStatus.Optimal, result.Status);
        Assert.Equal(2, result.Schedule.Assignments.Count);
    }

    [Fact]
    public void EnforcesWeeklyHourCap()
    {
        // Six 8h shifts, one employee capped at 40h = five shifts.
        var shifts = Enumerable.Range(0, 6)
            .Select(d => Shift($"s{d}", dayOffset: d))
            .ToArray();
        var problem = Problem(
            new[] { Emp("e1", maxHours: 40) }, shifts,
            new Rules { MinRestHours = 11, MaxConsecutiveDays = 7 });
        var result = new Solver(problem).Solve();
        Assert.Equal(SolveStatus.Infeasible, result.Status);
        Assert.Equal(5, result.Schedule.Assignments.Count);
    }

    [Fact]
    public void EnforcesMaxConsecutiveDays()
    {
        var shifts = Enumerable.Range(0, 6)
            .Select(d => Shift($"s{d}", dayOffset: d))
            .ToArray();
        var problem = Problem(
            new[] { Emp("e1", maxHours: 80) }, shifts,
            new Rules { MinRestHours = 11, MaxConsecutiveDays = 5 });
        var result = new Solver(problem).Solve();
        Assert.Equal(SolveStatus.Infeasible, result.Status);
    }

    [Fact]
    public void OvernightShiftDurationAndRest()
    {
        var night = Shift("n1", dayOffset: 0, start: 22, end: 6, kind: "night");
        Assert.Equal(8, night.DurationHours);
        Assert.True(night.CrossesMidnight);
        // Night ends Tue 06:00; a Tue 14:00 start gives exactly 8h rest: too little.
        var problem = Problem(
            new[] { Emp("e1") },
            new[] { night, Shift("s2", dayOffset: 1, start: 14, end: 22, kind: "afternoon") });
        Assert.Equal(SolveStatus.Infeasible, new Solver(problem).Solve().Status);
    }

    [Fact]
    public void UnavailableOnEndDateBlocksOvernightShift()
    {
        var problem = Problem(
            new[] { Emp("e1", unavailable: new[] { Monday.AddDays(1) }), Emp("e2") },
            new[] { Shift("n1", start: 22, end: 6, kind: "night") });
        var result = new Solver(problem).Solve();
        Assert.Equal("e2", Assert.Single(result.Schedule.Assignments).EmployeeId);
    }

    [Fact]
    public void MaximisesPreferenceHits()
    {
        var problem = Problem(
            new[]
            {
                Emp("e1", prefers: new[] { "morning" }),
                Emp("e2", prefers: new[] { "afternoon" }),
            },
            new[]
            {
                Shift("s1", start: 6, end: 14, kind: "morning"),
                Shift("s2", start: 14, end: 22, kind: "afternoon"),
            });
        var result = new Solver(problem).Solve();
        Assert.Equal(SolveStatus.Optimal, result.Status);
        Assert.Equal(2, result.PreferenceHits);
    }

    [Fact]
    public void BalancesHoursFairly()
    {
        var shifts = Enumerable.Range(0, 4)
            .Select(d => Shift($"s{d}", dayOffset: d))
            .ToArray();
        var problem = Problem(new[] { Emp("e1"), Emp("e2") }, shifts);
        var result = new Solver(problem).Solve();
        var report = Reports.Build(problem, result.Schedule);
        Assert.All(report.Loads, load => Assert.Equal(16, load.TotalHours));
    }

    [Fact]
    public void DeterministicAcrossRuns()
    {
        var problem = SampleData.RetailWeek(Monday);
        var first = new Solver(problem).Solve();
        var second = new Solver(problem).Solve();
        Assert.Equal(
            first.Schedule.Assignments.OrderBy(a => a.ShiftId).ThenBy(a => a.EmployeeId),
            second.Schedule.Assignments.OrderBy(a => a.ShiftId).ThenBy(a => a.EmployeeId));
    }

    [Fact]
    public void TinyBudgetReportsUnknownNotInfeasible()
    {
        var problem = SampleData.RetailWeek(Monday);
        var result = new Solver(problem).Solve(nodeBudget: 1);
        Assert.Equal(SolveStatus.Unknown, result.Status);
    }

    [Fact]
    public void RejectsStructurallyInvalidProblem()
    {
        var problem = Problem(
            new[] { Emp("e1"), Emp("e1") },
            new[] { Shift("s1", start: 6, end: 6) });
        var ex = Assert.Throws<ArgumentException>(() => new Solver(problem));
        Assert.Contains("duplicate employee id", ex.Message);
        Assert.Contains("zero length", ex.Message);
    }

    [Fact]
    public void SolvesSampleRetailWeekCleanly()
    {
        var problem = SampleData.RetailWeek(Monday);
        var result = new Solver(problem).Solve();
        Assert.True(result.Status is SolveStatus.Optimal or SolveStatus.Feasible,
            $"expected a complete roster, got {result.Status}, unfilled: {string.Join(",", result.UnfilledShiftIds)}");
        Assert.Equal(result.TotalSlots, result.Schedule.Assignments.Count);
        Assert.Empty(Validator.Check(problem, result.Schedule));
    }
}
