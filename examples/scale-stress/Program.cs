using Niantu.Cli;
using Niantu.Debug;
using ScaleStress;

// The game owns main(): the full `niantu` command surface first, and the
// debug server (JSON-RPC on stdio, same 21-tool MCP surface) under
// `debug-server`, so debug/start binds this game by id.
if (args.Length > 0 && args[0] == "debug-server")
    return DebugHost.Run(args[1..], new ScaleStressGame());

return CliHost.Run(args, new ScaleStressGame());
