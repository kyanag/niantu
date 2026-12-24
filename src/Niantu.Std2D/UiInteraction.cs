using Niantu.Abstractions;
using Niantu.Core;

namespace Niantu.Std2D;

/// <summary>
/// UI interaction primitives: hit-testing and focus navigation over entities
/// carrying Position + Size + <see cref="UiElement"/>. Picking takes screen
/// coordinates plus the camera (exactly like the frame extractor) and the
/// topmost hit wins: candidates order by the draw-order key
/// (Layer, SortKey, EntityId). Focus state is snapshot state -- the
/// <see cref="UiFocus"/> marker lives on the focused entity -- so replays see
/// the same focus history. Directional navigation is spatial (nearest centre
/// in that direction, ties by perpendicular distance then EntityId);
/// MoveOrder is the explicit tab-order alternative. Disabled elements never
/// pick or focus; pickability follows UiElement alone (an invisible click
/// zone is legitimate).
/// </summary>
public static class UiInteraction
{
    /// <summary>Direction ids for <see cref="Move"/>: 0 = up, 1 = right, 2 = down, 3 = left.</summary>
    public const byte Up = 0;
    /// <summary>See <see cref="Up"/>.</summary>
    public const byte Right = 1;
    /// <summary>See <see cref="Up"/>.</summary>
    public const byte Down = 2;
    /// <summary>See <see cref="Up"/>.</summary>
    public const byte Left = 3;

    /// <summary>Topmost interactive element under a screen point, or <see cref="Entity.None"/>.</summary>
    public static Entity Pick(World world, float screenX, float screenY, in Camera camera)
    {
        var hits = PickAll(world, screenX, screenY, camera);
        return hits.Count > 0 ? hits[0] : Entity.None;
    }

    /// <summary>Every interactive element under a screen point, topmost first.</summary>
    public static List<Entity> PickAll(World world, float screenX, float screenY, in Camera camera)
    {
        var candidates = Collect(world, camera);
        var hits = new List<Entity>();
        for (var i = candidates.Count - 1; i >= 0; i--)
        {
            var rect = candidates[i].Rect;
            if (screenX >= rect.X && screenX < rect.Right && screenY >= rect.Y && screenY < rect.Bottom)
                hits.Add(candidates[i].Entity);
        }

        return hits;
    }

    /// <summary>The entity holding <see cref="UiFocus"/>, or <see cref="Entity.None"/>.</summary>
    public static Entity Focused(World world)
    {
        if (world.Catalog.FindByName("UiFocus") is null)
            return Entity.None;

        var best = Entity.None;
        foreach (var entity in world.Query<UiFocus>())
            if (best.IsNone || entity.Id < best.Id)
                best = entity;
        return best;
    }

    /// <summary>
    /// Moves focus onto the target (clearing the previous marker). Returns
    /// false and changes nothing when the target is not an eligible element
    /// or the world registers no UI components.
    /// </summary>
    public static bool SetFocus(World world, Entity target)
    {
        if (world.Catalog.FindByName("UiElement") is null || world.Catalog.FindByName("UiFocus") is null)
            return false;
        if (!Eligible(world, target))
            return false;

        foreach (var entity in world.Query<UiFocus>().ToList())
            if (entity != target)
                world.Remove<UiFocus>(entity);
        if (!world.Has<UiFocus>(target))
            world.Set(target, new UiFocus());
        return true;
    }

