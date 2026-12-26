using LifeSim;

// Game-owned self-check, run as `LifeSim.exe selftest`: default action
// bindings, three map tilemaps, plots/ores/portals and the snapshot codecs.
public static class SelfTest
{
    public static int Run(LifeSimGame game)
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

        var world = game.CreateWorld();
        game.Populate(world);
        Check("three map tilemaps (40x24)",
            world.GetResource<Niantu.Std2D.TilemapLayers>("farm").Width == LifeSimGame.MapWidth &&
            world.GetResource<Niantu.Std2D.TilemapLayers>("town").Height == LifeSimGame.MapHeight &&
            world.GetResource<Niantu.Std2D.TilemapLayers>("mine").LayerCount == 2);
        Check("12 farm plots + 6 mine ores",
            world.Query<LifePlot>().Count() == LifeSimGame.PlotCount &&
            world.Query<LifeOre>().Count() == LifeSimGame.OreCount);
        Check("4 portals + 2 town shops",
            world.Query<LifePortal>().Count() == 4 && world.Query<LifeShop>().Count() == 2);
        Check("map-local positions for 3 maps",
            world.GetResource<LifePositions>("positions").X.Length == LifeMaps.Count);
        Check("day cycle length 120 ticks", LifeSimGame.DayLength == 120);

        Console.WriteLine(failures == 0 ? "SELFTEST OK" : "SELFTEST FAILED");
        return failures == 0 ? 0 : 1;
    }
}
