using Niantu.Cli;
using Niantu.Debug;
using Niantu.Play;
using LifeSim;

// The game owns main(): full `niantu` command surface, real-time window under
// `play` (`play --headless` for the window-free smoke), debug JSON-RPC server
// under `debug-server`, and game-owned `selftest`.
if (args.Length > 0 && args[0] == "debug-server")
    return DebugHost.Run(args[1..], new LifeSimGame());

if (args.Length > 0 && args[0] == "play")
{
    Directory.SetCurrentDirectory(AppContext.BaseDirectory);
    return PlayHost.Run(args[1..], new LifeSimGame());
}

if (args.Length > 0 && args[0] == "selftest")
    return SelfTest.Run(new LifeSimGame());

return CliHost.Run(args, new LifeSimGame());
