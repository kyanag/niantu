using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Niantu.Games;
using Niantu.Headless;

namespace Niantu.Eval;

/// <summary>
/// One evaluation task: a prompt for the agent, a run configuration and
/// machine-checkable expectations. Files referenced by path (inputs, scenario,
/// replay fixtures) resolve relative to the task file.
///
/// Task JSON:
/// {
///   "id": "death-tick", "kind": "answer" | "behavior" | "session", "prompt": "...",
///   "seed": 42, "inputs": [ {tick, action, down} ] | "file.json",
///   "scenario": { ... } | "file.json",
///   "untilTick": 1200, "stopWhen": "player.Health.Hp<=0",
///   "checks": [ { "type": "...", ...params, "expect": ... } ]
/// }
/// </summary>
public sealed class TaskSpec
{
    public string Id { get; private set; } = string.Empty;
    public string Kind { get; private set; } = "behavior";
    public string Prompt { get; private set; } = string.Empty;
    /// <summary>Built-in game this task runs against (default: the demo game).</summary>
    public string Game { get; private set; } = string.Empty;
    public ulong Seed { get; private set; }
    public InputScript? Inputs { get; private set; }
    public Scenario? Scenario { get; private set; }
    public int? UntilTick { get; private set; }
    public string? StopWhen { get; private set; }
    public IReadOnlyList<JsonElement> Checks { get; private set; } = Array.Empty<JsonElement>();

    public string Source { get; private set; } = "<memory>";

    public static IReadOnlyList<TaskSpec> Load(string path)
    {
        var fullPath = Path.GetFullPath(path);
        if (File.Exists(fullPath)) return new[] { LoadFile(fullPath) };
        if (!Directory.Exists(fullPath))
            throw new InvalidDataException($"task path '{path}' is neither a file nor a directory");

        // Task files live at the top level; scenarios/fixtures subdirectories
        // are referenced by tasks, never scanned as tasks themselves.
        var files = Directory.GetFiles(fullPath, "*.json", SearchOption.TopDirectoryOnly)
            .Where(file => !Path.GetFileName(file).Equals("answers.sample.json", StringComparison.OrdinalIgnoreCase))
            .OrderBy(file => file, StringComparer.Ordinal)
            .ToArray();
        if (files.Length == 0)
            throw new InvalidDataException($"no task files found under '{path}'");

        return files.Select(LoadFile).ToArray();
    }

    public static TaskSpec LoadFile(string path) => FromJson(File.ReadAllText(path), path);

