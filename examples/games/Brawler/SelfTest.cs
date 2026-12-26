using Brawler;
using Niantu.Std2D;

// Game-owned self-check, run as `Brawler.exe selftest`: default action
// bindings, street tilemap, lane YSort fighters/props and combo/hitstop rules.
public static class SelfTest
{
    public static int Run(BrawlerGame game)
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
        Check("640x180 street tilemap (40x12)",
            world.GetResource<TilemapLayers>("street").Width == 40 &&
            world.GetResource<TilemapLayers>("street").Height == 12);
        Check("player with YSort on fighter layer",
            world.TryGet<YSort>(world.FindByName("player"), out var ysort) &&
            ysort.Mode == 0 &&
            world.Get<Sprite>(world.FindByName("player")).Layer == 3);
        Check("4 YSort lane props", world.Query<BrawlerProp>().Count() == 4);
        Check("3 lanes / 3 waves / 8 enemies",
            BrawlerRules.LaneCount == 3 && BrawlerRules.WaveCount == 3 &&
            BrawlerRules.TotalEnemies == 2 + 3 + 3);
        Check("3-hit combo damage & hitstop ramp",
            BrawlerRules.ComboDamage(1) < BrawlerRules.ComboDamage(2) &&
            BrawlerRules.ComboDamage(2) < BrawlerRules.ComboDamage(3) &&
            BrawlerRules.ComboHitstop(3) > BrawlerRules.ComboHitstop(1));
        Check("7 systems in fixed tick order", game.CreateSchedule().Systems.Count == 7);

        Console.WriteLine(failures == 0 ? "SELFTEST OK" : "SELFTEST FAILED");
        return failures == 0 ? 0 : 1;
    }
}
