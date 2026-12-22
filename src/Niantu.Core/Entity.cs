namespace Niantu.Core;

/// <summary>Stable entity handle. The generation prevents stale ids after reuse.</summary>
public readonly record struct Entity(int Id, int Generation)
{
    public static readonly Entity None = new(0, 0);
    public bool IsNone => Id == 0;
    public override string ToString() => $"e{Id}g{Generation}";
}

/// <summary>A debug/query error that is safe to show to an agent.</summary>
public sealed class GameQueryException : Exception
{
    public GameQueryException(string message) : base(message) { }
}
