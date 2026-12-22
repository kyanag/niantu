using System.Globalization;
using Niantu.Abstractions;
using Niantu.Core;

namespace Niantu.Std2D;

/// <summary>Why an entity is or is not drawn this frame (powers `why-not-visible`).</summary>
public sealed class VisibilityReport
{
    public required string EntityName { get; init; }
    public required bool Drawn { get; init; }
    public string? Code { get; init; }
    public string? Message { get; init; }
    public DrawCommand? Command { get; init; }
}

/// <summary>
/// Builds one immutable draw list from the world: every named entity either
/// yields a draw command or a reason it was skipped. The camera shifts world
/// bounds into screen space; offscreen checks happen after that shift.
/// </summary>
public static class FrameExtractor
{
    public static DrawList Extract(World world, int viewportWidth, int viewportHeight, in Camera camera, TextureStore? textures = null)
    {
        var commands = new List<DrawCommand>();
        var texts = new List<TextCommand>();
        var skipped = new List<NotDrawn>();

        foreach (var entity in world.Query<Name>())
        {
            var name = world.Get<Name>(entity).Value;

            if (!world.TryGet<Position>(entity, out var position))
            {
                skipped.Add(new NotDrawn(entity.Id, name, "NoPosition", "entity has Name but no Position component"));
                continue;
            }

            // Text labels are their own extraction path: no Size or Sprite
            // needed. The component is optional, so only worlds that register
            // it take this path.
            if (world.Catalog.FindByName("Text") is not null && world.TryGet<Text>(entity, out var text))
            {
                ExtractText(entity, name, position, text, world, viewportWidth, viewportHeight, camera, texts, skipped);
                continue;
            }

            if (!world.TryGet<Size>(entity, out var size))
            {
                skipped.Add(new NotDrawn(entity.Id, name, "NoSize", "entity has Name and Position but no Size component"));
                continue;
            }

            if (!world.TryGet<Sprite>(entity, out var sprite))
            {
                skipped.Add(new NotDrawn(entity.Id, name, "NoSprite", "entity has no Sprite component"));
                continue;
            }

            if (!sprite.Visible)
            {
                skipped.Add(new NotDrawn(entity.Id, name, "Invisible", "Sprite.Visible = false"));
                continue;
            }

            if (sprite.Alpha <= 0f)
            {
                skipped.Add(new NotDrawn(entity.Id, name, "AlphaZero", $"Sprite.Alpha = {Inv(sprite.Alpha)}"));
                continue;
            }

            if (size.W <= 0f || size.H <= 0f)
            {
                skipped.Add(new NotDrawn(entity.Id, name, "ZeroSize", $"Size.W/Size.H = {Inv(size.W)}x{Inv(size.H)}"));
                continue;
            }

            // Camera shifts world bounds into screen space.
            var bounds = new RectF(
                position.X - camera.X,
                position.Y - camera.Y,
                size.W,
                size.H);
            if (bounds.Right <= 0f || bounds.Bottom <= 0f ||
                bounds.X >= viewportWidth || bounds.Y >= viewportHeight)
            {
                skipped.Add(new NotDrawn(
                    entity.Id,
                    name,
                    "Offscreen",
                    $"rect {Inv(bounds.X)},{Inv(bounds.Y)} {Inv(bounds.Width)}x{Inv(bounds.Height)} " +
                    $"is outside the {viewportWidth}x{viewportHeight} viewport"));
                continue;
            }

            // Texture references validate against the loaded assets when the
            // host passes a store; renderers fall back to the flat colour.
            string? textureName = null;
            var source = default(RectF);
            if (world.Catalog.FindByName("Texture") is not null && world.TryGet<TextureRef>(entity, out var textureRef))
            {
                if (string.IsNullOrWhiteSpace(textureRef.Name))
                {
                    skipped.Add(new NotDrawn(entity.Id, name, "NoTexture", "Texture.Name is empty"));
                    continue;
                }

                if (textures is not null && !textures.Contains(textureRef.Name))
                {
                    skipped.Add(new NotDrawn(
                        entity.Id, name, "MissingTexture", $"texture '{textureRef.Name}' is not loaded"));
                    continue;
                }

                textureName = textureRef.Name;
                source = textureRef.SourceW > 0f && textureRef.SourceH > 0f
                    ? new RectF(textureRef.SourceX, textureRef.SourceY, textureRef.SourceW, textureRef.SourceH)
                    : default;
            }

            commands.Add(new DrawCommand(
                entity.Id, name, sprite.Layer, bounds, sprite.Color, sprite.Alpha, textureName, source));
        }

        commands.Sort(static (left, right) =>
        {
            var layer = left.Layer.CompareTo(right.Layer);
            return layer != 0 ? layer : left.EntityId.CompareTo(right.EntityId);
        });

        // Occlusion culling: when a later opaque solid command fully covers an
        // earlier one, the earlier one can never show -- the later one paints
        // over every pixel it would touch. Dropping it changes no pixels (frame
        // hashes and golden frames stay valid) and costs less to render.
        // Textured commands never occlude: their texels may carry transparency.
        for (var i = 0; i < commands.Count; i++)
        {
            var covered = commands[i];
            for (var j = i + 1; j < commands.Count; j++)
            {
                var cover = commands[j];
                if (cover.Textured || cover.Alpha < 1f) continue;
                if (Covers(cover.Bounds, covered.Bounds))
                {
                    skipped.Add(new NotDrawn(
                        covered.EntityId,
                        covered.EntityName,
                        "Occluded",
                        $"fully covered by '{cover.EntityName}' (drawn later on top)"));
                    commands.RemoveAt(i);
                    i--;
                    break;
                }
            }
        }

        // Labels draw after the quads (on top), in deterministic id order.
        texts.Sort(static (left, right) => left.EntityId.CompareTo(right.EntityId));

        return new DrawList(viewportWidth, viewportHeight, commands, skipped, texts);
    }

