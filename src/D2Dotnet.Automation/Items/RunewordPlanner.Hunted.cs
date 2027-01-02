using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// The bases of the runewords whose last runes the Countess has yet to drop.
public sealed partial class RunewordPlanner
{
    /// <summary>
    /// What a base is wanted for: the best runeword the runes owned make in it, else the one whose missing runes the Countess is run for
    /// (<see cref="AimedAt"/>), else a runeword worn that is clearly better in it, for when its runes are there; null for none.
    /// </summary>
    // (Osmund went to the Countess for a Sol, the last rune of Insight, for hours, and left a Halberd with four sockets lying on the way, for their
    // runes made nothing in it yet; once the rune was there the base would not have been; run4572 06:10:58, 31 December 2026.)
    internal RunewordPlan? WantedIn(Item @base) => BestFor(@base) ?? HuntedIn(@base) ?? RemadeIn(@base, Look());

    // The runeword worn, the character's or the mercenary's, that is clearly better in a base that has its sockets, whatever runes are there.
    // (Of 337 bases on the ground in 80 runs an Ornate Armor was the one worth having for a Smoke worn in a Studded Leather; a good base is rarer than a rune:
    // 2 January 2027.)
    private RunewordPlan? RemadeIn(Item @base, (Dictionary<ItemId, int> Owned, Worn Worn) look)
    {
        if (!IsPlain(@base) || _refused.Contains(@base.Id) || Sockets(@base) is not > 1)
            return null;
        var (owned, worn) = look;
        return worn.Equipped.Concat(worn.Wears).Where(i => i.IsRuneword).Select(_data.RunewordCatalog.MadeIn).OfType<RunewordInfo>().DistinctBy(r => r.Key)
            .Where(r => Fits(r, @base)).Select(r => BestSocketed(@base, @base, owned, worn, [r])).OfType<RunewordPlan>()
            .Where(p => p.Gain >= WorthATrip && HasMade(p, worn)).MaxBy(p => p.Gain);
    }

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
