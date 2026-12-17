using D2Dotnet.Game;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Automation.Survival;

// The check made off the bot's thread, by the SurvivalWatch, while the bot's own thread neither waits nor reads her (a path
// searched, a level's map made): her life was looked at by the heartbeat alone, at the bot's waits, and between two of
// them went up to 924 ms unseen, run2948 to run2950 (3112 packs: median 95 ms, 1 in 100 over 559 ms), at 330 a second a
// third of her life.
public sealed partial class SurvivalCheck
{
    // The reads, the life seen, the potions' times and the drinks: the bot's thread and the watch's take turns at them.
    private readonly Lock _gate = new();

    // A flight the watch decided, for the bot's thread to take at its next beat (it cannot be thrown into another thread).
    private (SurvivalDecision Decision, SurvivalContext Context)? _pendingFlight;

    /// <summary>
    /// The check made by the survival watch, on its own thread, while the bot's thread is busy elsewhere: decides on a read of
    /// her and the monsters, and drinks from the belt at once (the input takes one send at a time), or keeps the flight for
    /// <see cref="TakePendingFlight"/> (the bot's thread acts on it at its next beat). A hop, a move the watch cannot make, is
    /// decided again without it. Nothing while a check runs on the bot's thread, or a flight is under way or kept.
    /// </summary>
    /// <param name="player">Her, read by the watch.</param>
    /// <returns>The decision acted on or kept; null when none was made or there was nothing to do.</returns>
    public SurvivalDecision? CheckOffThread(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        using var held = _gate.EnterScope();
        if (_checking || _pendingFlight is not null || Now() < _underWayUntil)
            return null;
        Checks++;
        var context = _reader.Read(player);
        _vitals.Add(ReadingOf(context), context.Area);
        LogBigBlow(player, context);
        var now = context.Now;
        var full = context with
        {
            LifeSeen = [.. _vitals.Seen.Where(l => now - l.At <= VitalsHistory.Kept)],
            Timers = _drinker.Timers,
            Drunk = [.. _drinker.Drunk],
        };
        var decision = _policy.Evaluate(full);
        if (decision.Action == SurvivalAction.HopAway)
            decision = _policy.Evaluate(full with { SafeLanding = static () => null });
        if (decision.BeltPotion is { } potion)
        {
            Drink(decision with { Reason = $"{decision.Reason}; seen while the bot was busy" }, full, potion);
            return decision;
        }

        if (decision.Action is not (SurvivalAction.Retreat or SurvivalAction.LeaveGame))
            return null;
        _pendingFlight = (decision, full);
        _logger.LogInformation("Seen while the bot was busy: {Action}, {Reason}", decision.Action, decision.Reason);
        return decision;
    }

    /// <summary>True while a flight decided off the bot's thread waits for it.</summary>
    public bool FlightPending
    {
        get
        {
            using var held = _gate.EnterScope();
            return _pendingFlight is not null;
        }
    }

    /// <summary>
    /// On the bot's thread, at a beat: the flight the watch decided, thrown (<c>LowLifeException</c> or
    /// <c>NeedTownException</c>); nothing when none waits.
    /// </summary>
    public void TakePendingFlight()
    {
        (SurvivalDecision Decision, SurvivalContext Context)? flight;
        using (_gate.EnterScope())
        {
            flight = _pendingFlight;
            _pendingFlight = null;
        }

        if (flight is { } taken)
            Flee(taken.Decision, taken.Context);
    }

    /// <summary>Forgets a flight kept for the bot's thread (a new game, a death: it no longer applies).</summary>
    public void ForgetPendingFlight()
    {
        using var held = _gate.EnterScope();
        _pendingFlight = null;
    }
}
