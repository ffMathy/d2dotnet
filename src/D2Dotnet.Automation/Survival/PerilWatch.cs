using D2Dotnet.Game;

namespace D2Dotnet.Automation.Survival;

// A routine that neither fights nor flees (a pick-up, a chest, a shrine) is run by a RoutineRunner with a peril check as its
// break-off (.claude/rules/flow-and-interrupts.md): at each of the routine's marks, and in the long steps between them that
// take a stop condition (the walk to an item, the wait for a chest's lid), it is asked whether her life fell fast or the
// routine's own threat came near; once it says so, the routine stops at its next mark and the fight (or the flight) takes over.
// (2026-12-16: picking up gold and opening chests, she let monsters take her dangerously low: the pick-up only looked at
// the monsters before each item, not while it walked to it and waited for the click.) Until 16 December 2026 the check
// ran at each heartbeat and cancelled a token linked to the routine's (PerilScope); marks replaced the token.

/// <summary>When a routine that neither fights nor flees is broken off (an options record).</summary>
public sealed record PerilOptions
{
    /// <summary>How far back her life is looked at for a fall.</summary>
    public TimeSpan Window { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The share of her life lost within <see cref="Window"/> that breaks a routine off: a tenth in a second, what two or three
    /// blows of a Hell pack take (the survival policy flees only at far more; a routine is broken off long before).
    /// </summary>
    public double Fall { get; init; } = 0.1;
}

/// <summary>The peril that breaks off a routine that neither fights nor flees: her life falling fast, or its threat near.</summary>
public sealed class PerilWatch
{
    private readonly VitalsHistory _vitals;
    private readonly PerilOptions _options;

    /// <summary>A watch on <paramref name="vitals"/>, by <paramref name="options"/>.</summary>
    /// <param name="vitals">Her life of the last seconds, as the survival check sees it.</param>
    /// <param name="options">How fast a fall breaks a routine off.</param>
    public PerilWatch(VitalsHistory vitals, PerilOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(vitals);
        (_vitals, _options) = (vitals, options ?? new PerilOptions());
    }

    /// <summary>
    /// The break-off of one routine, for its <see cref="Steps.Routines.RoutineRunner"/> and the stop conditions of its long steps:
    /// why it must stop now (her life fell fast, or <paramref name="threat"/> holds), or null to go on. Once it has said why,
    /// it keeps saying it, so a walk ended on it is followed by the routine's stop at its next mark.
    /// </summary>
    /// <param name="player">Her, read anew.</param>
    /// <param name="now">The time now.</param>
    /// <param name="threat">True while monsters that are a danger stand near her (null: her life alone).</param>
    public Func<string?> BreakOff(Func<MainPlayer> player, Func<DateTime> now, Func<bool>? threat)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(now);
        string? why = null;
        return () => why ??= Why(player(), now(), threat);
    }

    /// <summary>Why a routine must stop now: her life fell fast, or <paramref name="threat"/> holds; null to go on.</summary>
    /// <param name="player">Her.</param>
    /// <param name="now">The time now.</param>
    /// <param name="threat">True while monsters that are a danger stand near her (null: her life alone).</param>
    public string? Why(MainPlayer player, DateTime now, Func<bool>? threat)
    {
        ArgumentNullException.ThrowIfNull(player);
        return FallOf(player, now) ?? (threat?.Invoke() == true ? "monsters that are a danger came near" : null);
    }

    // Her life lost within the window, when that is the share that breaks a routine off.
    private string? FallOf(MainPlayer player, DateTime now)
    {
        var max = player.GetStat(StatId.MaxLife) ?? 0;
        var life = player.GetStat(StatId.Life) ?? 0;
        if (max <= 0)
            return null;
        var highest = _vitals.HighestWithin(now, _options.Window, life);
        var lost = highest - life;
        return lost >= max * _options.Fall ? $"her life fell by {lost} ({100.0 * lost / max:F0}%) in {_options.Window.TotalSeconds:0.#} s" : null;
    }
}
