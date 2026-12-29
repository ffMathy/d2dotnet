using D2Dotnet.Game;

namespace D2Dotnet.Automation.Survival;

// Stage 26 of the architecture's migration (.claude/rules/roles-and-registration.md): the retreat's numbers, today's values (the SampleBot's Bot.Retreat and
// its table Bot.HitAndRun; stage 69, step 5: that table deleted, the bot passing these defaults).

/// <summary>The retreat's rules (.claude/rules/roles-and-registration.md): the hit-and-run levels and the avoidance window.</summary>
public sealed class RetreatOptions
{
    /// <summary>
    /// The levels fought hit and run from their own standing portal (out through it when life runs low, back with the foes
    /// still hurt, since a level with no player in it stands still): the act bosses' lairs, Travincal, where the High
    /// Council's fire killed them three times in a row at level 28, the Plains of Despair, where Izual has more life than
    /// any act boss and got it all back with each new game, and the River of Flame, where Hephasto stands among some forty. A retreat from one never avoids it, and the town visit
    /// after it is a quick one.
    /// </summary>
    // (Six tries at Hephasto in Hell, each ended by a new game with all of them back: the last with them alone and at 53 %, the character at 45 % and no portal
    // to go home by; run4244 10:13:41, 27 December 2026.)
    public ISet<AreaId> HitAndRunAreas { get; init; } = new HashSet<AreaId>
    {
        AreaId.CatacombsLevel4, AreaId.DurielsLair, AreaId.DuranceOfHateLevel3, AreaId.ChaosSanctuary,
        AreaId.ThroneOfDestruction, AreaId.WorldstoneChamber, AreaId.Travincal, AreaId.PlainsOfDespair,
        AreaId.RiverOfFlame,
    };

    /// <summary>Whether a town portal opened in <paramref name="area"/> undoes the fight there: none is left standing for it, nor brought along into it.</summary>
    /// <param name="area">The level.</param>
    // (The Ancients: any portal turns the three to stone again, whole. Woken without a hard modifier at the seventh roll, and stone 2 s later by the portal opened for every boss;
    // run4410 07:37:09-07:37:11, 29 December 2026.)
    internal static bool PortalUndoesFight(AreaId area) => area == AreaId.ArreatSummit;

    /// <summary>A second retreat from the same area within this long avoids the area (3 minutes).</summary>
    public TimeSpan RepeatWithin { get; init; } = TimeSpan.FromMinutes(3);

    /// <summary>How long an area retreated from twice is avoided (10 minutes).</summary>
    public TimeSpan AvoidFor { get; init; } = TimeSpan.FromMinutes(10);
}
