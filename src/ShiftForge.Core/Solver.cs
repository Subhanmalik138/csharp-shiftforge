namespace ShiftForge.Core;

public enum SolveStatus
{
    /// <summary>Search finished and this is the best roster under the objective.</summary>
    Optimal,
    /// <summary>Node budget ran out, but a complete valid roster was found.</summary>
    Feasible,
    /// <summary>Search finished: no roster can cover every shift. Best partial roster attached.</summary>
    Infeasible,
    /// <summary>Node budget ran out before any complete roster was found. Best partial attached.</summary>
    Unknown,
}

public sealed record SolveResult(
    SolveStatus Status,
    Schedule Schedule,
    IReadOnlyList<string> UnfilledShiftIds,
    int PreferenceHits,
    int TotalSlots,
    long NodesVisited);

/// <summary>
/// Backtracking constraint solver for shift rostering.
///
/// Each shift expands into Headcount identical slots. At every step the
/// solver picks the unfilled slot with the fewest feasible employees
/// (minimum-remaining-values), which doubles as forward checking: a slot
/// with zero feasible employees prunes the branch immediately. Candidates
/// are tried preference-first, then least-loaded, so the first complete
/// roster found is already decent; the search then continues as
/// branch-and-bound, maximising preference hits and, among ties,
/// minimising the sum of squared employee hours (a fairness proxy that
/// punishes loading one person while another sits idle).
///
/// Hard constraints: skill match, unavailability, one slot per employee
/// per shift, no overlap, minimum rest between shifts, weekly hour cap,
/// maximum consecutive working days. The node budget bounds worst-case
/// runtime; the status says honestly whether the answer is proven
/// optimal, merely feasible, proven infeasible, or unknown.
/// </summary>
public sealed class Solver
{
    private readonly Problem _problem;
    private readonly List<Shift> _slots = new();
    private readonly Dictionary<string, EmployeeState> _state = new();
    private readonly List<Assignment> _current = new();
    private readonly bool[] _filled;
    private long _nodes;
    private long _budget;
    private bool _budgetExhausted;

    private Schedule? _bestComplete;
    private int _bestPreferenceHits = -1;
    private double _bestSumSquares = double.MaxValue;
    private List<Assignment> _bestPartial = new();
    private int _bestPartialPreferenceHits = -1;

    private sealed class EmployeeState
    {
        public required Employee Employee { get; init; }
        public List<Shift> Shifts { get; } = new();
        public Dictionary<DateOnly, double> HoursByWeek { get; } = new();
        public HashSet<DateOnly> WorkedDates { get; } = new();
        public double TotalHours { get; set; }
    }

    public Solver(Problem problem)
    {
        var errors = problem.Validate();
        if (errors.Count > 0)
            throw new ArgumentException("invalid problem: " + string.Join("; ", errors));
        _problem = problem;
        foreach (var shift in problem.Shifts.OrderBy(s => s.Start).ThenBy(s => s.Id, StringComparer.Ordinal))
            for (var i = 0; i < shift.Headcount; i++)
                _slots.Add(shift);
        _filled = new bool[_slots.Count];
        foreach (var employee in problem.Employees)
            _state[employee.Id] = new EmployeeState { Employee = employee };
    }

    public SolveResult Solve(long nodeBudget = 100_000)
    {
        _budget = nodeBudget;
        Search(preferenceHits: 0, filledCount: 0);

        var totalSlots = _slots.Count;
        if (_bestComplete is not null)
        {
            return new SolveResult(
                _budgetExhausted ? SolveStatus.Feasible : SolveStatus.Optimal,
                _bestComplete, Array.Empty<string>(), _bestPreferenceHits, totalSlots, _nodes);
        }

        var partial = new Schedule { Assignments = _bestPartial };
        var covered = _bestPartial.GroupBy(a => a.ShiftId).ToDictionary(g => g.Key, g => g.Count());
        var unfilled = _problem.Shifts
            .Where(s => covered.GetValueOrDefault(s.Id) < s.Headcount)
            .Select(s => s.Id)
            .ToList();
        return new SolveResult(
            _budgetExhausted ? SolveStatus.Unknown : SolveStatus.Infeasible,
            partial, unfilled, Math.Max(_bestPartialPreferenceHits, 0), totalSlots, _nodes);
    }

