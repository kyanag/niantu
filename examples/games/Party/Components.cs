using Niantu.Core;

namespace Party;

// Game-specific components on top of the general 2D components
// (Position/Size/Sprite/Velocity/Name/Text live in Niantu.Std2D).
// Struct names are prefixed with the game name: generated codecs
// (Niantu.Generated) share one namespace across games.

/// <summary>One controllable leader or following ally in the party formation.</summary>
[Component("PartyMember")]
public struct PartyMember
{
    public int Hp;
    public int MaxHp;
    public int Atk;
    public int Role; // 0 = leader, 1 = mage follower, 2 = healer follower
    public float DirX;
    public float DirY;
    public int AttackIn;
}

/// <summary>One ruins foe; role 1 = guard ( tougher ), 0 = slime.</summary>
[Component("PartyFoe")]
public struct PartyFoe
{
    public int Hp;
    public int MaxHp;
    public int Role;
    public int AttackIn;
}

/// <summary>Dialogue state machine (mode 0 reading, 1 choosing, 2 backlog, 3 closed).</summary>
[Component("PartyDialog")]
public struct PartyDialog
{
    public int Mode;
    public int ReturnMode;
    public int Node;
    public int Line;
    public int Reveal;
    public int Choice;
    public int Npc; // 0 = elder, 1 = scout
    public byte PrevConfirm;
    public byte PrevCancel;
    public byte PrevBacklog;
    public byte PrevUp;
    public byte PrevDown;
}

/// <summary>Six-line backlog ring (newest line in L1), projected as display text.</summary>
[Component("PartyHistory")]
public struct PartyHistory
{
    public string? L1;
    public string? L2;
    public string? L3;
    public string? L4;
    public string? L5;
    public string? L6;
}

/// <summary>Display-only HUD / dialog / backlog role.</summary>
[Component("PartyView")]
public struct PartyView
{
    public int Role;
}
