using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Survival;

/// <summary>
/// Her mercenary looked after by the heartbeat itself, as <see cref="SurvivalGuard"/> looks after her: every wait of the clock
/// and every read of her beats, so whatever she waits for (her mercenary to kill what she cannot hurt, a portal, a warp, a
/// townsperson) he is given potions when the rules of <see cref="MercenaryTender"/> say so. Steps that look themselves (a
/// walk's, a fight's, through the field upkeep) leave it nothing to do: it looks only when nobody did for
/// <see cref="Every"/>.
/// </summary>
/// <param name="tender">The mercenary's tender, taken late: it reads through the heartbeat this guard is in.</param>
/// <param name="clock">The time, to tell how long since he was looked at.</param>
/// <param name="busy">True while an input is being sent: nothing else is then (null: never).</param>
public sealed class MercenaryGuard(Lazy<MercenaryTender> tender, TimeProvider clock, Func<bool>? busy = null) : IHeartbeatGuard
{
    // Five of the game's frames (25 a second): his life changes no faster than a frame shows it, and the tender reads every
    // monster to find him. (The user, 2026-12-16: "She just let her mercenary die while waiting for him to kill immunes. She
    // should still heal him with potions." run2943 22:15:00-22:15:28: 27.9 s of AreaClearer's wait for him, no reading of
    // his life and no potion in it; he died alone in the Tower Cellar, "no potion in the last minute".)
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(5.0 / 25);

    /// <summary>After <see cref="SurvivalGuard"/>: she drinks before he does.</summary>
    public int Order => 1001;

    /// <inheritdoc/>
    public void Check(HeartbeatContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Player is var her && (her.Area == AreaId.None || her.Area.IsTown() || DeathGuard.IsDead(her)) || busy?.Invoke() == true
            || context.State.Menus.LoadingScreen || clock.GetUtcNow().UtcDateTime - tender.Value.LastTended < Every)
            return;
        tender.Value.TendMercenary(her);
    }
}
