using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Survival;

/// <summary>
/// Their life looked at by the heartbeat itself: every wait of the clock and every read of their beats, so whatever is waited for
/// (a warp, a portal, a waypoint, a townsperson, a pick-up, a load) the character drinks, and flees when the rules say so. Steps that look
/// themselves (a walk's, a fight's) leave it nothing to do: it looks only when nobody did for
/// <see cref="SurvivalCheck.AtLeastEvery"/>.
/// </summary>
/// <param name="check">The survival check, taken late: it reads them through the heartbeat this guard is in.</param>
/// <param name="busy">True while an input is being sent: nothing else is then (null: never).</param>
/// <param name="release">Lets the flow send again after the watch held its sends back for a flight (null: nothing held).</param>
public sealed class SurvivalGuard(Lazy<SurvivalCheck> check, Func<bool>? busy = null, Action? release = null) : IHeartbeatGuard
{
    /// <summary>After the stop key, the death, the arrival and the stall.</summary>
    public int Order => 1000;

    /// <inheritdoc/>
    public void Check(HeartbeatContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var character = context.Player;
        // A flight the survival watch decided while the flow was busy: taken here, the first beat after (the game's menu it may
        // have opened stands still; the flow's sends, held back meanwhile, go again for the way out).
        var outOfTheField = character.Area == AreaId.None || character.Area.IsTown() || DeathGuard.IsDead(character);
        // (Not while an input is being sent: the watch's key may wait for that one.)
        if (!outOfTheField && busy?.Invoke() != true)
            check.Value.AwaitHandingOver();
        if ((outOfTheField ? check.IsValueCreated && check.Value.FlightPending : check.Value.FlightPending))
        {
            release?.Invoke();
            if (outOfTheField)
                check.Value.ForgetPendingFlight();
            else
                check.Value.TakePendingFlight();
        }

        if (outOfTheField || busy?.Invoke() == true
            || !check.Value.DueAtBeat || context.State.Menus.LoadingScreen)
            return;
        check.Value.CheckAtBeat(character);
    }
}