    /// <summary>True when the outer rect fully contains the inner one.</summary>
    private static bool Covers(in RectF outer, in RectF inner) =>
        outer.X <= inner.X &&
        outer.Y <= inner.Y &&
        outer.X + outer.Width >= inner.X + inner.Width &&
        outer.Y + outer.Height >= inner.Y + inner.Height;

    private static void ExtractText(
        Entity entity,
        string name,
        Position position,
        Text text,
        World world,
        int viewportWidth,
        int viewportHeight,
        in Camera camera,
        List<TextCommand> texts,
        List<NotDrawn> skipped)
    {
        if (world.TryGet<Sprite>(entity, out var sprite) && !sprite.Visible)
        {
            skipped.Add(new NotDrawn(entity.Id, name, "Invisible", "Sprite.Visible = false"));
            return;
        }

        if (text.Alpha <= 0f)
        {
            skipped.Add(new NotDrawn(entity.Id, name, "AlphaZero", $"Text.Alpha = {Inv(text.Alpha)}"));
            return;
        }

        if (text.Scale < 1)
        {
            skipped.Add(new NotDrawn(entity.Id, name, "InvalidScale", $"Text.Scale = {Inv(text.Scale)}"));
            return;
        }

        if (string.IsNullOrEmpty(text.Value))
        {
            skipped.Add(new NotDrawn(entity.Id, name, "EmptyText", "Text.Value is empty"));
            return;
        }

        var (width, height) = BitmapFont.Measure(text.Value, text.Scale);
        var bounds = new RectF(position.X - camera.X, position.Y - camera.Y, width, height);
        if (bounds.Right <= 0f || bounds.Bottom <= 0f ||
            bounds.X >= viewportWidth || bounds.Y >= viewportHeight)
        {
            skipped.Add(new NotDrawn(
                entity.Id,
                name,
                "Offscreen",
                $"rect {Inv(bounds.X)},{Inv(bounds.Y)} {Inv(bounds.Width)}x{Inv(bounds.Height)} " +
                $"is outside the {viewportWidth}x{viewportHeight} viewport"));
            return;
        }

        texts.Add(new TextCommand(entity.Id, name, text.Value, bounds, text.Color, text.Alpha, text.Scale));
    }

    public static VisibilityReport Diagnose(World world, DrawList frame, string entityName)
    {
        var entity = world.FindByName(entityName);
        if (entity.IsNone)
        {
            return new VisibilityReport
            {
                EntityName = entityName,
                Drawn = false,
                Code = "NoEntity",
                Message = $"no alive entity named '{entityName}'"
            };
        }

        foreach (var command in frame.Commands)
        {
            if (command.EntityId == entity.Id)
            {
                return new VisibilityReport
                {
                    EntityName = entityName,
                    Drawn = true,
                    Command = command
                };
            }
        }

        foreach (var skip in frame.NotDrawn)
        {
            if (skip.EntityId == entity.Id)
            {
                return new VisibilityReport
                {
                    EntityName = entityName,
                    Drawn = false,
                    Code = skip.Code,
                    Message = skip.Message
                };
            }
        }

        return new VisibilityReport
        {
            EntityName = entityName,
            Drawn = false,
            Code = "NotExtracted",
            Message = "entity produced neither a draw command nor a not-drawn reason"
        };
    }

    private static string Inv(float value) => value.ToString(CultureInfo.InvariantCulture);
}
