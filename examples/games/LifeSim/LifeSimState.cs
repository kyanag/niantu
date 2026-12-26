using System.Text.Json;
using Niantu.Core;
using Niantu.Std2D;

namespace LifeSim;

/// <summary>Map IDs for the three-map world (farm / town / mine).</summary>
public static class LifeMaps
{
    public const int Farm = 0;
    public const int Town = 1;
    public const int Mine = 2;
    public const int Count = 3;

    public static string Name(int id) => id switch
    {
        Farm => "farm",
        Town => "town",
        Mine => "mine",
        _ => "unknown"
    };

    public static TilemapLayers Current(World world) =>
        world.GetResource<int>("map") switch
        {
            Farm => world.GetResource<TilemapLayers>("farm"),
            Town => world.GetResource<TilemapLayers>("town"),
            _ => world.GetResource<TilemapLayers>("mine")
        };
}

/// <summary>Per-map map-local player coordinates: saved on leave, restored on return
/// (map-switch convention #1; the third user's stricter form of position retention).</summary>
public sealed class LifePositions
{
    public readonly float[] X = new float[LifeMaps.Count];
    public readonly float[] Y = new float[LifeMaps.Count];

    public static readonly IResourceCodec<LifePositions> Codec = new PositionsCodec();

    private sealed class PositionsCodec : IResourceCodec<LifePositions>
    {
        public void Write(Utf8JsonWriter writer, LifePositions value)
        {
            writer.WriteStartArray();
            for (var i = 0; i < LifeMaps.Count; i++)
            {
                writer.WriteStartArray();
                writer.WriteNumberValue(value.X[i]);
                writer.WriteNumberValue(value.Y[i]);
                writer.WriteEndArray();
            }
            writer.WriteEndArray();
        }

        public LifePositions Read(JsonElement element)
        {
            var result = new LifePositions();
            var rows = element.EnumerateArray().ToArray();
            for (var i = 0; i < LifeMaps.Count && i < rows.Length; i++)
            {
                var pair = rows[i].EnumerateArray().ToArray();
                result.X[i] = pair[0].GetSingle();
                result.Y[i] = pair[1].GetSingle();
            }
            return result;
        }
    }
}

/// <summary>Codec for the only randomness in the game; rng.State lives in every snapshot.</summary>
public sealed class LifeRngCodec : IResourceCodec<SimRng>
{
    public void Write(Utf8JsonWriter writer, SimRng value) => writer.WriteNumberValue(value.State);

    public SimRng Read(JsonElement element) => new(element.GetUInt64());
}
