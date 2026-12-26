using Party;

// Game-owned self-check, run as `Party.exe selftest`: default action bindings,
// dialogue content table and the state entities of the ④ comparison twin.
public static class SelfTest
{
    public static int Run(PartyGame game)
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

        Check("dialogue content table loaded (5 nodes)", PartyContent.Nodes.Count == 5);
        Check("quest-gated choices present",
            PartyContent.Nodes.Entries[0].Value.Choices.Length == 3 &&
            PartyContent.Nodes.Entries[0].Value.Choices[1].RequireStage == 2);

        var world = game.CreateWorld();
        game.Populate(world);
        Check("dialog + history entities",
            !world.FindByName("dialog").IsNone && !world.FindByName("history").IsNone);
        Check("party leader + 2 followers",
            world.Query<PartyMember>().Count() == 3 &&
            world.Query<PartyFoe>().Count() == 3);

        Console.WriteLine(failures == 0 ? "SELFTEST OK" : "SELFTEST FAILED");
        return failures == 0 ? 0 : 1;
    }
}
