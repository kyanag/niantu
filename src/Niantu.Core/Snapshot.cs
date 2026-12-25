using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Niantu.Core;

public sealed class WorldSnapshot
{
    public int Version { get; set; } = 1;
    public int Tick { get; set; }
    public ulong RngState { get; set; }
    public List<string> HeldActions { get; set; } = new();
    /// <summary>Pointer input state (logical pixels). Serialized only when non-default.</summary>
    public int PointerX { get; set; }
    public int PointerY { get; set; }
    public bool PointerDown { get; set; }
    /// <summary>Quantized analog channels (0..255). Serialized only when non-empty.</summary>
    public Dictionary<string, byte> Analogs { get; set; } = new(StringComparer.Ordinal);
    /// <summary>Active touch points (finger or pen). Serialized only when non-empty.</summary>
    public List<TouchSample> Touches { get; set; } = new();
    /// <summary>
    /// Per-player input slot state (local multiplayer). Serialized -- and the
    /// snapshot marked Version 2 (or 3 when strengths are present) -- only
    /// when a gamepad slot beyond the shared one holds state or any press
    /// strength is non-default; single-player snapshots keep their exact v1
    /// bytes.
    /// </summary>
    public List<PlayerInputSnapshot> Players { get; set; } = new();
    public List<int> Generations { get; set; } = new();
    public List<EntitySnapshot> Entities { get; set; } = new();
    public List<ResourceSnapshot> Resources { get; set; } = new();
}

/// <summary>
/// One input slot's held actions, analog channels and strengths (snapshot
/// Version 2 / 3).
/// </summary>
public sealed class PlayerInputSnapshot
{
    public int P { get; set; }
    public List<string> Held { get; set; } = new();
    public Dictionary<string, byte> Analogs { get; set; } = new(StringComparer.Ordinal);
    /// <summary>Press strengths differing from the held default (Version 3).</summary>
    public Dictionary<string, byte> Strengths { get; set; } = new(StringComparer.Ordinal);
}

public sealed class EntitySnapshot
{
    public int Id { get; set; }
    public int Generation { get; set; }
    public Dictionary<string, JsonElement> Components { get; set; } = new(StringComparer.Ordinal);
}

public sealed class ResourceSnapshot
{
    public string Name { get; set; } = string.Empty;
    public JsonElement Value { get; set; }
}

/// <summary>
/// The canonical snapshot format: one compact JSON object whose bytes are the
/// hash input. The format is written by hand (no reflection, NativeAOT-ready)
/// and is versioned together with the FNV-1a hash below. Field order is part of
/// the contract: Version, Tick, RngState, HeldActions, Generations, Entities
/// (ascending id, components in schema registration order), Resources (by name).
/// </summary>
public static class SnapshotSerializer
{
    public static string ToJson(WorldSnapshot snapshot)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("Version", snapshot.Version);
            writer.WriteNumber("Tick", snapshot.Tick);
            writer.WriteNumber("RngState", snapshot.RngState);

            writer.WritePropertyName("HeldActions");
            writer.WriteStartArray();
            foreach (var action in snapshot.HeldActions) writer.WriteStringValue(action);
            writer.WriteEndArray();

            // Pointer is part of the input state; it is written only when it
            // differs from the untouched default (0, 0, up), so snapshots of
            // pointer-less games keep their exact historical bytes.
            if (snapshot.PointerX != 0 || snapshot.PointerY != 0 || snapshot.PointerDown)
            {
                writer.WritePropertyName("Pointer");
                writer.WriteStartObject();
                writer.WriteNumber("X", snapshot.PointerX);
                writer.WriteNumber("Y", snapshot.PointerY);
                writer.WriteBoolean("Down", snapshot.PointerDown);
                writer.WriteEndObject();
            }

