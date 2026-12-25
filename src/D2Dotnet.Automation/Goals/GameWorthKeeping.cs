using D2Dotnet.Automation.Quests.Act4;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Town;

namespace D2Dotnet.Automation.Goals;

/// <summary>
/// Whether leaving the game would lose something done in it, so that what begins a new one (a trip to an easier difficulty's shops, a round of
/// the Countess) waits: a boss left hurt with a town portal standing beside it, a quest
/// broken off for town with the portal back to it open, or the way to Diablo begun.
/// </summary>
// (Off to Normal's shops for a Broad Sword with Andariel at 56 % and the portal to it open, which the next game's has whole again: run4076 09:11:11,
// 25 December 2026. Only the Chaos Sanctuary was asked about before.)
// (And a quest broken off: out of the River of Flame for mana, the way to Diablo half cleared and the portal open, to three rounds of the Countess and
// ten minutes later over the same ground again; run4114 20:58:22; and out of the Flayer Jungle to a shop trip, run4023 20:15:58.)
public sealed class GameWorthKeeping(PortalTracker portal, RetreatOptions retreat, ChaosSanctuaryProgress chaos)
{
    /// <summary>True while a town portal of the character's stands where a boss is fought by coming back to it (<see cref="RetreatOptions.HitAndRunAreas"/>).</summary>
    public bool BossWaits => portal.Area is { } there && retreat.HitAndRunAreas.Contains(there);

    /// <summary>True while the game is not to be left.</summary>
    public bool Now => BossWaits || portal.QuestWaits || chaos.KeepsGame;
}