    /// <summary>
    /// Moves focus spatially in a direction (see <see cref="Up"/>): the
    /// nearest centre in that direction wins, ties break by perpendicular
    /// distance then EntityId. Without any focus the reading-order first
    /// element takes it; without a candidate the focus stays put. Returns the
    /// focused entity after the move.
    /// </summary>
    public static Entity Move(World world, byte direction)
    {
        var candidates = Collect(world, default);
        if (candidates.Count == 0)
            return Entity.None;

        var current = Focused(world);
        var currentIndex = current.IsNone ? -1 : candidates.FindIndex(c => c.Entity == current);
        if (currentIndex < 0)
        {
            // No focus (or the focused element went ineligible): take the
            // reading-order first candidate.
            var first = candidates[0];
            foreach (var candidate in candidates)
                if (candidate.Rect.Y < first.Rect.Y ||
                    (candidate.Rect.Y == first.Rect.Y && candidate.Rect.X < first.Rect.X))
                    first = candidate;
            SetFocus(world, first.Entity);
            return first.Entity;
        }

        var currentRect = candidates[currentIndex].Rect;
        var currentX = currentRect.X + currentRect.Width / 2f;
        var currentY = currentRect.Y + currentRect.Height / 2f;

        Candidate best = default;
        var bestAxis = 0f;
        var bestPerp = 0f;
        var found = false;
        foreach (var candidate in candidates)
        {
            if (candidate.Entity == current) continue;
            var cx = candidate.Rect.X + candidate.Rect.Width / 2f;
            var cy = candidate.Rect.Y + candidate.Rect.Height / 2f;

            float axis;
            float perp;
            switch (direction)
            {
                case Right:
                    axis = cx - currentX;
                    perp = MathF.Abs(cy - currentY);
                    break;
                case Left:
                    axis = currentX - cx;
                    perp = MathF.Abs(cy - currentY);
                    break;
                case Down:
                    axis = cy - currentY;
                    perp = MathF.Abs(cx - currentX);
                    break;
                default:
                    axis = currentY - cy;
                    perp = MathF.Abs(cx - currentX);
                    break;
            }

            if (axis <= 0f) continue;
            if (!found || axis < bestAxis || (axis == bestAxis && perp < bestPerp) ||
                (axis == bestAxis && perp == bestPerp && candidate.Entity.Id < best.Entity.Id))
            {
                best = candidate;
                bestAxis = axis;
                bestPerp = perp;
                found = true;
            }
        }

        if (found)
            SetFocus(world, best.Entity);
        return Focused(world);
    }

    /// <summary>
    /// Cycles focus through elements with a nonzero <see cref="UiElement.FocusOrder"/>
    /// (sorted by order then EntityId, wrapping). <c>delta</c> is +1 for next
    /// and -1 for previous. Returns the focused entity after the move, or
    /// <see cref="Entity.None"/> when no element has an order.
    /// </summary>
    public static Entity MoveOrder(World world, int delta)
    {
        var ordered = Collect(world, default)
            .Where(c => Order(world, c.Entity) != 0)
            .OrderBy(c => Order(world, c.Entity))
            .ThenBy(c => c.Entity.Id)
            .ToList();
        if (ordered.Count == 0)
            return Entity.None;

        var current = Focused(world);
        var index = ordered.FindIndex(c => c.Entity == current);
        if (index < 0)
            index = delta >= 0 ? -1 : 0;
        index = ((index + delta) % ordered.Count + ordered.Count) % ordered.Count;

        SetFocus(world, ordered[index].Entity);
        return ordered[index].Entity;
    }

    private readonly record struct Candidate(Entity Entity, RectF Rect);

    private static List<Candidate> Collect(World world, in Camera camera)
    {
        var candidates = new List<(Candidate Candidate, int Layer, float SortKey)>();
        if (world.Catalog.FindByName("UiElement") is null)
            return new List<Candidate>();

        foreach (var entity in world.Query<UiElement>())
        {
            if (!Eligible(world, entity)) continue;
            var position = world.Get<Position>(entity);
            var size = world.Get<Size>(entity);
            var rect = new RectF(position.X - camera.X, position.Y - camera.Y, size.W, size.H);

            var layer = 0;
            var sortKey = 0f;
            if (world.Catalog.FindByName("Sprite") is not null && world.TryGet<Sprite>(entity, out var sprite))
                layer = sprite.Layer;
            if (world.Catalog.FindByName("YSort") is not null && world.TryGet<YSort>(entity, out var ySort))
                sortKey = ySort.Mode == 1 ? ySort.Key : position.Y + size.H;

            candidates.Add((new Candidate(entity, rect), layer, sortKey));
        }

        // Draw order ascending; PickAll walks it backwards (topmost first).
        candidates.Sort(static (left, right) =>
        {
            var layer = left.Layer.CompareTo(right.Layer);
            if (layer != 0) return layer;
            var key = left.SortKey.CompareTo(right.SortKey);
            return key != 0 ? key : left.Candidate.Entity.Id.CompareTo(right.Candidate.Entity.Id);
        });

        return candidates.Select(c => c.Candidate).ToList();
    }

    private static bool Eligible(World world, Entity entity) =>
        world.IsAlive(entity) &&
        world.Has<UiElement>(entity) &&
        world.Get<UiElement>(entity).Interactive != 0 &&
        world.Get<UiElement>(entity).Disabled == 0 &&
        world.Has<Position>(entity) &&
        world.Has<Size>(entity);

    private static int Order(World world, Entity entity) => world.Get<UiElement>(entity).FocusOrder;
}
