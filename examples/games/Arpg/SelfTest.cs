using Arpg;

// Game-owned self-check, run as `Arpg.exe selftest`. Guards are properties of
// this game (playability + content + projection entities), not of the engine.
public static class SelfTest
{
    public static int Run(ArpgGame game)
    {
        var failures = 0;
        void Check(string label, bool ok)
        {
            Console.WriteLine((ok ? "PASS  " : "FAIL  ") + label);
            if (!ok) failures++;
        }

        var map = Niantu.Input.ActionMap.Default();
        foreach (var action in game.Actions)
            Check(
                "default action map binds '" + action + "'",
                map.Bindings.Values.Contains(action) || map.Buttons.Values.Contains(action) ||
                map.Wheels.Values.Contains(action));

        Check("affix content table loaded (4 rows)", ArpgContent.Affixes.Count == 4);
        Check("affix ids unique", ArpgContent.Affixes.Entries.Select(e => e.Id).Distinct().Count() == 4);

        var world = game.CreateWorld();
        game.Populate(world);
        Check("minimap room bars = 36", world.Query<ArpgRoomBar>().Count() == ArpgGame.MaxRooms * 4);
        Check("minimap enemy dot slots = 80", world.Query<ArpgEnemyDot>().Count() == ArpgGame.MiniDotSlots);

        Console.WriteLine(failures == 0 ? "SELFTEST OK" : "SELFTEST FAILED");
        return failures == 0 ? 0 : 1;
    }
}
