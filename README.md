# ShiftForge — Employee Shift Scheduling Solver

ShiftForge builds a weekly staff roster from a JSON description of your
employees and the shifts that must be covered. It is a constraint solver,
not a spreadsheet macro: every hard rule is enforced by construction, and
when no roster exists it says so — with the shifts it could not fill —
instead of silently double-booking someone.

Zero third-party dependencies: the solver, validator, reporting and CLI
are plain .NET 8.

## The problem

Rostering looks easy until the rules interact. A cashier who closes at
22:00 cannot open at 06:00 (only 8 hours of rest). A part-timer capped at
32 hours a week cannot take a fifth 8-hour shift. Nobody works six days
straight. One person is on leave Wednesday, another only does nights.
Greedy assignment — fill Monday, then Tuesday — paints itself into a
corner by Friday, which is exactly where a backtracking search with
forward checking earns its keep.

## Hard constraints

- **Skill match** — a shift needs one named skill; only qualified staff qualify.
- **Unavailability** — leave dates block the whole day, including the
  morning an overnight shift ends.
- **Minimum rest** — configurable, 11 hours by default, between any two
  shifts of the same employee (overlaps are a special case of this).
- **Weekly hour cap** — per employee, Monday–Sunday weeks.
- **Maximum consecutive days** — configurable, 5 by default.
- **Headcount** — each shift is staffed by exactly the required number of
  distinct employees.

## Soft objectives

Among all valid rosters the solver prefers, in order:

1. **More preference hits** — employees list shift kinds they like
   (`morning`, `night`, …); the solver maximises how many assignments
   land on a preferred kind.
2. **Fairer hours** — ties break toward the roster minimising the sum of
   squared employee hours, which punishes loading one person while
   another sits idle.

## How it works

Each shift expands into `headcount` identical slots. The search picks
the unfilled slot with the **fewest feasible employees**
(minimum-remaining-values); that choice doubles as forward checking,
because a slot with zero feasible employees prunes the branch
immediately. Candidates are tried preference-first, then least-loaded,
so the first complete roster is already decent. The search then
continues as **branch-and-bound** against the incumbent's preference
score. A node budget bounds worst-case runtime, and the result status is
honest about what was proven:

| Status       | Meaning                                                        |
|--------------|----------------------------------------------------------------|
| `Optimal`    | Search finished; this is the best roster under the objective.  |
| `Feasible`   | Budget ran out, but a complete valid roster was found.         |
| `Infeasible` | Search finished; no roster covers everything. Best partial attached, with the unfilled shifts named. |
| `Unknown`    | Budget ran out before any complete roster was found.           |

The **validator** is a separate, independent checker that re-derives
every rule from the raw problem and roster — it shares no state with the
solver, so a solver bug cannot rubber-stamp itself. Use it to audit
rosters produced by anything else, including a human with a spreadsheet.

## Usage

```bash
dotnet run --project src/ShiftForge.Cli -- demo
```

solves the built-in one-week retail roster (seven cashiers, three stock
staff, two managers; morning/afternoon/night shifts daily plus a weekday
manager shift) and prints the roster with per-employee load, coverage,
preference hits and hours spread.

```bash
shiftforge init problem.json                 # write the sample problem
shiftforge solve problem.json --out schedule.json
shiftforge validate problem.json schedule.json
shiftforge report problem.json schedule.json [--json]
shiftforge solve problem.json --budget 500000 --json
```

Exit codes are CI-friendly: `0` solved/valid, `1` infeasible or
violations found, `2` usage or input error.

### Problem format

```json
{
  "employees": [
    {
      "id": "e01",
      "name": "Ayesha",
      "skills": ["cashier"],
      "maxHoursPerWeek": 40,
      "unavailableDates": ["2026-12-16"],
      "preferredKinds": ["morning"]
    }
  ],
  "shifts": [
    {
      "id": "s1214-morning",
      "date": "2026-12-14",
      "startHour": 6,
      "endHour": 14,
      "requiredSkill": "cashier",
      "headcount": 2,
      "kind": "morning"
    }
  ],
  "rules": { "minRestHours": 11, "maxConsecutiveDays": 5 }
}
```

Hours are whole hours on a 24-hour clock. A shift whose `endHour` is not
after its `startHour` crosses midnight: `22 → 6` is an 8-hour night
shift ending the next morning.

## Design decisions

- **Exact search over heuristics.** Rosters are small (tens of slots)
  and the rules are hard, so proving optimality or infeasibility is
  worth more than a fast approximation. The node budget is the escape
  hatch for pathological inputs, and the status enum never overclaims.
- **MRV slot ordering.** Filling the most constrained slot first is the
  single biggest pruning win; it also surfaces infeasibility early
  instead of after a full week of assignments.
- **Fairness as sum of squares.** Variance-style objectives need the
  whole roster before they mean anything; sum of squared hours is
  additive per assignment and behaves the same way for tie-breaking.
- **Independent validator.** Solver and checker were written as separate
  derivations of the rules. Every solver test asserts the validator
  agrees, and the validator has its own tests for each violation type.

## Project layout

```
src/ShiftForge.Core/   Models, Solver, Validator, Reports, Store, SampleData
src/ShiftForge.Cli/    demo / init / solve / validate / report
tests/ShiftForge.Tests/ xUnit tests for solver, validator, reports, store
```

## Running the tests

```bash
dotnet test
```

## Tech stack

C# 12 / .NET 8, `System.Text.Json`, xUnit. No other dependencies.

## License

MIT — see [LICENSE](LICENSE).
