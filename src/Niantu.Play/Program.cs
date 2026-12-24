namespace Niantu.Play;

/// <summary>Thin exe shell: the stock `niantu-play` window with the built-in games.</summary>
internal static class Program
{
    public static int Main(string[] args) => PlayHost.Run(args);
}
