using System.Text.Json;
using Niantu.Core;

namespace Brawler;

/// <summary>Fixed rules of the vertical-slice stage (all gameplay state lives in components/resources).</summary>
public static class BrawlerRules
{
    public const int WorldWidth = 640;
    public const int WorldHeight = 180;
    public const int LaneCount = 3;
    // Feet-Y of the three pseudo-depth lanes; Position.Y = feetY - Size.H.
    public const int LaneFeet0 = 104;
    public const int LaneFeet1 = 132;
    public const int LaneFeet2 = 160;
    public const int LaneStep = 28;
    public const int BandTop = 90;    // player Position.Y minimum (lane 0)
    public const int BandBottom = 146; // player Position.Y maximum (lane 2)
    public const int PlayerSpeedX = 3;
    public const int PlayerSpeedY = 2;
    public const int DashTicks = 4;
    public const int DashSpeed = 8;
    public const int DashCooldown = 24;
    public const int ComboWindow = 14;
    public const int SwingTicks = 5;
    public const int WaveDelay = 10;
    public const int WaveCount = 3;
    public const int TotalEnemies = 8;

    public static int LaneFeet(int lane) => lane switch
    {
        0 => LaneFeet0,
        1 => LaneFeet1,
        _ => LaneFeet2
    };

    /// <summary>Hitstop or an ended stage freezes all gameplay systems (hitstop.tick still ticks).</summary>
    public static bool Frozen(World world) =>
        world.GetResource<int>("hitstop") > 0 || world.GetResource<int>("stage") != 0;

    /// <summary>Player combo damage by step (1..3).</summary>
    public static int ComboDamage(int step) => step switch
    {
        1 => 8,
        2 => 10,
        _ => 16
    };

    /// <summary>Player combo reach by step (1..3).</summary>
    public static int ComboReach(int step) => 20 + step * 3;

    /// <summary>Hitstop ticks on a landed player hit (step 3 = heavy finisher).</summary>
    public static int ComboHitstop(int step) => step == 3 ? 4 : 2;

    /// <summary>Enemy archetype by Kind (1 grunt, 2 brute, 3 boss).</summary>
    public static (int Hp, int Speed, int Damage) EnemyStats(int kind) => kind switch
    {
        1 => (20, 10, 6),
        2 => (36, 7, 10),
        _ => (60, 9, 14)
    };
}

/// <summary>Codec for the only randomness in the game; rng.State lives in every snapshot.</summary>
public sealed class BrawlerRngCodec : IResourceCodec<SimRng>
{
    public void Write(Utf8JsonWriter writer, SimRng value) => writer.WriteNumberValue(value.State);

    public SimRng Read(JsonElement element) => new(element.GetUInt64());
}
