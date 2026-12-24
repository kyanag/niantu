using Niantu.Games;
using Niantu.Play;

// The stock `niantu-play` host: windowed play of the built-in games.
// External games own main() and register themselves instead
// (docs/migration-plan.md §7).
GameCatalog.RegisterBuiltins(Builtins.Games);
return PlayHost.Run(args);
