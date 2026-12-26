using Niantu.Cli;
using Niantu.Debug;
using Niantu.Play;
using Arpg;

// The game owns main(): the full `niantu` command surface first, the real-time
// window under `play` (SDL3; `play --headless` is the window-free smoke form),
// and the debug server (JSON-RPC on stdio) under `debug-server`.
if (args.Length > 0 && args[0] == "debug-server")
    return DebugHost.Run(args[1..], new ArpgGame());

if (args.Length > 0 && args[0] == "play")
{
    Directory.SetCurrentDirectory(AppContext.BaseDirectory);
    return PlayHost.Run(args[1..], new ArpgGame());
}

if (args.Length > 0 && args[0] == "selftest")
    return SelfTest.Run(new ArpgGame());

return CliHost.Run(args, new ArpgGame());
