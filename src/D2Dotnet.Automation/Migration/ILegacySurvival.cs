using D2Dotnet.Automation.Survival;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Migration;

// A migration seam (docs/architecture.md, section 12.1): the survival check (Survival.SurvivalCheck) moved at stage 25,
// before what it reads the game through (the SampleBot's Enemies, OwnPortalHere, the hit-and-run levels, the retreat
// under way, gold farming, the belt layout's surplus: Bot.SurvivalContextOf), the heartbeat's player read (Bot.Player)
// and the diagnostics of a big blow (Bot.Surroundings, Bot.Proof). The SampleBot's Bot implements it; it goes when the
// last of these moves.

/// <summary>What the survival check still borrows from the SampleBot's bot.</summary>
public interface ILegacySurvival
{
    /// <summary>
    /// The survival context at a check, read as the old tree read it: the enemies within 30, her own portal only in a
    /// hit-and-run level, the belt and the inventory. <see cref="SurvivalContext.LifeSeen"/> and
    /// <see cref="SurvivalContext.Timers"/> are left empty: the check fills them in.
    /// </summary>
    SurvivalContext ReadSurvival(MainPlayer player);

    /// <summary>The player read anew (a safe point: the heartbeat's guards run).</summary>
    MainPlayer Player();

    /// <summary>The living enemies within <paramref name="range"/> of <paramref name="from"/>.</summary>
    IEnumerable<Monster> Enemies(Point from, int range);

    /// <summary>What is round <paramref name="at"/>, in words, for the log.</summary>
    string Surroundings(Point at);

    /// <summary>A screenshot of a moment worth proving (the trail's).</summary>
    void Proof(string moment);
}
