using Niantu.Debug;
using Niantu.Games;

// The stock `niantu-debug` host: the debug server (JSON-RPC / stdio, same
// 21-tool MCP surface) over the built-in games. External games own main()
// and register themselves instead (docs/migration-plan.md §7).
GameCatalog.RegisterBuiltins(Builtins.Games);
return DebugHost.Run(args);
