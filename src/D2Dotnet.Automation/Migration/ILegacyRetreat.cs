using D2Dotnet.Game;

namespace D2Dotnet.Automation.Migration;

// A migration seam (docs/architecture.md, section 12.1): the retreat (Survival.Retreat) moved at stage 26, before the
// town portal (Bot.TownPortalHome, stage 27), the travel and its routes (Bot.TravelTo and the act map, stage 32), the
// healer (Bot.HealInTown, stage 37) and the heartbeat's player read. The SampleBot's Bot implements it; it goes when the
// last of these moves.

/// <summary>What the retreat still borrows from the SampleBot's bot.</summary>
public interface ILegacyRetreat
{
    /// <summary>The player read anew (a safe point: the heartbeat's guards run).</summary>
    MainPlayer Player();

    /// <summary>The town of the act she is in.</summary>
    AreaId Town { get; }

    /// <summary>To town by town portal (cast, or one standing); true once in town.</summary>
    bool TownPortalHome(string why);

    /// <summary>True when the act's map has a way on foot from <paramref name="from"/> to the town.</summary>
    bool HasRouteToTown(AreaId from);

    /// <summary>Travels to <paramref name="area"/>, fighting on the way or not.</summary>
    void TravelTo(AreaId area, bool fight);

    /// <summary>Heals in town (the healer, below 90%).</summary>
    void HealInTown();
}
