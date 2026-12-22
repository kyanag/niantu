namespace Niantu.Platform.SDL3;

/// <summary>
/// Fixed-step accumulator: converts wall-clock time into an integer number of
/// simulation ticks so the simulation stays locked to a constant tick rate no
/// matter how fast or slow the host renders.
/// </summary>
public sealed class TickClock
{
    private readonly double _tickDuration;
    private readonly int _maxTicksPerAdvance;
    private double _accumulator;

    public TickClock(double ticksPerSecond = 60.0, int maxTicksPerAdvance = 8)
    {
        if (double.IsNaN(ticksPerSecond) || ticksPerSecond <= 0)
            throw new ArgumentOutOfRangeException(nameof(ticksPerSecond), "ticks per second must be > 0");
        if (maxTicksPerAdvance < 1)
            throw new ArgumentOutOfRangeException(nameof(maxTicksPerAdvance));

        TicksPerSecond = ticksPerSecond;
        _tickDuration = 1.0 / ticksPerSecond;
        _maxTicksPerAdvance = maxTicksPerAdvance;
    }

    public double TicksPerSecond { get; }
    public double TickDurationSeconds => _tickDuration;

    /// <summary>
    /// Feeds elapsed wall time and returns how many ticks to simulate now.
    /// A backlog beyond <c>maxTicksPerAdvance</c> is dropped instead of
    /// simulated, so a long stall does not spiral into a tick storm.
    /// </summary>
    public int Advance(double elapsedSeconds)
    {
        if (double.IsNaN(elapsedSeconds) || elapsedSeconds < 0)
            throw new ArgumentOutOfRangeException(nameof(elapsedSeconds));

        _accumulator += elapsedSeconds;
        var ticks = (int)(_accumulator / _tickDuration);
        if (ticks <= 0) return 0;

        if (ticks > _maxTicksPerAdvance)
        {
            ticks = _maxTicksPerAdvance;
            _accumulator = 0;
        }
        else
        {
            _accumulator -= ticks * _tickDuration;
        }

        return ticks;
    }
}
