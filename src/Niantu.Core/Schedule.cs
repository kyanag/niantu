namespace Niantu.Core;

public interface ISystem
{
    string Name { get; }
    void Tick(World world, TickContext context);
}

/// <summary>
/// A fixed, explicit system order. This is the "middleware pipeline" of the
/// simulation: same order every tick, on every replay.
/// </summary>
public sealed class Schedule
{
    private readonly List<ISystem> _systems = new();

    public IReadOnlyList<ISystem> Systems => _systems;

    public Schedule Add(ISystem system)
    {
        if (_systems.Any(s => s.Name == system.Name))
            throw new InvalidOperationException($"system '{system.Name}' is already in the schedule");
        _systems.Add(system);
        return this;
    }

    public Schedule Add<T>() where T : ISystem, new() => Add(new T());

    public void Tick(World world, TickContext context)
    {
        foreach (var system in _systems)
        {
            system.Tick(world, context);
        }
    }
}
