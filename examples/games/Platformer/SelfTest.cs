namespace Niantu.Games.Platformer;

// Game-owned self-check, run as `Platformer.exe selftest` (the game owns
// main(), so it can add verbs next to the host surface). These guards are
// properties of this game -- not of the engine -- and travel with the game's
// verification line (verify.ps1).
public static class SelfTest
{
    public static int Run(PlatformerGame game)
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

        Console.WriteLine(failures == 0 ? "SELFTEST OK" : "SELFTEST FAILED");
        return failures == 0 ? 0 : 1;
    }
}
