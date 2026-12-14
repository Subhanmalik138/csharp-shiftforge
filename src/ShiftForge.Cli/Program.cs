using ShiftForge.Core;

// Exit codes: 0 = solved / valid, 1 = infeasible or violations found,
// 2 = usage or input error. That makes `solve` and `validate` usable as
// CI gates for roster files kept in version control.
return Cli.Run(args);

internal static class Cli
{
    public static int Run(string[] args)
    {
        if (args.Length == 0) return Usage();
        try
        {
            return args[0] switch
            {
                "demo" => Demo(args[1..]),
                "init" => Init(args[1..]),
                "solve" => Solve(args[1..]),
                "validate" => Validate(args[1..]),
                "report" => Report(args[1..]),
                "-h" or "--help" or "help" => Usage(),
                _ => Usage($"unknown command '{args[0]}'"),
            };
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException
                                       or System.Text.Json.JsonException)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            return 2;
        }
    }

    private static int Demo(string[] args)
    {
        var monday = WeekCalendar.MondayOf(DateOnly.FromDateTime(DateTime.Today));
        var problem = SampleData.RetailWeek(monday);
        var result = new Solver(problem).Solve();
        if (HasFlag(args, "--json"))
        {
            Console.WriteLine(Store.ToJson(new
            {
                status = result.Status.ToString(),
                preferenceHits = result.PreferenceHits,
                totalSlots = result.TotalSlots,
                nodesVisited = result.NodesVisited,
                unfilledShiftIds = result.UnfilledShiftIds,
                assignments = result.Schedule.Assignments,
            }));
        }
        else
        {
            Console.WriteLine($"Demo retail week starting {monday:yyyy-MM-dd}: {result.Status} " +
                              $"({result.NodesVisited} search nodes)");
            Console.WriteLine();
            Console.Write(Reports.RenderText(problem, result.Schedule));
        }
        return result.Status is SolveStatus.Optimal or SolveStatus.Feasible ? 0 : 1;
    }

    private static int Init(string[] args)
    {
        if (args.Length != 1) return Usage("init needs exactly one output file");
        var monday = WeekCalendar.MondayOf(DateOnly.FromDateTime(DateTime.Today));
        Store.SaveProblem(args[0], SampleData.RetailWeek(monday));
        Console.WriteLine($"wrote sample problem to {args[0]}");
        return 0;
    }

    private static int Solve(string[] args)
    {
        var positional = args.Where(a => !a.StartsWith("--")).ToList();
        if (positional.Count != 1) return Usage("solve needs exactly one problem file");
        var problem = Store.LoadProblem(positional[0]);
        var budget = ParseLongOption(args, "--budget") ?? 100_000;
        var result = new Solver(problem).Solve(budget);

        var outPath = ParseStringOption(args, "--out");
        if (outPath is not null)
            Store.SaveSchedule(outPath, result.Schedule);

        if (HasFlag(args, "--json"))
        {
            Console.WriteLine(Store.ToJson(new
            {
                status = result.Status.ToString(),
                preferenceHits = result.PreferenceHits,
                totalSlots = result.TotalSlots,
                filledSlots = result.Schedule.Assignments.Count,
                nodesVisited = result.NodesVisited,
                unfilledShiftIds = result.UnfilledShiftIds,
                assignments = result.Schedule.Assignments,
            }));
        }
        else
        {
            Console.WriteLine($"Status: {result.Status} " +
                              $"({result.Schedule.Assignments.Count}/{result.TotalSlots} slots filled, " +
                              $"{result.PreferenceHits} preference hits, {result.NodesVisited} search nodes)");
            if (result.UnfilledShiftIds.Count > 0)
                Console.WriteLine($"Unfilled shifts: {string.Join(", ", result.UnfilledShiftIds)}");
            Console.WriteLine();
            Console.Write(Reports.RenderText(problem, result.Schedule));
            if (outPath is not null)
                Console.WriteLine($"Schedule written to {outPath}");
        }
        return result.Status is SolveStatus.Optimal or SolveStatus.Feasible ? 0 : 1;
    }

    private static int Validate(string[] args)
    {
        if (args.Length != 2) return Usage("validate needs a problem file and a schedule file");
        var problem = Store.LoadProblem(args[0]);
        var schedule = Store.LoadSchedule(args[1]);
        var violations = Validator.Check(problem, schedule);
        if (violations.Count == 0)
        {
            Console.WriteLine($"valid: {schedule.Assignments.Count} assignments, no rule violations");
            return 0;
        }
        Console.WriteLine($"{violations.Count} violation(s):");
        foreach (var violation in violations)
            Console.WriteLine($"  - {violation}");
        return 1;
    }

    private static int Report(string[] args)
    {
        if (args.Length != 2) return Usage("report needs a problem file and a schedule file");
        var problem = Store.LoadProblem(args[0]);
        var schedule = Store.LoadSchedule(args[1]);
        if (HasFlag(args, "--json"))
            Console.WriteLine(Store.ToJson(Reports.Build(problem, schedule)));
        else
            Console.Write(Reports.RenderText(problem, schedule));
        return 0;
    }

    private static bool HasFlag(string[] args, string flag) => args.Contains(flag);

    private static string? ParseStringOption(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    private static long? ParseLongOption(string[] args, string name) =>
        ParseStringOption(args, name) is { } raw && long.TryParse(raw, out var value) ? value : null;

    private static int Usage(string? error = null)
    {
        if (error is not null) Console.Error.WriteLine($"error: {error}");
        Console.Error.WriteLine("""
            shiftforge — constraint-based employee shift scheduling

            Usage:
              shiftforge demo [--json]                      solve the built-in retail week
              shiftforge init <problem.json>                write the sample problem to a file
              shiftforge solve <problem.json> [--out <schedule.json>] [--budget N] [--json]
              shiftforge validate <problem.json> <schedule.json>
              shiftforge report <problem.json> <schedule.json> [--json]

            Exit codes: 0 solved/valid, 1 infeasible or violations, 2 usage/input error.
            """);
        return error is null ? 0 : 2;
    }
}