    public static TaskSpec FromJson(string json, string source = "<memory>")
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"{source}: invalid task JSON: {exception.Message}");
        }

        using (document)
        {
            var root = document.RootElement;
            var task = new TaskSpec
            {
                Source = source,
                Id = RequireString(root, "id", source),
                Kind = OptionalString(root, "kind") ?? "behavior",
                Prompt = OptionalString(root, "prompt") ?? "",
                Game = OptionalString(root, "game") ?? GameCatalog.Default.Id,
                Seed = root.TryGetProperty("seed", out var seed) ? seed.GetUInt64() : 0UL,
                UntilTick = root.TryGetProperty("untilTick", out var untilTick) ? untilTick.GetInt32() : null,
                StopWhen = OptionalString(root, "stopWhen")
            };

            if (task.Kind is not ("answer" or "behavior" or "session"))
                throw new InvalidDataException($"{source}: kind must be 'answer', 'behavior' or 'session'");

            if (!GameCatalog.TryFind(task.Game, out _))
                throw new InvalidDataException(
                    $"{source}: unknown game '{task.Game}'; built-in games: {string.Join(", ", GameCatalog.All.Select(g => g.Id))}");

            if (root.TryGetProperty("inputs", out var inputs))
                task.Inputs = ReadInputs(inputs, source);
            if (root.TryGetProperty("scenario", out var scenario))
                task.Scenario = ReadScenario(scenario, source);

            if (!root.TryGetProperty("checks", out var checks) || checks.ValueKind != JsonValueKind.Array || checks.GetArrayLength() == 0)
                throw new InvalidDataException($"{source}: checks must be a non-empty array");

            var checkList = new List<JsonElement>();
            foreach (var check in checks.EnumerateArray())
            {
                if (check.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException($"{source}: each check must be an object");
                checkList.Add(check.Clone());
            }

            if (task.Kind == "answer" && checkList.Count != 1)
                throw new InvalidDataException($"{source}: answer tasks must have exactly one check");

            task.Checks = checkList;
            return task;
        }
    }

    private static InputScript ReadInputs(JsonElement inputs, string source)
    {
        if (inputs.ValueKind == JsonValueKind.String)
        {
            var path = Resolve(source, inputs.GetString()!);
            return InputScript.Load(path);
        }

        if (inputs.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException($"{source}: inputs must be an array or a file path");

        var script = new InputScript();
        foreach (var item in inputs.EnumerateArray())
        {
            script.Events.Add(new InputEvent
            {
                Tick = item.GetProperty("tick").GetInt32(),
                Action = item.GetProperty("action").GetString()!,
                Down = item.GetProperty("down").GetBoolean()
            });
        }
        script.Validate($"{source}: inputs");
        return script;
    }

    private static Scenario ReadScenario(JsonElement scenario, string source) =>
        scenario.ValueKind == JsonValueKind.String
            ? Scenario.Load(Resolve(source, scenario.GetString()!))
            : Scenario.FromJson(scenario.GetRawText(), source);

    private static string Resolve(string source, string relative)
    {
        if (source == "<memory>" || Path.IsPathRooted(relative)) return relative;
        if (WorkRoot is not null)
        {
            // A work root shadows task-relative files (scenarios, fixtures):
            // grading reads the agent's edited copies against the checks of
            // the authoritative bank.
            var shadow = Path.GetFullPath(Path.Combine(WorkRoot, relative));
            if (File.Exists(shadow)) return shadow;
        }
        var directory = Path.GetDirectoryName(Path.GetFullPath(source)) ?? ".";
        return Path.GetFullPath(Path.Combine(directory, relative));
    }

    internal static string ResolvePath(string source, string relative) => Resolve(source, relative);

    /// <summary>
    /// Optional root that shadows task-relative file resolution; see
    /// <see cref="Resolve"/>.
    /// </summary>
    public static string? WorkRoot { get; set; }

    /// <summary>
    /// Writes an agent-facing copy of a task bank: prompts and work surfaces
    /// (scenarios/fixtures) unchanged, but every check's "expect" value is
    /// removed and the JSON is written ASCII-escaped so tooling encodings
    /// cannot mangle the prompts. Grading stays on the authoritative bank.
    /// </summary>
    public static void EmitBlind(string bankPath, string outDir)
    {
        var bankIsFile = File.Exists(bankPath);
        var bankDir = bankIsFile
            ? Path.GetDirectoryName(Path.GetFullPath(bankPath))!
            : Path.GetFullPath(bankPath);
        var files = bankIsFile
            ? new[] { Path.GetFullPath(bankPath) }
            : Directory.GetFiles(bankDir, "*.json");

        Directory.CreateDirectory(outDir);
        foreach (var file in files)
        {
            var name = Path.GetFileName(file);
            if (string.Equals(name, "answers.sample.json", StringComparison.OrdinalIgnoreCase)) continue;

            var root = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
            if (root["checks"] is JsonArray checkArray)
            {
                foreach (var check in checkArray)
                {
                    if (check is JsonObject checkObject) checkObject.Remove("expect");
                }
            }

            File.WriteAllText(
                Path.Combine(outDir, name),
                root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }),
                new UTF8Encoding(false));
        }

        foreach (var dir in new[] { "scenarios", "fixtures" })
        {
            var from = Path.Combine(bankDir, dir);
            if (!Directory.Exists(from)) continue;
            var to = Path.Combine(outDir, dir);
            Directory.CreateDirectory(to);
            foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(to, Path.GetRelativePath(from, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target, overwrite: true);
            }
        }
    }

    private static string RequireString(JsonElement root, string name, string source) =>
        OptionalString(root, name)
        ?? throw new InvalidDataException($"{source}: '{name}' is required");

    private static string? OptionalString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
