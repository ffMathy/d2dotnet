using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Survival;

/// <summary>
/// Their mercenary looked after by the heartbeat itself, as <see cref="SurvivalGuard"/> looks after them: every wait of the clock
/// and every read of their beats, so whatever the character waits for (their mercenary to kill what the character cannot hurt, a portal, a warp, a
/// townsperson) they are given potions when the rules of <see cref="MercenaryTender"/> say so. Steps that look themselves (a
/// walk's, a fight's, through the field upkeep) leave it nothing to do: it looks only when nobody did for
/// <see cref="Every"/>.
/// </summary>
/// <param name="tender">The mercenary's tender, taken late: it reads through the heartbeat this guard is in.</param>
/// <param name="clock">The time, to tell how long since they were looked at.</param>
/// <param name="busy">True while an input is being sent: nothing else is then (null: never).</param>
public sealed class MercenaryGuard(Lazy<MercenaryTender> tender, TimeProvider clock, Func<bool>? busy = null) : IHeartbeatGuard
{
    // Five of the game's frames (25 a second): their life changes no faster than a frame shows it, and the tender reads every
    // monster to find them. (The user, 2026-12-16: "The character just let their mercenary die while waiting for them to kill immunes. The character
    // should still heal them with potions." run2943 22:15:00-22:15:28: 27.9 s of AreaClearer's wait for them, no reading of
    // their life and no potion in it; they died alone in the Tower Cellar, "no potion in the last minute".)
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(5.0 / 25);

    /// <summary>After <see cref="SurvivalGuard"/>: the character drinks before they do.</summary>
    public int Order => 1001;

    /// <summary>Takes the mercenary home before they die, where a quest asks for it (null: never).</summary>
    public Lazy<MercenarySaver>? Saver { get; init; }

    /// <inheritdoc/>
    public void Check(HeartbeatContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!context.State.Menus.LoadingScreen && busy?.Invoke() != true && !DeathGuard.IsDead(context.Player))
            Saver?.Value.Look(context.Player);
        if (context.Player is var character && (character.Area == AreaId.None || character.Area.IsTown() || DeathGuard.IsDead(character)) || busy?.Invoke() == true
            || context.State.Menus.LoadingScreen || clock.GetUtcNow().UtcDateTime - tender.Value.LastTended < Every)
            return;
        tender.Value.TendMercenary(character);
    }
}
