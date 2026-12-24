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
/// Render-side metadata for one tile layer of a multi-layer stack (host code
/// builds it when loading a map, like <see cref="TilesetAtlas"/>; it is pure
/// presentation and never snapshot state). One layer = one grid + one atlas,
/// docs/engine-gaps-plan.md slice 2. List order is stacking order inside one
/// draw <see cref="Layer"/>: each layer's tile quads carry SortKey = list
/// index, so later layers paint over earlier ones and Y-sorted entities
/// interleave by their own SortKey (feet Y).
/// </summary>
public sealed class TilemapRenderLayer
{
    public TilemapRenderLayer(
        TilemapData grid,
        TilesetAtlas? tileset = null,
        TileOrientations? orientations = null,
        uint color = 0xFFFFFFFF,
        int layer = 0)
    {
        Grid = grid ?? throw new ArgumentNullException(nameof(grid));
        Tileset = tileset;
        Orientations = orientations;
        Color = color;
        Layer = layer;
    }

    public TilemapData Grid { get; }
    public TilesetAtlas? Tileset { get; }
    public TileOrientations? Orientations { get; }
    public uint Color { get; }
    public int Layer { get; }
}

/// <summary>
/// Builds one immutable draw list from the world: every named entity either
/// yields a draw command or a reason it was skipped. The camera shifts world
/// bounds into screen space; offscreen checks happen after that shift.
/// When tiles are given, every non-empty tile in the viewport emits one quad
/// before the entities (camera-culled, no per-tile entities needed): textured
/// through the atlas (tile value - 1 = local id) or flat colour without one.
/// </summary>
public static class FrameExtractor
{
    /// <summary>
    /// One draw list from the world with an optional single tile layer (see
    /// the multi-layer overload for stacks). Tile quads keep the historical
    /// "tile.X.Y" names and SortKey 0.
    /// </summary>
    public static DrawList Extract(
        World world, int viewportWidth, int viewportHeight, in Camera camera, TextureStore? textures = null,
        TilemapData? tiles = null, TilesetAtlas? tileset = null, TileOrientations? orientations = null,
        uint tileColor = 0xFFFFFFFF, int tileLayer = 0, FontStore? fonts = null)
    {
        IReadOnlyList<TilemapRenderLayer>? layers = tiles is null
            ? null
            : new[] { new TilemapRenderLayer(tiles, tileset, orientations, tileColor, tileLayer) };
        return ExtractAll(world, viewportWidth, viewportHeight, camera, textures, fonts, layers, stacked: false);
    }

    /// <summary>
    /// One draw list from the world with a multi-layer tile stack: each layer
    /// submits its own grid/atlas/colour/draw layer, quads carry
    /// "tile.L.X.Y" names (L = list index) and SortKey = list index so later
    /// layers paint over earlier ones inside one draw layer. An empty list
    /// draws no tiles.
    /// </summary>
    public static DrawList Extract(
        World world, int viewportWidth, int viewportHeight, in Camera camera,
        IReadOnlyList<TilemapRenderLayer> tileLayers,
        TextureStore? textures = null, FontStore? fonts = null)
        => ExtractAll(world, viewportWidth, viewportHeight, camera, textures, fonts, tileLayers, stacked: true);

