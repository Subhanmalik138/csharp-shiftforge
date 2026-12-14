using System.Text.Json;
using System.Text.Json.Serialization;

namespace ShiftForge.Core;

/// <summary>JSON persistence for problems and schedules, with atomic writes.</summary>
public static class Store
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static Problem LoadProblem(string path)
    {
        var problem = JsonSerializer.Deserialize<Problem>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException($"{path}: empty problem document");
        var errors = problem.Validate();
        if (errors.Count > 0)
            throw new InvalidDataException($"{path}: " + string.Join("; ", errors));
        return problem;
    }

    public static Schedule LoadSchedule(string path) =>
        JsonSerializer.Deserialize<Schedule>(File.ReadAllText(path), JsonOptions)
        ?? throw new InvalidDataException($"{path}: empty schedule document");

    public static void SaveProblem(string path, Problem problem) =>
        WriteAtomic(path, JsonSerializer.Serialize(problem, JsonOptions));

    public static void SaveSchedule(string path, Schedule schedule) =>
        WriteAtomic(path, JsonSerializer.Serialize(schedule, JsonOptions));

    public static string ToJson<T>(T value) => JsonSerializer.Serialize(value, JsonOptions);

    private static void WriteAtomic(string path, string content)
    {
        var full = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(full)!;
        Directory.CreateDirectory(directory);
        var temp = Path.Combine(directory, $".{Path.GetFileName(full)}.{Guid.NewGuid():N}.tmp");
        File.WriteAllText(temp, content + Environment.NewLine);
        File.Move(temp, full, overwrite: true);
    }
}
