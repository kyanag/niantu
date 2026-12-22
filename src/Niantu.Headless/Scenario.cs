using System.Buffers;
using System.Text;
using System.Text.Json;
using Niantu.Core;

namespace Niantu.Headless;

/// <summary>
/// A configurable scenario: an initial world state plus the systems that run
/// on it. The state is a canonical <see cref="WorldSnapshot"/> — the same
/// format as snapshots and crash bundles — so scenarios are machine-readable,
/// agent-editable and replay-deterministic by construction.
/// </summary>
public sealed class Scenario
{
    public string Game { get; set; } = string.Empty;
    public List<string> Systems { get; set; } = new();
    public WorldSnapshot Snapshot { get; set; } = new();

    public static Scenario Load(string path) => FromJson(File.ReadAllText(path), path);

    public static Scenario FromJson(string json, string source = "<memory>")
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"{source}: invalid scenario JSON: {exception.Message}");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"{source}: scenario must be a JSON object");

            var scenario = new Scenario();
            if (root.TryGetProperty("game", out var game)) scenario.Game = game.GetString()!;
            if (root.TryGetProperty("systems", out var systems) && systems.ValueKind == JsonValueKind.Array)
            {
                foreach (var system in systems.EnumerateArray()) scenario.Systems.Add(system.GetString()!);
            }

            if (root.TryGetProperty("snapshot", out var snapshot))
            {
                scenario.Snapshot = SnapshotSerializer.FromJson(snapshot.GetRawText());
            }

            if (string.IsNullOrWhiteSpace(scenario.Game))
                throw new InvalidDataException($"{source}: scenario.game is required");
            if (scenario.Systems.Count == 0)
                throw new InvalidDataException($"{source}: scenario.systems must list at least one system");

            return scenario;
        }
    }

    /// <summary>Canonical file form: game, systems, then the embedded snapshot object.</summary>
    public string ToJson()
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("game", Game);
            writer.WritePropertyName("systems");
            writer.WriteStartArray();
            foreach (var system in Systems) writer.WriteStringValue(system);
            writer.WriteEndArray();
            writer.WritePropertyName("snapshot");
            using var snapshot = JsonDocument.Parse(SnapshotSerializer.ToJson(Snapshot));
            snapshot.RootElement.WriteTo(writer);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