    private static DrawList ExtractAll(
        World world, int viewportWidth, int viewportHeight, in Camera camera,
        TextureStore? textures, FontStore? fonts,
        IReadOnlyList<TilemapRenderLayer>? tileLayers, bool stacked)
    {
        var commands = new List<DrawCommand>();
        var texts = new List<TextCommand>();
        var skipped = new List<NotDrawn>();

        if (tileLayers is not null)
        {
            for (var i = 0; i < tileLayers.Count; i++)
            {
                var layer = tileLayers[i];
                ExtractTiles(
                    layer.Grid, layer.Tileset, layer.Orientations, layer.Color, layer.Layer,
                    stacked ? i.ToString() : null, stacked ? i : 0f,
                    camera, viewportWidth, viewportHeight, commands);
            }
        }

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
                ExtractText(entity, name, position, text, world, viewportWidth, viewportHeight, camera, texts, skipped, fonts);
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

            // Rotation is presentation: pass it through and use the rotated
            // corner AABB for the offscreen test.
            var rotation = 0f;
            var pivotX = 0f;
            var pivotY = 0f;
            if (world.Catalog.FindByName("Rotation") is not null &&
                world.TryGet<Rotation>(entity, out var spin))
            {
                rotation = spin.Degrees;
                pivotX = spin.PivotX;
                pivotY = spin.PivotY;
            }

            // Flips are presentation too: they mirror the quad about its
            // centre and change neither bounds nor occlusion.
            var flipX = false;
            var flipY = false;
            if (world.Catalog.FindByName("Flip") is not null &&
                world.TryGet<Flip>(entity, out var mirror))
            {
                flipX = mirror.X;
                flipY = mirror.Y;
            }

            var screen = rotation == 0f ? bounds : RotatedAabb(bounds, rotation, pivotX, pivotY);

            if (screen.Right <= 0f || screen.Bottom <= 0f ||
                screen.X >= viewportWidth || screen.Y >= viewportHeight)
            {
                skipped.Add(new NotDrawn(
                    entity.Id,
                    name,
                    "Offscreen",
                    $"rect {Inv(screen.X)},{Inv(screen.Y)} {Inv(screen.Width)}x{Inv(screen.Height)} " +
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

            // Dynamic in-layer ordering is opt-in per entity (the YSort
            // component); entities without it keep the historical key 0 and
            // therefore the plain (Layer, EntityId) order.
            var sortKey = 0f;
            if (world.Catalog.FindByName("YSort") is not null && world.TryGet<YSort>(entity, out var ySort))
                sortKey = ySort.Mode == 1 ? ySort.Key : position.Y + size.H;

            // Nine-patch presentation: expand into the 3x3 slice grid at
            // extraction time, so plain textured quads and the renderer stay
            // untouched. Slices are axis-aligned: Rotation/Flip cannot move
            // per-slice pivots, so oriented nine-slice entities are skipped.
            if (world.Catalog.FindByName("NineSlice") is not null &&
                world.TryGet<NineSlice>(entity, out var nineSlice))
            {
                if (rotation != 0f || flipX || flipY)
                {
                    skipped.Add(new NotDrawn(
                        entity.Id,
                        name,
                        "NineSliceOrientation",
                        "NineSlice does not support Rotation or Flip (slices are axis-aligned)"));
                    continue;
                }

                AddNineSlice(commands, entity.Id, name, sprite, bounds, textureName, source, nineSlice, sortKey, textures);
                continue;
            }

            commands.Add(new DrawCommand(
                entity.Id, name, sprite.Layer, bounds, sprite.Color, sprite.Alpha, textureName, source,
                rotation, pivotX, pivotY, flipX, flipY, sortKey));
        }

        commands.Sort(static (left, right) =>
        {
            var layer = left.Layer.CompareTo(right.Layer);
            if (layer != 0) return layer;
            var key = left.SortKey.CompareTo(right.SortKey);
            return key != 0 ? key : left.EntityId.CompareTo(right.EntityId);
        });

        // Occlusion culling: when a later opaque solid command fully covers an
        // earlier one, the earlier one can never show -- the later one paints
        // over every pixel it would touch. Dropping it changes no pixels (frame
        // hashes and golden frames stay valid) and costs less to render.
        // Textured commands never occlude: their texels may carry transparency.
        // Rotated commands sit out both roles: the axis-aligned Covers test is
        // not valid for them.
        for (var i = 0; i < commands.Count; i++)
        {
            var covered = commands[i];
            if (covered.Rotation != 0f) continue;
            for (var j = i + 1; j < commands.Count; j++)
            {
                var cover = commands[j];
                if (cover.Textured || cover.Alpha < 1f || cover.Rotation != 0f) continue;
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

    /// <summary>
    /// Emits the nine-patch slice grid for one entity. Source insets clamp
    /// proportionally inside the source rect, dest insets mirror them 1:1 and
    /// shrink proportionally inside the dest rect; zero/negative slices are
    /// dropped. An unresolved source (flat colour, or no store to size the
    /// whole texture) keeps the zero Source on every slice -- the renderer's
    /// plain fallback then applies per slice.
    /// </summary>
    private static void AddNineSlice(
        List<DrawCommand> commands, int entityId, string name, in Sprite sprite, in RectF dest,
        string? textureName, in RectF source, in NineSlice slice, float sortKey, TextureStore? textures)
    {
        var src = source;
        if (src.Width <= 0f || src.Height <= 0f)
            src = textureName is not null && textures?.TryGet(textureName) is { } texture
                ? new RectF(0f, 0f, texture.Width, texture.Height)
                : default;

        var left = MathF.Max(0f, slice.Left);
        var top = MathF.Max(0f, slice.Top);
        var right = MathF.Max(0f, slice.Right);
        var bottom = MathF.Max(0f, slice.Bottom);
        if (src.Width > 0f && left + right > src.Width)
        {
            var k = src.Width / (left + right);
            left *= k;
            right *= k;
        }

        if (src.Height > 0f && top + bottom > src.Height)
        {
            var k = src.Height / (top + bottom);
            top *= k;
            bottom *= k;
        }

        var dLeft = left;
        var dTop = top;
        var dRight = right;
        var dBottom = bottom;
        if (dLeft + dRight > dest.Width)
        {
            var k = dest.Width / (dLeft + dRight);
            dLeft *= k;
            dRight *= k;
        }

        if (dTop + dBottom > dest.Height)
        {
            var k = dest.Height / (dTop + dBottom);
            dTop *= k;
            dBottom *= k;
        }

        var destXs = new[] { dest.X, dest.X + dLeft, dest.Right - dRight, dest.Right };
        var destYs = new[] { dest.Y, dest.Y + dTop, dest.Bottom - dBottom, dest.Bottom };
        var srcXs = new[] { src.X, src.X + left, src.Right - right, src.Right };
        var srcYs = new[] { src.Y, src.Y + top, src.Bottom - bottom, src.Bottom };
        var resolved = src.Width > 0f && src.Height > 0f;

        for (var row = 0; row < 3; row++)
        {
            for (var col = 0; col < 3; col++)
            {
                var destRect = new RectF(
                    destXs[col], destYs[row], destXs[col + 1] - destXs[col], destYs[row + 1] - destYs[row]);
                if (destRect.Width <= 0f || destRect.Height <= 0f) continue;

                var srcRect = resolved
                    ? new RectF(
                        srcXs[col], srcYs[row], srcXs[col + 1] - srcXs[col], srcYs[row + 1] - srcYs[row])
                    : default;
                commands.Add(new DrawCommand(
                    entityId, name, sprite.Layer, destRect, sprite.Color, sprite.Alpha,
                    textureName, srcRect, 0f, 0f, 0f, false, false, sortKey));
            }
        }
    }

    /// <summary>True when the outer rect fully contains the inner one.</summary>
    private static bool Covers(in RectF outer, in RectF inner) =>
        outer.X <= inner.X &&
        outer.Y <= inner.Y &&
        outer.X + outer.Width >= inner.X + inner.Width &&
        outer.Y + outer.Height >= inner.Y + inner.Height;

    /// <summary>
    /// Axis-aligned bounding box of the quad rotated clockwise (Y-down) around
    /// its centre plus the pivot offset. Used for offscreen checks; the same
    /// corner transform the renderers apply.
    /// </summary>
    private static RectF RotatedAabb(in RectF bounds, float degrees, float pivotX, float pivotY)
    {
        var sin = SimMath.SinDegrees(degrees);
        var cos = SimMath.CosDegrees(degrees);
        var px = bounds.X + bounds.Width * 0.5f + pivotX;
        var py = bounds.Y + bounds.Height * 0.5f + pivotY;

        var minX = float.MaxValue;
        var minY = float.MaxValue;
        var maxX = float.MinValue;
        var maxY = float.MinValue;
        Span<(float X, float Y)> corners = stackalloc (float, float)[]
        {
            (bounds.X, bounds.Y),
            (bounds.Right, bounds.Y),
            (bounds.Right, bounds.Bottom),
            (bounds.X, bounds.Bottom)
        };
        foreach (var (x, y) in corners)
        {
            var dx = x - px;
            var dy = y - py;
            var rx = px + dx * cos - dy * sin;
            var ry = py + dx * sin + dy * cos;
            if (rx < minX) minX = rx;
            if (rx > maxX) maxX = rx;
            if (ry < minY) minY = ry;
            if (ry > maxY) maxY = ry;
        }
        return new RectF(minX, minY, maxX - minX, maxY - minY);
    }

    /// <summary>
    /// One draw command per non-empty tile in the viewport, camera-culled by
    /// the visible tile range so big maps cost only what the screen shows.
    /// Tile pixels carry no entity: EntityId 0 with "tile.X.Y" names (or
    /// "tile.L.X.Y" for stack layer L) keeps what-at answers and occlusion
    /// messages precise. Tile values map to atlas local ids as value - 1
    /// (ToTileBytes convention: 0 = empty, otherwise local id + 1).
    /// </summary>
    private static void ExtractTiles(
        TilemapData tiles, TilesetAtlas? tileset, TileOrientations? orientations,
        uint tileColor, int tileLayer, string? namePrefix, float sortKey,
        in Camera camera, int viewportWidth, int viewportHeight,
        List<DrawCommand> commands)
    {
        var tileSize = tiles.TileSize;
        var minX = Math.Max(0, (int)MathF.Floor(camera.X / tileSize));
        var minY = Math.Max(0, (int)MathF.Floor(camera.Y / tileSize));
        var maxX = Math.Min(tiles.Width - 1, (int)MathF.Floor((camera.X + viewportWidth - 1e-6f) / tileSize));
        var maxY = Math.Min(tiles.Height - 1, (int)MathF.Floor((camera.Y + viewportHeight - 1e-6f) / tileSize));

        for (var tileY = minY; tileY <= maxY; tileY++)
        {
            for (var tileX = minX; tileX <= maxX; tileX++)
            {
                var value = tiles.TileAt(tileX, tileY);
                if (value == 0) continue;

                var textured = tileset is not null;
                var orientation = orientations?.At(tileX, tileY) ?? default;
                commands.Add(new DrawCommand(
                    0, namePrefix is null ? $"tile.{tileX}.{tileY}" : $"tile.{namePrefix}.{tileX}.{tileY}", tileLayer,
                    new RectF(tileX * tileSize - camera.X, tileY * tileSize - camera.Y, tileSize, tileSize),
                    tileColor, 1f,
                    textured ? tileset!.Texture : null,
                    textured ? tileset!.SourceRect(value - 1) : default,
                    orientation.Degrees, 0f, 0f, orientation.FlipX, orientation.FlipY, sortKey));
            }
        }
    }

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
        List<NotDrawn> skipped,
        FontStore? fonts)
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

        float width, height;
        string? atlasTexture = null;
        IReadOnlyList<GlyphQuad>? glyphs = null;

        // Atlas text (TextFont) lays out through TextLayout into pre-placed
        // glyph quads; a plain Text keeps the historical 8x8 bitmap path.
        if (world.Catalog.FindByName("TextFont") is not null && world.TryGet<TextFont>(entity, out var textFont))
        {
            var atlas = fonts?.TryGet(textFont.Font);
            if (atlas is null)
            {
                skipped.Add(new NotDrawn(
                    entity.Id, name, "MissingFont", $"font '{textFont.Font}' is not loaded"));
                return;
            }

            var (inkWidth, blockHeight) = TextLayout.Measure(
                text.Value, atlas, text.Scale, textFont.WrapWidth, textFont.LineSpacing);
            width = textFont.WrapWidth > 0 ? textFont.WrapWidth * text.Scale : inkWidth;
            height = blockHeight;

            var placed = new List<GlyphQuad>();
            TextLayout.Place(
                text.Value, atlas, text.Scale, textFont.WrapWidth, textFont.Align, textFont.LineSpacing,
                position.X - camera.X, position.Y - camera.Y, placed);
            glyphs = placed;
            atlasTexture = atlas.Texture;
        }
        else
        {
            (width, height) = BitmapFont.Measure(text.Value, text.Scale);
        }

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

        texts.Add(new TextCommand(
            entity.Id, name, text.Value, bounds, text.Color, text.Alpha, text.Scale, atlasTexture, glyphs));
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
