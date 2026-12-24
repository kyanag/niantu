namespace Niantu.Cli;

/// <summary>Thin exe shell: the stock `niantu` CLI with the built-in games.</summary>
public static class Program
{
    public static int Main(string[] args) => CliHost.Run(args);
}
