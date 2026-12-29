using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Survival;

// An action that neither fights nor flees (a pick-up, a chest, a shrine) is run in a step run (StepScope.RunForAsync) with a peril check as its
// break-off (.claude/rules/flow-and-interrupts.md): at each of the action's marks, and in the long steps between them that
// take a stop condition (the walk to an item, the wait for a chest's lid), it is asked whether their life fell fast or the
// action's own threat came near; once it says so, the action stops at its next mark and the fight (or the flight) takes over.
// (2026-12-16: picking up gold and opening chests, the character let monsters take them dangerously low: the pick-up only looked at
// the monsters before each item, not while it walked to it and waited for the click.) Until 16 December 2026 the check
// ran at each heartbeat and cancelled a token linked to the action's (PerilScope); marks replaced the token.

/// <summary>When an action that neither fights nor flees is broken off (an options record).</summary>
public sealed record PerilOptions
{
    /// <summary>How far back their life is looked at for a fall.</summary>
    public TimeSpan Window { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The share of their life lost within <see cref="Window"/> that breaks such an action off: a tenth in a second, what two or three
    /// blows of a Hell pack take (the survival policy flees only at far more; such an action is broken off long before).
    /// </summary>
    public double Fall { get; init; } = 0.1;
}

/// <summary>The peril that breaks off an action that neither fights nor flees: their life falling fast, or its threat near.</summary>
public sealed class PerilWatch
{
    private readonly VitalsHistory _vitals;
    private readonly PerilOptions _options;

    /// <summary>A watch on <paramref name="vitals"/>, by <paramref name="options"/>.</summary>
    /// <param name="vitals">Their life of the last seconds, as the survival check sees it.</param>
    /// <param name="options">How fast a fall breaks such an action off.</param>
    public PerilWatch(VitalsHistory vitals, PerilOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(vitals);
        (_vitals, _options) = (vitals, options ?? new PerilOptions());
    }

    /// <summary>
    /// The break-off of one action, for its run (<see cref="Steps.Routines.StepScope.RunForAsync{T}"/>) and the stop conditions of its long steps:
    /// why it must stop now (their life fell fast, or <paramref name="threat"/> holds), or null to go on. Once it has said why,
    /// it keeps saying it, so a walk ended on it is followed by the action's stop at its next mark.
    /// </summary>
    /// <param name="player">Them, read anew.</param>
    /// <param name="now">The time now.</param>
    /// <param name="threat">True while monsters that are a danger stand near them (null: their life alone).</param>
    public Func<string?> BreakOff(Func<MainPlayer> player, Func<DateTime> now, Func<bool>? threat)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(now);
        string? why = null;
        return () => why ??= Why(player(), now(), threat);
    }

    /// <summary>Why the action must stop now: their life fell fast, or <paramref name="threat"/> holds; null to go on.</summary>
    /// <param name="player">Them.</param>
    /// <param name="now">The time now.</param>
    /// <param name="threat">True while monsters that are a danger stand near them (null: their life alone).</param>
    public string? Why(MainPlayer player, DateTime now, Func<bool>? threat)
    {
        ArgumentNullException.ThrowIfNull(player);
        return FallOf(player, now) ?? (threat?.Invoke() == true ? "monsters that are a danger came near" : null);
    }

    // How long after such a fall no action of this kind is begun, and how near the monsters stand that may have struck the character: as far as they shoot.
    private static readonly TimeSpan Settles = TimeSpan.FromSeconds(4);
    private const int Shooters = 25;

    /// <summary>Whether the character has lost so much life these last seconds, with monsters about still, that no such action is begun.</summary>
    // (Each action's break-off begins anew: broken off at a chest in the Jail at 13 % lost, the next chest was opened a second later and its gold picked up, eight Bone Mages
    // 10 to 15 off shooting on, no danger by the look at who stands near; 100 % to 34 % of the character's life in 4 s. Run4431 13:40:57-13:41:01, 29 December 2026.)
    internal bool StruckOfLate(MainPlayer player, DateTime now, MonsterQueries monsters) =>
        player.LifePercent is { } life && _vitals.HighestWithin(now, Settles, life) - life >= 100 * _options.Fall && monsters.Enemies(player.Position, Shooters).Any();

    // Their life lost within the window, when that is the share that breaks such an action off. (In percent, as the history
    // keeps it: their points against its percents read a Warlock of 59 life at full health as falling by 35, and broke off
    // every pick-up of gold and potions the character needed, run3608 19 December 2026; with a Sorceress's 1,000 life it never fired.)
    private string? FallOf(MainPlayer player, DateTime now)
    {
        if (player.LifePercent is not { } life)
            return null;
        var lost = _vitals.HighestWithin(now, _options.Window, life) - life;
        return lost >= 100 * _options.Fall ? $"their life fell by {lost}% in {_options.Window.TotalSeconds:0.#} s" : null;
    }
}
