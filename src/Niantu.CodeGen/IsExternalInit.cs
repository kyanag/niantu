// Polyfill so positional records compile on netstandard2.0 (required target for Roslyn generators).
namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit
    {
    }
}
