namespace Niantu.Debug;

/// <summary>Thin exe shell: the stock `niantu-debug` server with the built-in games.</summary>
internal static class Program
{
    public static int Main(string[] args) => DebugHost.Run(args);
}
