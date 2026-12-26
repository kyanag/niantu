using Niantu.Core;

namespace LifeSim;

// Game-specific components on top of the general 2D components
// (Position/Size/Sprite/Text/Name live in Niantu.Std2D).
// Struct names are prefixed with the game name: generated codecs
// (Niantu.Generated) share one namespace across games.

/// <summary>Map-local owner of an entity (map-switch convention #2/#3).</summary>
[Component("LifeMapId")]
public struct LifeMapId
{
    public int Id;
}

/// <summary>One farm plot: 0 wild, 1 tilled, 2 seeded, 3 sprout, 4 mature.</summary>
[Component("LifePlot")]
public struct LifePlot
{
    public int Stage;
    public int Watered;
    public int WaterTicks;
    public int Quality;
}

/// <summary>Mine ore node; respawns on dawn so mine state persists across maps.</summary>
[Component("LifeOre")]
public struct LifeOre
{
    public int Hp;
    public int MaxHp;
}

/// <summary>Walk-on portal to another map (target map-local spawn avoids ping-pong).</summary>
[Component("LifePortal")]
public struct LifePortal
{
    public int Target;
    public float SpawnX;
    public float SpawnY;
}

/// <summary>Town interactable: 0 = shipping bin, 1 = seed shop.</summary>
[Component("LifeShop")]
public struct LifeShop
{
    public int Kind;
}
