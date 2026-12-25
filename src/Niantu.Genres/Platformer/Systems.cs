using Niantu.Core;
using Niantu.Std2D;

namespace Niantu.Genres.Platformer;

/// <summary>
/// Advances <see cref="AutoMover"/> entities along their axis at Speed per
/// tick, bouncing between Origin - Range and Origin + Range (the endpoint is
/// clamped first, then Direction flips -- never overshoots). Deterministic:
/// entities are visited in id order and the step uses only the simulation
/// math surface. Schedule this system BEFORE the ride/collision resolution so
/// riders land on the post-move platform position (vertical movers carry
/// riders implicitly that way; horizontal movers do not carry riders).
/// </summary>
public sealed class MoverSystem : ISystem
{
    public string Name => "movers";

    public void Tick(World world, TickContext ctx)
    {
        foreach (var entity in world.Query<AutoMover>())
        {
            if (!world.TryGet<AutoMover>(entity, out var mover)) continue;
            if (!world.TryGet<Position>(entity, out var position)) continue;

            var delta = mover.Speed * mover.Direction;
            if (mover.Axis == 0)
            {
                position.X = Advance(position.X, delta, mover.Origin, mover.Range, ref mover.Direction);
            }
            else
            {
                position.Y = Advance(position.Y, delta, mover.Origin, mover.Range, ref mover.Direction);
            }

            world.Set(entity, position);
            world.Set(entity, mover);
        }
    }

    private static float Advance(float value, float delta, float origin, float range, ref float direction)
    {
        var value2 = value + delta;
        if (value2 >= origin + range)
        {
            value2 = origin + range;
            direction = -1f;
        }
        else if (value2 <= origin - range)
        {
            value2 = origin - range;
            direction = 1f;
        }
        return value2;
    }
}