            // Analog channels are input state too; omitted when unused so
            // pointer-less, analog-less games keep their historical bytes.
            if (snapshot.Analogs.Count > 0)
            {
                writer.WritePropertyName("Analogs");
                writer.WriteStartObject();
                foreach (var pair in snapshot.Analogs.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                {
                    writer.WriteNumber(pair.Key, pair.Value);
                }
                writer.WriteEndObject();
            }

            // Touch points are input state too (slice C); omitted when there
            // are none so touch-less games keep their historical bytes.
            if (snapshot.Touches.Count > 0)
            {
                writer.WritePropertyName("Touches");
                writer.WriteStartArray();
                foreach (var touch in snapshot.Touches.OrderBy(touch => touch.Id))
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("Id", touch.Id);
                    writer.WriteNumber("X", touch.X);
                    writer.WriteNumber("Y", touch.Y);
                    writer.WriteNumber("Pressure", touch.Pressure);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
            }

            // Per-player input slot state (local multiplayer, snapshot v2):
            // written only when the exporter filled it (a gamepad slot beyond
            // the shared one holds state), so single-player snapshots keep
            // their exact historical bytes.
            if (snapshot.Players.Count > 0)
            {
                writer.WritePropertyName("Players");
                writer.WriteStartArray();
                foreach (var player in snapshot.Players.OrderBy(player => player.P))
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("P", player.P);
                    writer.WritePropertyName("Held");
                    writer.WriteStartArray();
                    foreach (var action in player.Held) writer.WriteStringValue(action);
                    writer.WriteEndArray();
                    if (player.Analogs.Count > 0)
                    {
                        writer.WritePropertyName("Analogs");
                        writer.WriteStartObject();
                        foreach (var pair in player.Analogs.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                            writer.WriteNumber(pair.Key, pair.Value);
                        writer.WriteEndObject();
                    }
                    if (player.Strengths.Count > 0)
                    {
                        writer.WritePropertyName("Strengths");
                        writer.WriteStartObject();
                        foreach (var pair in player.Strengths.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                            writer.WriteNumber(pair.Key, pair.Value);
                        writer.WriteEndObject();
                    }
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
            }

            writer.WritePropertyName("Generations");
            writer.WriteStartArray();
            foreach (var generation in snapshot.Generations) writer.WriteNumberValue(generation);
            writer.WriteEndArray();

            writer.WritePropertyName("Entities");
            writer.WriteStartArray();
            foreach (var entity in snapshot.Entities)
            {
                writer.WriteStartObject();
                writer.WriteNumber("Id", entity.Id);
                writer.WriteNumber("Generation", entity.Generation);
                writer.WritePropertyName("Components");
                writer.WriteStartObject();
                foreach (var pair in entity.Components)
                {
                    writer.WritePropertyName(pair.Key);
                    pair.Value.WriteTo(writer);
                }
                writer.WriteEndObject();
                writer.WriteEndObject();
            }
            writer.WriteEndArray();

            writer.WritePropertyName("Resources");
            writer.WriteStartArray();
            foreach (var resource in snapshot.Resources)
            {
                writer.WriteStartObject();
                writer.WriteString("Name", resource.Name);
                writer.WritePropertyName("Value");
                resource.Value.WriteTo(writer);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    public static WorldSnapshot FromJson(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                throw new InvalidDataException("snapshot JSON is empty");
            if (root.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("snapshot JSON must be a JSON object");

            var snapshot = new WorldSnapshot();
            if (root.TryGetProperty("Version", out var version)) snapshot.Version = version.GetInt32();
            // Version gate (compatibility.md §2): this reader handles v1, v2
            // (per-player input slots) and v3 (press strengths) and fails fast
            // on anything newer.
            if (snapshot.Version is < 1 or > 3)
                throw new InvalidDataException(
                    $"snapshot Version {snapshot.Version} is not supported (this reader handles 1, 2 and 3)");
            if (root.TryGetProperty("Tick", out var tick)) snapshot.Tick = tick.GetInt32();
            if (root.TryGetProperty("RngState", out var rngState)) snapshot.RngState = rngState.GetUInt64();

            if (root.TryGetProperty("HeldActions", out var heldActions) && heldActions.ValueKind == JsonValueKind.Array)
            {
                foreach (var action in heldActions.EnumerateArray()) snapshot.HeldActions.Add(action.GetString()!);
            }

            if (root.TryGetProperty("Pointer", out var pointer) && pointer.ValueKind == JsonValueKind.Object)
            {
                snapshot.PointerX = pointer.GetProperty("X").GetInt32();
                snapshot.PointerY = pointer.GetProperty("Y").GetInt32();
                snapshot.PointerDown = pointer.GetProperty("Down").GetBoolean();
            }

            if (root.TryGetProperty("Analogs", out var analogs) && analogs.ValueKind == JsonValueKind.Object)
            {
                foreach (var pair in analogs.EnumerateObject())
                    snapshot.Analogs[pair.Name] = pair.Value.GetByte();
            }

            if (root.TryGetProperty("Touches", out var touches) && touches.ValueKind == JsonValueKind.Array)
            {
                foreach (var touch in touches.EnumerateArray())
                {
                    snapshot.Touches.Add(new TouchSample(
                        touch.GetProperty("Id").GetInt32(),
                        touch.GetProperty("X").GetInt32(),
                        touch.GetProperty("Y").GetInt32(),
                        touch.GetProperty("Pressure").GetByte()));
                }
            }

            if (root.TryGetProperty("Players", out var players) && players.ValueKind == JsonValueKind.Array)
            {
                foreach (var player in players.EnumerateArray())
                {
                    var item = new PlayerInputSnapshot();
                    if (player.TryGetProperty("P", out var p)) item.P = p.GetInt32();
                    if (player.TryGetProperty("Held", out var held) && held.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var action in held.EnumerateArray()) item.Held.Add(action.GetString()!);
                    }
                    if (player.TryGetProperty("Analogs", out var playerAnalogs) &&
                        playerAnalogs.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var pair in playerAnalogs.EnumerateObject())
                            item.Analogs[pair.Name] = pair.Value.GetByte();
                    }
                    if (player.TryGetProperty("Strengths", out var playerStrengths) &&
                        playerStrengths.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var pair in playerStrengths.EnumerateObject())
                            item.Strengths[pair.Name] = pair.Value.GetByte();
                    }
                    snapshot.Players.Add(item);
                }
            }

            if (root.TryGetProperty("Generations", out var generations) && generations.ValueKind == JsonValueKind.Array)
            {
                foreach (var generation in generations.EnumerateArray()) snapshot.Generations.Add(generation.GetInt32());
            }

            if (root.TryGetProperty("Entities", out var entities) && entities.ValueKind == JsonValueKind.Array)
            {
                foreach (var entity in entities.EnumerateArray())
                {
                    var item = new EntitySnapshot();
                    if (entity.TryGetProperty("Id", out var id)) item.Id = id.GetInt32();
                    if (entity.TryGetProperty("Generation", out var generation)) item.Generation = generation.GetInt32();
                    if (entity.TryGetProperty("Components", out var components) && components.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var pair in components.EnumerateObject())
                        {
                            item.Components[pair.Name] = pair.Value.Clone();
                        }
                    }
                    snapshot.Entities.Add(item);
                }
            }

            if (root.TryGetProperty("Resources", out var resources) && resources.ValueKind == JsonValueKind.Array)
            {
                foreach (var resource in resources.EnumerateArray())
                {
                    var item = new ResourceSnapshot();
                    if (resource.TryGetProperty("Name", out var name)) item.Name = name.GetString()!;
                    if (resource.TryGetProperty("Value", out var value)) item.Value = value.Clone();
                    snapshot.Resources.Add(item);
                }
            }

            return snapshot;
        }
        catch (Exception exception) when (exception is FormatException or InvalidOperationException or KeyNotFoundException or ArgumentException)
        {
            throw new InvalidDataException($"invalid snapshot JSON: {exception.Message}");
        }
    }

    public static ulong Hash(WorldSnapshot snapshot)
    {
        // FNV-1a 64 over the canonical snapshot JSON. Diagnostics (events, draw lists)
        // are deliberately excluded: only state that affects future simulation counts.
        var bytes = Encoding.UTF8.GetBytes(ToJson(snapshot));
        var hash = 14695981039346656037UL;
        foreach (var value in bytes)
        {
            hash ^= value;
            hash *= 1099511628211UL;
        }
        return hash;
    }

    public static string HashHex(WorldSnapshot snapshot) =>
        Hash(snapshot).ToString("x16", CultureInfo.InvariantCulture);
}
