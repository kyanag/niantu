using System.Text.Json;
using Niantu.Core;
using Niantu.Games;
using Niantu.Headless;

namespace Niantu.Debug;

/// <summary>
/// A crash bundle is one JSON object an agent can carry away: what the game
/// was, where the simulation stopped, the full snapshot to reproduce it, the
/// inputs that led there, and the event context around the failure.
/// </summary>
public static class CrashBundleBuilder
{
    public const string EngineVersion = "2.1.0";

    public static Dictionary<string, object?> Build(
        HeadlessSession session,
        IGame game,
        ulong seed,
        IReadOnlyList<string> watches,
        IReadOnlyList<InputEvent> effectiveInputs)
    {
        var snapshot = session.ExportSnapshot();
        var whyDied = CausalChain.WhyDied(session.Events);

        return new Dictionary<string, object?>
        {
            ["version"] = new Dictionary<string, object?>
            {
                ["engine"] = "niantu " + EngineVersion,
                ["game"] = game.Id,
                ["format"] = 1
            },
            ["environment"] = new Dictionary<string, object?>
            {
                ["runtime"] = Environment.Version.ToString(),
                ["os"] = Environment.OSVersion.Platform.ToString()
            },
            ["state"] = State(game, session, snapshot, seed),
            ["watches"] = watches.Select(watch => (object?)watch).ToList(),
            ["snapshot"] = JsonDocument.Parse(SnapshotSerializer.ToJson(snapshot)).RootElement.Clone(),
            ["inputs"] = effectiveInputs
                .Select(input => (object?)new Dictionary<string, object?>
                {
                    ["tick"] = input.Tick,
                    ["action"] = input.Action,
                    ["down"] = input.Down
                })
                .ToList(),
            ["events"] = session.Events.Events
                .Select(simEvent => (object?)new Dictionary<string, object?>
                {
                    ["id"] = simEvent.Id,
                    ["tick"] = simEvent.Tick,
                    ["type"] = simEvent.Type,
                    ["source"] = simEvent.Source,
                    ["causedBy"] = simEvent.CausedBy,
                    ["data"] = simEvent.Data
                })
                .ToList(),
            ["whyDied"] = whyDied is null
                ? null
                : whyDied
                    .Select(simEvent => (object?)new Dictionary<string, object?>
                    {
                        ["id"] = simEvent.Id,
                        ["tick"] = simEvent.Tick,
                        ["type"] = simEvent.Type,
                        ["source"] = simEvent.Source,
                        ["causedBy"] = simEvent.CausedBy,
                        ["data"] = simEvent.Data
                    })
                    .ToList()
        };
    }

    /// <summary>Writes the bundle as indented JSON (human-readable evidence).</summary>
    public static void Write(string path, Dictionary<string, object?> bundle)
    {
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        File.WriteAllText(fullPath, JsonOutput.Write(bundle, indented: true));
    }

    private static Dictionary<string, object?> State(
        IGame game,
        HeadlessSession session,
        WorldSnapshot snapshot,
        ulong seed)
    {
        var state = new Dictionary<string, object?>
        {
            ["seed"] = seed,
            ["tick"] = snapshot.Tick,
            ["hash"] = SnapshotSerializer.HashHex(snapshot),
            ["entityCount"] = session.World.EntityCount,
            ["eventCount"] = session.Events.Events.Count,
            ["heldActions"] = snapshot.HeldActions
        };
        foreach (var pair in game.Summary(session.World)) state[pair.Key] = pair.Value;
        return state;
    }
}