    private void Search(int preferenceHits, int filledCount)
    {
        if (_budgetExhausted) return;
        if (++_nodes > _budget)
        {
            _budgetExhausted = true;
            return;
        }

        if (filledCount > _bestPartial.Count ||
            (filledCount == _bestPartial.Count && preferenceHits > _bestPartialPreferenceHits))
        {
            _bestPartial = new List<Assignment>(_current);
            _bestPartialPreferenceHits = preferenceHits;
        }

        if (filledCount == _slots.Count)
        {
            var sumSquares = _state.Values.Sum(s => s.TotalHours * s.TotalHours);
            if (preferenceHits > _bestPreferenceHits ||
                (preferenceHits == _bestPreferenceHits && sumSquares < _bestSumSquares))
            {
                _bestComplete = new Schedule { Assignments = new List<Assignment>(_current) };
                _bestPreferenceHits = preferenceHits;
                _bestSumSquares = sumSquares;
            }
            return;
        }

        // Branch and bound: even if every remaining slot hit a preference,
        // this branch could not beat the incumbent.
        if (_bestComplete is not null &&
            preferenceHits + (_slots.Count - filledCount) < _bestPreferenceHits)
            return;

        var (slotIndex, candidates) = PickSlot();
        if (slotIndex < 0 || candidates.Count == 0)
            return; // dead end: some slot has nobody feasible

        var shift = _slots[slotIndex];
        _filled[slotIndex] = true;
        foreach (var candidate in candidates)
        {
            Assign(candidate, shift);
            _current.Add(new Assignment(shift.Id, candidate.Employee.Id));
            Search(preferenceHits + (candidate.Employee.Prefers(shift.Kind) ? 1 : 0), filledCount + 1);
            _current.RemoveAt(_current.Count - 1);
            Unassign(candidate, shift);
            if (_budgetExhausted) break;
        }
        _filled[slotIndex] = false;
    }

    /// <summary>MRV slot choice; returns an empty candidate list as soon as any slot is starved.</summary>
    private (int SlotIndex, List<EmployeeState> Candidates) PickSlot()
    {
        var bestIndex = -1;
        List<EmployeeState>? bestCandidates = null;
        var seenShifts = new HashSet<string>();

        for (var i = 0; i < _slots.Count; i++)
        {
            if (_filled[i]) continue;
            var shift = _slots[i];
            // Slots of the same shift are interchangeable; evaluate each shift once.
            if (!seenShifts.Add(shift.Id)) continue;

            var candidates = _state.Values
                .Where(s => CanAssign(s, shift))
                .OrderByDescending(s => s.Employee.Prefers(shift.Kind))
                .ThenBy(s => s.TotalHours)
                .ThenBy(s => s.Employee.Id, StringComparer.Ordinal)
                .ToList();
            if (candidates.Count == 0)
                return (i, candidates);
            if (bestCandidates is null || candidates.Count < bestCandidates.Count)
            {
                bestIndex = i;
                bestCandidates = candidates;
                if (candidates.Count == 1) break;
            }
        }
        return (bestIndex, bestCandidates ?? new List<EmployeeState>());
    }

    private bool CanAssign(EmployeeState state, Shift shift)
    {
        var employee = state.Employee;
        if (!employee.HasSkill(shift.RequiredSkill)) return false;
        if (employee.UnavailableDates.Contains(shift.Date)) return false;
        if (shift.CrossesMidnight && employee.UnavailableDates.Contains(shift.Date.AddDays(1)))
            return false;
        if (state.Shifts.Any(s => s.Id == shift.Id)) return false;

        foreach (var other in state.Shifts)
        {
            double gapHours;
            if (shift.Start >= other.End) gapHours = (shift.Start - other.End).TotalHours;
            else if (other.Start >= shift.End) gapHours = (other.Start - shift.End).TotalHours;
            else return false; // overlap
            if (gapHours < _problem.Rules.MinRestHours) return false;
        }

        var week = WeekCalendar.MondayOf(shift.Date);
        if (state.HoursByWeek.GetValueOrDefault(week) + shift.DurationHours > employee.MaxHoursPerWeek + 1e-9)
            return false;

        if (!state.WorkedDates.Contains(shift.Date))
        {
            var run = 1;
            for (var d = shift.Date.AddDays(-1); state.WorkedDates.Contains(d); d = d.AddDays(-1)) run++;
            for (var d = shift.Date.AddDays(1); state.WorkedDates.Contains(d); d = d.AddDays(1)) run++;
            if (run > _problem.Rules.MaxConsecutiveDays) return false;
        }
        return true;
    }

    private void Assign(EmployeeState state, Shift shift)
    {
        state.Shifts.Add(shift);
        var week = WeekCalendar.MondayOf(shift.Date);
        state.HoursByWeek[week] = state.HoursByWeek.GetValueOrDefault(week) + shift.DurationHours;
        state.WorkedDates.Add(shift.Date);
        state.TotalHours += shift.DurationHours;
    }

    private void Unassign(EmployeeState state, Shift shift)
    {
        state.Shifts.Remove(shift);
        var week = WeekCalendar.MondayOf(shift.Date);
        state.HoursByWeek[week] -= shift.DurationHours;
        if (!state.Shifts.Any(s => s.Date == shift.Date))
            state.WorkedDates.Remove(shift.Date);
        state.TotalHours -= shift.DurationHours;
    }
}
