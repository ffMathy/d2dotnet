using D2Dotnet.Game;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Automation.Survival;

// The check made off the bot's thread, by the SurvivalWatch, while the bot's own thread neither waits nor reads them (a path
// searched, a level's map made): their life was looked at by the heartbeat alone, at the bot's waits, and between two of
// them went up to 924 ms unseen, run2948 to run2950 (3112 packs: median 95 ms, 1 in 100 over 559 ms), at 330 a second a
// third of their life.
public sealed partial class SurvivalCheck
{
    // The reads, the life seen, the potions' times and the drinks: the bot's thread and the watch's take turns at them.
    private readonly Lock _gate = new();

    // A flight the watch decided, for the bot's thread to take at its next beat (it cannot be thrown into another thread).
    private (SurvivalDecision Decision, SurvivalContext Context)? _pendingFlight;

    // A flight the watch decided and has not yet handed over (PublishFlight): the bot's thread does not see it, so it does not
    // start leaving before the watch has opened the game's menu. (run3536 12:54:20: the flow took the flight at once and
    // opened the menu itself, the watch's Escape after it closed it again and held the flow's clicks, the Save and Exit
    // click went nowhere, and 15 s later the leaving was thrown again outside any handler: the bot stopped.)
    private (SurvivalDecision Decision, SurvivalContext Context)? _preparedFlight;

    /// <summary>
    /// The check made by the survival watch, on its own thread, while the bot's thread is busy elsewhere: decides on a read of
    /// them and the monsters, and drinks from the belt at once (the input takes one send at a time), or keeps the flight for
    /// <see cref="TakePendingFlight"/> (the bot's thread acts on it at its next beat, once handed over by <see cref="PublishFlight"/>). A hop, a move the watch cannot make, is
    /// decided again without it. Nothing while a check runs on the bot's thread, or a flight is under way or kept.
    /// </summary>
    /// <param name="player">Them, read by the watch.</param>
    /// <returns>The decision acted on or kept; null when none was made or there was nothing to do.</returns>
    public SurvivalDecision? CheckOffThread(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        using var held = _gate.EnterScope();
        if (_checking || _pendingFlight is not null || _preparedFlight is not null || Now() < _underWayUntil)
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
        _preparedFlight = (decision, full);
        _logger.LogInformation("Seen while the bot was busy: {Action}, {Reason}", decision.Action, decision.Reason);
        return decision;
    }

    /// <summary>
    /// Hands the flight <see cref="CheckOffThread"/> decided to the bot's thread (<see cref="TakePendingFlight"/>), once what goes
    /// before it is done (the game's menu opened); nothing when none was decided.
    /// </summary>
    public void PublishFlight()
    {
        using var held = _gate.EnterScope();
        if (_preparedFlight is { } prepared)
            (_pendingFlight, _preparedFlight) = (prepared, null);
    }

    /// <summary>
    /// On the bot's thread, at a beat: waits out the moment between the watch's decision to flee and its handing over (the game's
    /// menu being opened), so the bot does not decide the same flight itself meanwhile. Nothing when none is being handed over.
    /// </summary>
    // (Else the bot fled by itself, the menu's Escape came on top of it, and nobody let its clicks go again for 5 s: seen in a test
    // in CI, a50c3197, 23 December 2026, and what run3536 stopped on.)
    internal void AwaitHandingOver()
    {
        SpinWait.SpinUntil(() =>
        {
            using var held = _gate.EnterScope();
            return _preparedFlight is null;
        }, HandingOverAtMost);
    }

    // A cap: one key sent, which takes the other thread a few milliseconds.
    private static readonly TimeSpan HandingOverAtMost = TimeSpan.FromSeconds(1);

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
            // (Not on top of one the bot took by itself a moment before.)
            flight = Now() >= _underWayUntil ? _pendingFlight : null;
            _pendingFlight = null;
            // (Under way before the lock is let go: a look of the watch's waiting for it decided a second flight, and held the clicks the
            // character leaves by for 5 s; seen in a test in CI, 1f30e5c8, 25 December 2026.)
            if (flight is { } now)
                _underWayUntil = Now() + LastsAtMost(now.Decision);
        }

        if (flight is { } taken)
            Flee(taken.Decision, taken.Context);
    }

    /// <summary>Forgets a flight kept for the bot's thread (a new game, a death: it no longer applies).</summary>
    public void ForgetPendingFlight()
    {
        using var held = _gate.EnterScope();
        (_pendingFlight, _preparedFlight) = (null, null);
    }
}
