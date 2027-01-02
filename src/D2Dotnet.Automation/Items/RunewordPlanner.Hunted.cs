using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// The bases of the runewords whose last runes the Countess has yet to drop.
public sealed partial class RunewordPlanner
{
    /// <summary>
    /// What a base is wanted for: the best runeword the runes owned make in it, else the one whose missing runes the Countess is run for
    /// (<see cref="AimedAt"/>); null for neither.
    /// </summary>
    // (Osmund went to the Countess for a Sol, the last rune of Insight, for hours, and left a Halberd with four sockets lying on the way, for their
    // runes made nothing in it yet; once the rune was there the base would not have been; run4572 06:10:58, 31 December 2026.)
    internal RunewordPlan? WantedIn(Item @base) => BestFor(@base) ?? HuntedIn(@base);

    private RunewordPlan? HuntedIn(Item @base)
    {
        if (AimedAt is not { Plan: var aimed } || !IsPlain(@base) || _refused.Contains(@base.Id) || SureSockets(@base) is not { } sure || !Fits(aimed.Runeword, sure.Socketed))
            return null;
        var (owned, worn) = Look();
        // (Every rune there: what is made then is the other rule's to say.)
        if (aimed.Runeword.Runes.GroupBy(r => r).All(g => owned.GetValueOrDefault(g.Key) >= g.Count()))
            return null;
        return BestSocketed(@base, sure.Socketed, owned, worn, [aimed.Runeword]) is { Gain: >= WorthATrip } plan && plan.ForMercenary == aimed.ForMercenary
            ? plan with { Route = sure.Route } : null;
    }

    // The base with the sockets it has, or those Larzuk is sure to give it while their reward waits; null when neither is known. (The cube's are a roll.)
    private (Item Socketed, SocketRoute Route)? SureSockets(Item @base)
    {
        if (Sockets(@base) is not { } sockets)
            return null;
        if (sockets > 0)
            return (@base, SocketRoute.Socketed);
        if (@base.Info is not { MaxSockets: > 1 } kind || Routes() is { Larzuk: false, Below: null })
            return null;
        return _data.SocketRules.Caps(kind, _data.SocketRules.LeastItemLevel(_gear.Difficulty)) is [var most] ? (Planned(kind, most), SocketRoute.Larzuk) : null;
    }
}
