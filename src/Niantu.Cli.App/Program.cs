using Niantu.Cli;
using Niantu.Games;

// The stock `niantu` CLI: the full command surface over the built-in games.
// External games own main() and register themselves instead
// (docs/migration-plan.md §7).
GameCatalog.RegisterBuiltins(Builtins.Games);
return CliHost.Run(args);
