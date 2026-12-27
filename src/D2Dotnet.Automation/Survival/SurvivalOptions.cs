namespace D2Dotnet.Automation.Survival;

/// <summary>A life level (percent) for each difficulty.</summary>
/// <param name="Normal">In Normal (and when the difficulty is not known yet).</param>
/// <param name="Nightmare">In Nightmare.</param>
/// <param name="Hell">In Hell.</param>
public sealed record LifeByDifficulty(int Normal, int Nightmare, int Hell)
{
    /// <summary>The level for <paramref name="difficulty"/>; Normal's when it is not known.</summary>
    public int For(Difficulty? difficulty) => difficulty switch
    {
        Difficulty.Hell => Hell,
        Difficulty.Nightmare => Nightmare,
        _ => Normal,
    };
}

/// <summary>
/// What <see cref="DefaultSurvivalPolicy"/> reckons with: the potion controllers of their life and mana, how long each way out
/// takes, and what monsters may do to them that they have not done yet. No level of life makes them leave by itself: the character leaves
/// when what the character has cannot keep their life above <see cref="HardestBlow"/> for as long as the way out takes.
/// </summary>
public sealed record SurvivalOptions
{
    /// <summary>Their life: healing potions.</summary>
    public VitalSettings Life { get; init; } = new()
    {
        Wanted = 75,
        DrinkBelow = 70,
        Gains = new() { Proportional = 0.2, Integral = 0.02, Derivative = 1, DerivativeFilter = TimeSpan.FromSeconds(1.2) },
    };

    /// <summary>
    /// Their mana: mana potions, in a fight only (mana spent teleporting comes back on its own). What the character spends is as lumpy as
    /// their casts, so it is followed more slowly.
    /// </summary>
    public VitalSettings Mana { get; init; } = new()
    {
        Wanted = 50,
        DrinkBelow = 30,
        Gains = new() { Proportional = 0.2, Integral = 0.02, Derivative = 1, DerivativeFilter = TimeSpan.FromSeconds(1.5) },
    };

    /// <summary>
    /// Out of the game takes this long from the decision, the wait for the next check in it: the menu's key stops an offline
    /// game (0.3 to 0.5 s from the decision to the menu in the logs of 2026-12-14, a check each 0.1 to 0.3 s).
    /// </summary>
    public TimeSpan QuitTakes { get; init; } = TimeSpan.FromSeconds(0.8);

    /// <summary>
    /// A hop away out of them takes this long under their blows: the first Teleport's cast and the wait for them to move, some
    /// 0.4 s in the logs of runs 2777 and 2778 (a second hop is cast from a landing clear of them).
    /// </summary>
    public TimeSpan HopAwayTakes { get; init; } = TimeSpan.FromSeconds(0.5);

    /// <summary>
    /// The life, in percent, a hop away must leave them, the worst second of late struck once more as it is cast: for a shot still on its way.
    /// The landing is out of reach of them all, so the way out of the game after it is not counted.
    /// </summary>
    public double HopAwayLeaves { get; init; } = 10;

    /// <summary>
    /// A new town portal opened and entered (909 of them in the runs 3600 to 3910: in after 1.5 s at the
    /// median, 1.7 s at one in ten).
    /// </summary>
    public TimeSpan PortalTakes { get; init; } = TimeSpan.FromSeconds(1.7);

    /// <summary>The click on a portal that stands already and the step through it, the first six steps to it in it.</summary>
    public TimeSpan StandingPortalTakes { get; init; } = TimeSpan.FromSeconds(0.7);

    /// <summary>One teleport to a portal that stands.</summary>
    public TimeSpan HopTakes { get; init; } = TimeSpan.FromSeconds(0.4);

    /// <summary>How fast the character runs to a portal that stands, subtiles a second.</summary>
    public double RunSpeed { get; init; } = 9;

    /// <summary>
    /// Once the potions do not keep up, the character goes to town this much before the portal would be too late; the time in which a
    /// kill or a step back may still turn the fight.
    /// </summary>
    public TimeSpan PortalSlack { get; init; } = TimeSpan.FromSeconds(0.5);

    /// <summary>
    /// The life (percent) always kept for one blow more than was seen coming, by difficulty (in Nightmare the Smith took them
    /// from 26% to dead before the next read).
    /// </summary>
    public LifeByDifficulty HardestBlow { get; init; } = new(Normal: 12, Nightmare: 22, Hell: 30);

    /// <summary>
    /// The life (percent) monsters near them are taken to cost them a second while nothing was lost yet: the first blows of a
    /// fight come before there is a rate to measure.
    /// </summary>
    public LifeByDifficulty ExpectedLoss { get; init; } = new(Normal: 2, Nightmare: 4, Hell: 6);

    /// <summary>The life (percent) below which the character, farming gold with nothing to drink, goes to town to heal while no monster is near.</summary>
    public LifeByDifficulty FarmHomeBetweenFights { get; init; } = new(Normal: 50, Nightmare: 60, Hell: 70);

    /// <summary>
    /// The same beside an act boss in their level, where the character leaves through their portal and they keep their wounds (Mephisto's
    /// lightning: 65% to dead in 4 seconds, short of a portal 9 steps off).
    /// </summary>
    public int ActBossLoss { get; init; } = 14;

    /// <summary>The same beside a super unique in such a level (the High Council took them from 50% to dead in 3 seconds).</summary>
    public int SuperUniqueLoss { get; init; } = 11;

    /// <summary>The life (percent) kept for one blow of such a boss.</summary>
    public int BossBlow { get; init; } = 30;

    /// <summary>
    /// On the way to their own portal standing in a boss's level, within 40: only this much is kept, since leaving the game
    /// gives the boss all their life back.
    /// </summary>
    public int BlowBesideOwnPortal { get; init; } = 5;

    /// <summary>
    /// Cursed with one that multiplies what the character takes (Amplify Damage, Decrepify, Lower Resist) and a monster within 10: this
    /// much more life is kept for a blow with a unique or a champion about (a cursed unique Afflicted took them from 55% to 1%
    /// in a second in Nightmare's Catacombs) or <see cref="CurseCrowd"/> of them; half as much with half as many, and none for
    /// fewer.
    /// </summary>
    public int CurseMargin { get; init; } = 14;

    /// <summary>How many monsters within 15 make the whole <see cref="CurseMargin"/> count.</summary>
    // (Nightmare, run 2659 at 04:34:27: out of the game at 59% life, cursed, with one plain monster near.)
    public int CurseCrowd { get; init; } = 6;

    /// <summary>
    /// Six or more within 5 of a build that fights from afar, past Normal: this much more is kept for a blow, as their blows
    /// break off the cast that would get them out (Nightmare's Plains of Despair: 69% with twelve on them, dead 3 s later).
    /// </summary>
    public int HemmedInMargin { get; init; } = 12;

    /// <summary>How long a rejuvenation takes to show: till then the character neither drinks another nor leaves for want of it.</summary>
    public TimeSpan RejuvenationShows { get; init; } = TimeSpan.FromSeconds(0.7);
}
