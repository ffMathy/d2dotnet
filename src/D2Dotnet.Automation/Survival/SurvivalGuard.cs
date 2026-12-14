using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Survival;

/// <summary>
/// Her life looked at by the heartbeat itself: every wait of the clock and every read of her beats, so whatever is waited for
/// (a warp, a portal, a waypoint, a townsperson, a pick-up, a load) she drinks, and flees when the rules say so. Steps that look
/// themselves (a walk's, a fight's) leave it nothing to do: it looks only when nobody did for
/// <see cref="SurvivalCheck.AtLeastEvery"/>.
/// </summary>
/// <param name="check">The survival check, taken late: it reads her through the heartbeat this guard is in.</param>
/// <param name="busy">True while an input is being sent: nothing else is then (null: never).</param>
public sealed class SurvivalGuard(Lazy<SurvivalCheck> check, Func<bool>? busy = null) : IHeartbeatGuard
{
    /// <summary>After the stop key, the death, the arrival and the stall.</summary>
    public int Order => 1000;

    /// <inheritdoc/>
    public void Check(HeartbeatContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Player is var her && (her.Area == AreaId.None || her.Area.IsTown() || DeathGuard.IsDead(her)) || busy?.Invoke() == true
            || !check.Value.DueAtBeat || context.State.Menus.LoadingScreen)
            return;
        check.Value.CheckAtBeat(her);
    }
}
