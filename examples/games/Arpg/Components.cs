using Niantu.Core;

namespace Arpg;

// Game-specific components on top of the general 2D components
// (Position/Size/Sprite/Velocity/Name/Text live in Niantu.Std2D).
// Struct names are prefixed with the game name: generated codecs
// (Niantu.Generated) share one namespace across games.

/// <summary>Which map an entity lives on (0 = town, 1 = dungeon). Maps share
/// one coordinate space anchored at (0,0), so MapId is what keeps them apart.</summary>
[Component("ArpgMapId")]
public struct ArpgMapId
{
    public int Id;
}

/// <summary>Town/dungeon portal: overlapping it on its own map switches maps.</summary>
[Component("ArpgDoor")]
public struct ArpgDoor
{
    public int Target;
}

/// <summary>Player hit points, damage power and the currently equipped affix power.</summary>
[Component("ArpgHero")]
public struct ArpgHero
{
    public int Hp;
    public int MaxHp;
    public int Power;
    public int GearPower;
    public int AffixId;
    public int HurtIn;
}

/// <summary>One dungeon monster. Kind 1 = elite (uses A* pathfinding); 0 = normal.</summary>
[Component("ArpgMonster")]
public struct ArpgMonster
{
    public int Hp;
    public int MaxHp;
    public int Kind;
    public float DirX;
    public float DirY;
    public float Speed;
    public int FlipIn;
    public int PathIn;
}

/// <summary>One ground drop. AffixId references the content table (id reference,
/// never the content itself, so drops stay deterministic and content stays environment).</summary>
[Component("ArpgLoot")]
public struct ArpgLoot
{
    public int AffixId;
    public int Power;
    public int Rare;
    public int Age;
    public int Ttl;
    public int Picked;
}

/// <summary>HUD or minimap role (screen-space projection, last system of the tick).</summary>
[Component("ArpgHud")]
public struct ArpgHud
{
    public int Role;
}

/// <summary>Minimap room outline bar: Room index + Side (0 top, 1 right, 2 bottom, 3 left).</summary>
[Component("ArpgRoomBar")]
public struct ArpgRoomBar
{
    public int Room;
    public int Side;
}

/// <summary>Minimap enemy dot slot (projected from the live monster list).</summary>
[Component("ArpgEnemyDot")]
public struct ArpgEnemyDot
{
    public int Slot;
}
