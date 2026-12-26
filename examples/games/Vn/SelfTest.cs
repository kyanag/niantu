using Niantu.Abstractions;
using Niantu.Assets;
using Niantu.Std2D;

namespace Niantu.Games.VisualNovel;

// Game-owned self-check, run as `Vn.exe selftest` (the game owns main(), so
// it can add verbs next to the host surface). These guards are properties of
// this game -- not of the engine -- and travel with the game's verification
// line (verify.ps1).
public static class SelfTest
{
    public static int Run(VnGame game)
    {
        var failures = 0;
        void Check(string label, bool ok)
        {
            Console.WriteLine((ok ? "PASS  " : "FAIL  ") + label);
            if (!ok) failures++;
        }

        // Playability: every declared action must be reachable from the
        // default action map, otherwise the real-time window cannot play.
        var map = Niantu.Input.ActionMap.Default();
        foreach (var action in game.Actions)
        {
            Check(
                "default action map binds '" + action + "'",
                map.Bindings.Values.Contains(action) || map.Buttons.Values.Contains(action));
        }

        // Asset coverage: every TextureRef the world spawns must resolve from
        // the shipped textures/ (the same mount rule `play` uses), or the
        // scene renders blank at runtime.
        var textures = new TextureStore();
        var textureDir = Path.Combine(AppContext.BaseDirectory, "textures");
        if (!Directory.Exists(textureDir)) textureDir = "textures";
        TextureLoader.LoadDir(textureDir, textures);

        var world = game.CreateWorld();
        game.Populate(world);
        var missingTextures = new SortedSet<string>();
        foreach (var entity in world.Query<TextureRef>())
        {
            if (world.TryGet<TextureRef>(entity, out var textureRef) &&
                textures.TryGet(textureRef.Name) is null)
                missingTextures.Add(textureRef.Name);
        }

        foreach (var name in missingTextures)
            Console.WriteLine("      missing texture '" + name + "'");
        Check(
            "textures cover every TextureRef (" + missingTextures.Count + " missing)",
            missingTextures.Count == 0);

        // Charset coverage: every string the script can show needs a glyph in
        // the shipped atlas (fonts/cjk-sample next to the exe), or the dialog
        // renders tofu at runtime.
        var fonts = new FontStore();
        var fontDir = Path.Combine(AppContext.BaseDirectory, "fonts");
        if (!Directory.Exists(fontDir)) fontDir = "fonts";
        Check("font atlas directory exists (" + fontDir + ")", Directory.Exists(fontDir));
        FontLoader.LoadDir(fontDir, fonts, textures);

        var atlas = fonts.TryGet(VnGame.Font);
        Check("atlas '" + VnGame.Font + "' loads", atlas is not null);
        if (atlas is not null)
        {
            var texts = new List<string> { "结局：" };
            foreach (var node in VnScript.Nodes)
            {
                texts.Add(node.Speaker);
                texts.AddRange(node.Lines);
                if (node.Ending is not null) texts.Add(node.Ending);
                if (node.Choices is not null)
                    foreach (var choice in node.Choices) texts.Add(choice.Label);
            }

            var missing = new SortedSet<char>();
            foreach (var text in texts)
                foreach (var ch in text)
                    if (atlas.Find(ch) is null) missing.Add(ch);

            foreach (var ch in missing)
                Console.WriteLine("      missing glyph U+" + ((int)ch).ToString("X4") + " ('" + ch + "')");
            Check(
                "atlas covers every VN string (" + missing.Count + " missing)",
                missing.Count == 0);
        }

        Console.WriteLine(failures == 0 ? "SELFTEST OK" : "SELFTEST FAILED");
        return failures == 0 ? 0 : 1;
    }
}
