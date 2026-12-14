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
/// The thresholds of <see cref="DefaultSurvivalPolicy"/> (docs/architecture.md, sections 5.4 and 5.8): today's tuned
/// numbers, each learned from a death or a stall of the SampleBot (Bot.Survival's DrinkIfNeeded, moved at stage 24).
/// </summary>
public sealed record SurvivalOptions
{
    /// <summary>
    /// The life below which she leaves with monsters about, by difficulty: a quarter in Normal; more beyond, where
    /// the blows are harder (in Nightmare the Smith took her from 26% to dead before the next read, the Tower's archers
    /// from 48% to 2% in 5 s).
    /// </summary>
    public LifeByDifficulty LeaveBelow { get; init; } = new(Normal: 25, Nightmare: 40, Hell: 50);

    /// <summary>
    /// On the way to her own portal standing in a boss's level, a few steps (within 40): on down to a tenth, since
    /// leaving the game gives the boss all his life back.
    /// </summary>
    public int LeaveBelowBesideOwnPortal { get; init; } = 10;

    /// <summary>
    /// Her portal standing in a hit-and-run level with an act boss within 30: out below 70% (Mephisto's lightning: 65%
    /// to dead in 4 seconds, short of a portal 9 steps off); it costs a walk, and the boss keeps what he lost.
    /// </summary>
    public int ActBossRetreatBelow { get; init; } = 70;

    /// <summary>The same with a super unique within 30: out below 60% (the High Council took her from 50% to dead in 3 seconds).</summary>
    public int SuperUniqueRetreatBelow { get; init; } = 60;

    /// <summary>
    /// Falling fast: this much life or more lost within <see cref="FallingFastWithin"/> (Infector of Souls took her from
    /// 51% to dead in 2 seconds while she opened a portal beside him, a healing potion drunk at 35%).
    /// </summary>
    public int FallingFastBy { get; init; } = 20;

    /// <summary>The time over which <see cref="FallingFastBy"/> is measured: 2 seconds.</summary>
    public TimeSpan FallingFastWithin { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Cursed with one that multiplies what she takes (Amplify Damage, Decrepify, Lower Resist) and a monster within 10:
    /// she leaves this much higher with a unique or a champion about (a cursed unique Afflicted took her from 55% to 1% in
    /// a second in Nightmare's Catacombs) or <see cref="CurseCrowd"/> of them; half as much with half as many, and no
    /// higher for fewer.
    /// </summary>
    public int CurseMargin { get; init; } = 20;

    /// <summary>How many monsters within 15 make the whole <see cref="CurseMargin"/> count.</summary>
    // (Nightmare, run 2659 at 04:34:27: out of the game at 59% life, cursed, with one plain monster near.)
    public int CurseCrowd { get; init; } = 6;

    /// <summary>A healing potion below this life while none works.</summary>
    public int HealBelow { get; init; } = 70;

    /// <summary>A mana potion below this mana while fighting (monsters within 25).</summary>
    public int ManaBelow { get; init; } = 30;
}
