using Niantu.Abstractions;
using Niantu.Assets;
using Niantu.Debug;
using Niantu.Games;
using Niantu.Headless;

namespace Niantu.Debug;

/// <summary>
/// Public debug-server entry (docs/migration-plan.md slice 3): long-lived
/// newline-delimited JSON-RPC 2.0 on stdio, speaking both the native
/// `debug/*` methods and the MCP protocol. Hosts own their main() and hand
/// their games here -- `DebugHost.Run(args, new MyGame())` -- so `debug/start`
/// binds them by id. Pipe requests in, read one response line per request out.
/// </summary>
public static class DebugHost
{
    public static int Run(string[] args, params IGame[] games)
    {
        int? tcpPort = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--help" or "-h":
                    PrintHelp();
                    return 0;
                case "--version":
                    Console.WriteLine(CrashBundleBuilder.EngineVersion);
                    return 0;
                case "--tcp":
                    if (i + 1 >= args.Length)
                    {
                        Console.Error.WriteLine("error (usage): option '--tcp' requires a port number");
                        return 2;
                    }
                    if (!int.TryParse(args[++i], out var port) || port < 0 || port > 65535)
                    {
                        Console.Error.WriteLine("error (usage): '--tcp' expects a port number 0..65535");
                        return 2;
                    }
                    tcpPort = port;
                    break;
                default:
                    Console.Error.WriteLine($"error (usage): unknown option '{args[i]}'; run with --help");
                    return 2;
            }
        }

        // Explicitly registered games sit ahead of the built-ins
        // (registration order = priority); duplicate ids fail fast.
        foreach (var game in games)
        {
            try
            {
                GameCatalog.Register(game);
            }
            catch (InvalidOperationException exception)
            {
                Console.Error.WriteLine($"error (usage): {exception.Message}");
                return 2;
            }
        }

        // Host assets mount from the working directory (like the CLI and
        // niantu-play): `textures/` images and `fonts/` atlas fonts.
        var textures = new TextureStore();
        var fonts = new FontStore();
        TextureLoader.LoadDir("textures", textures);
        FontLoader.LoadDir("fonts", fonts, textures);
        var protocol = new DebugProtocol { Textures = textures, Fonts = fonts };
        if (tcpPort is not null) return ServeTcp(protocol, tcpPort.Value);

        while (true)
        {
            var line = Console.In.ReadLine();
            if (line is null) break;
            if (string.IsNullOrWhiteSpace(line)) continue;

            string? response;
            try
            {
                response = protocol.HandleLine(line);
            }
            catch (Exception exception)
            {
                response = DebugProtocol.RuntimeErrorLine(exception);
            }

            if (response is not null)
            {
                Console.Out.WriteLine(response);
                Console.Out.Flush();
            }
        }

        return 0;
    }

    private static int ServeTcp(DebugProtocol protocol, int port)
    {
        using var server = new DebugTcpServer(protocol, port);
        server.Start();
        Console.Error.WriteLine(
            $"niantu-debug listening on 127.0.0.1:{server.Port} (newline-delimited JSON-RPC; sessions shared across connections)");

        var exit = new ManualResetEventSlim();
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            exit.Set();
        };
        exit.Wait();
        return 0;
    }

    private static void PrintHelp()
    {
        Console.WriteLine("""
            niantu-debug: long-lived debug session over JSON-RPC 2.0

            usage: niantu-debug [--tcp PORT] [--help] [--version]

            Without --tcp: reads one JSON-RPC request per line from stdin and
            writes one response line per request to stdout. With --tcp PORT:
            serves the same newline-delimited protocol on 127.0.0.1:PORT to any
            number of clients (sessions are shared across connections).

            Two method families:

              debug/*      start, state, describe, step, continue, query,
                           watch, unwatch, watches, events, explain,
                           why-died, why-not-visible, what-at, snapshot,
                           restore, replay, crash-bundle, sessions, close
              MCP          initialize, tools/list, tools/call, ping
                           (every MCP tool maps onto a debug method)

            Multi-session: every call accepts an optional "sessionId"; start and
            restore create sessions (start {"sessionId":"s2"} opens another one),
            sessions lists them, close ends one. Breakpoints for continue:
            stopWhen (terms joined with &&), stopOnEvent / stopOnEventSource,
            untilTick, or registered watches.

            example (PowerShell):
              '{"jsonrpc":"2.0","id":1,"method":"debug/start","params":{"seed":42}}' |
                niantu-debug
            """);
    }
}
