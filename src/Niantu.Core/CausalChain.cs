namespace Niantu.Core;

/// <summary>Causal-chain queries over the structured event trace.</summary>
public static class CausalChain
{
    /// <summary>Root cause first, then each effect, ending at the target's latest death.</summary>
    public static IReadOnlyList<SimEvent>? WhyDied(EventTrace trace, string target = "player")
    {
        SimEvent? died = null;
        foreach (var simEvent in trace.Events)
        {
            if (simEvent.Type == "died" && simEvent.Source == target) died = simEvent;
        }
        return died is null ? null : trace.Chain(died.Id);
    }
}
