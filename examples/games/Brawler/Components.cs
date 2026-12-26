using Niantu.Core;

namespace Brawler;

// Game-specific components on top of the general 2D components
// (Position/Size/Sprite/Text/Name/YSort live in Niantu.Std2D).
// Struct names are prefixed with the game name: generated codecs
// (Niantu.Generated) share one namespace across games.

/// <summary>Combat state of a fighter (player or wave enemy); every field lives in the snapshot.</summary>
[Component("BrawlerFighter")]
public struct BrawlerFighter
{
    public int Hp;
    public int MaxHp;
    public int Team;       // 0 = player, 1 = enemy
    public int Kind;       // 0 = player, 1 = grunt, 2 = brute, 3 = boss
    public int Facing;     // -1 left, 1 right
    public int Speed;      // fixed-point-ish integer scaled by 0.1 at runtime
    public int Damage;
    public int ComboStep;  // 0..3 for the player's 3-hit chain
    public int ComboWindow;
    public int AttackTimer;
    public int AttackKind; // 0 idle, 1..3 combo hits, 4 enemy swing
    public int Stun;
    public int Invuln;
    public int Cooldown;
    public int LastSwing;  // swing id of the last hit this fighter received
    public int HitFlash;
}

/// <summary>Lane prop marker: static scenery that shares the fighters' YSort layer.</summary>
[Component("BrawlerProp")]
public struct BrawlerProp
{
    public int Kind; // 0 = lamp post, 1 = crate
}
