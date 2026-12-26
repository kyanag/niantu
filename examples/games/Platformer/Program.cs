using Niantu.Cli;
using Niantu.Debug;
using Niantu.Play;
using Niantu.Games.Platformer;

// The game owns main(): the full `niantu` command surface first, and the
// debug server (JSON-RPC on stdio, same 21-tool MCP surface) under
// `debug-server`, so debug/start binds this game by id.
if (args.Length > 0 && args[0] == "debug-server")
    return DebugHost.Run(args[1..], new PlatformerGame());

// Real-time window host (SDL3) with this game bound; `play --headless` is the
// window-free smoke form. The hosts mount textures/ and fonts/ from the
// working directory -- `play` mounts from next to the exe instead, so the
// game plays from any working directory (double-click, shortcut, any shell).
if (args.Length > 0 && args[0] == "play")
{
    Directory.SetCurrentDirectory(AppContext.BaseDirectory);
    return PlayHost.Run(args[1..], new PlatformerGame());
}

// Game-owned self-check (playability guards) before the host verbs.
if (args.Length > 0 && args[0] == "selftest")
    return SelfTest.Run(new PlatformerGame());

return CliHost.Run(args, new PlatformerGame());
