using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Survival;

// Stage 26 of docs/architecture.md: the SampleBot's Bot.ComeBackFromDeath and Bot.Respawn, and CorpseGuard.Recover (the
// corpse at the start of a run), moved verbatim. After a death: back to life with Esc, then a new game, which brings the
// corpse to town (the default of section 5.4's IDeathPolicy, the only one today: the policy waits for a second, by
// principle 6).
// Stage 62: ComeBackAsync, RespawnAsync and RecoverAtStartAsync, the Esc's waits, the wait for the area and the loading
// screen's awaited, a token passed down; the new game, the pickup and the healer are still the bot's, synchronous (the
// Session, Interaction and Town stage, 63).

/// <summary>
/// After a death (docs/architecture.md, section 5.4): Esc until she is alive again in town, then a new game, which brings
/// her corpse with all its gear to town (only the gold dropped is lost), and the corpse picked up: quicker and safer than
/// going back through what killed her. At the start of a run, a corpse left by an earlier one is got back first.
/// </summary>
public sealed partial class DeathRecovery
{
    private readonly GameReader _reader;
    private readonly IGameInput _input;
    private readonly IGameClock _clock;
    private readonly IAreaTransitionWaiter _transitions;
    private readonly DeathGuard _deathGuard;
    private readonly CorpseRecovery _corpses;
    private readonly Func<GameSessionManager> _session;
    private readonly ILegacyDeath _legacy;
    private readonly ILogger _logger;

    /// <summary>The recovery from a death, through <paramref name="session"/>'s new game.</summary>
    /// <param name="reader">The game's memory.</param>
    /// <param name="input">The Esc key.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="transitions">The waits for the loading screen and for an area.</param>
    /// <param name="deathGuard">The heartbeat's death guard, suspended while she is brought back.</param>
    /// <param name="corpses">The corpse's marker and pickup.</param>
    /// <param name="session">The new-game path (late: it brings her back to life itself when she dies as she leaves).</param>
    /// <param name="legacy">What is still done through the SampleBot's bot.</param>
    /// <param name="logger">The log lines.</param>
    public DeathRecovery(GameReader reader, IGameInput input, IGameClock clock, IAreaTransitionWaiter transitions, DeathGuard deathGuard,
        CorpseRecovery corpses, Func<GameSessionManager> session, ILegacyDeath legacy, ILogger<DeathRecovery>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(transitions);
        _transitions = transitions;
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(deathGuard);
        ArgumentNullException.ThrowIfNull(corpses);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(legacy);
        (_reader, _input, _clock, _deathGuard, _corpses, _session, _legacy) = (reader, input, clock, deathGuard, corpses, session, legacy);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The corpse's marker and pickup.</summary>
    public CorpseRecovery Corpses => _corpses;

    /// <summary>
    /// Dead: Esc pressed every 1.5 seconds (the death screen takes it only once the fall is over) until she is alive
    /// again in town, up to 30 seconds. True when she is alive.
    /// </summary>
    public async Task<bool> ComeBackAsync(CancellationToken cancellationToken = default)
    {
        _corpses.Died(_reader.ReadMainPlayer()?.Area ?? AreaId.None);
        _deathGuard.Suspended = true;
        try
        {
            var deadline = Now().AddSeconds(30);
            while (Now() < deadline && _reader.ReadMainPlayer() is { } p && (p.GetStat(StatId.Life) ?? 0) == 0)
            {
                _input.PressKey(VirtualKeys.Escape);
                await _clock.DelayAsync(TimeSpan.FromMilliseconds(1500), "ComeBackFromDeath", cancellationToken: cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _deathGuard.Suspended = false;
        }

        return _reader.ReadMainPlayer() is { } back && (back.GetStat(StatId.Life) ?? 0) > 0;
    }

    /// <summary>
    /// After a death: presses Esc to come back to life in the act's town, then a new game for the corpse to come to
    /// town, the corpse picked up, and healed.
    /// </summary>
    public async Task RespawnAsync(CharacterDiedException death, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(death);
        _legacy.Screenshot($"died in {death.Area}");
        Log(_logger, $"Died in {death.Area}. Pressing Esc to come back in town.");
        // What was round her (a death from 68% in two seconds in the Flayer Jungle, beside big beasts, said nothing).
        try
        {
            Log(_logger, $"Round her at her death: {_legacy.Surroundings(death.Position)}");
        }
        catch (Exception e) when (e is not AutomationInterruptedException)
        {
            // (Read while the game shows the death: nothing this time.)
        }
        if (!await ComeBackAsync(cancellationToken).ConfigureAwait(false) || _reader.ReadMainPlayer() is not { } back)
            throw new AutomationStoppedException("Pressing Esc did not bring the character back.");
        await _transitions.WaitForAreaAsync(back.Area, seconds: 10, cancellationToken: cancellationToken).ConfigureAwait(false);

        // In a single player game a new game brings the corpse, with all its gear, to town (only the gold dropped is
        // lost): quicker and safer than going back through what killed the character.
        Log(_logger, "A new game, for the corpse to come to town.");
        await _session().NewGameAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        await _corpses.PickUpAsync(cancellationToken).ConfigureAwait(false);
        await _legacy.HealInTownAsync(below: 100, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// At the start of a run, before anything else: dead, back to life; a corpse in town picked up; a corpse marked but
    /// not here (left in a level, or the game ended), a new game brings it to town to be picked up. Stops
    /// (<see cref="AutomationStoppedException"/>) when the corpse cannot be got back rather than playing on without the
    /// gear.
    /// </summary>
    public async Task RecoverAtStartAsync(CancellationToken cancellationToken = default)
    {
        // A game still loading first (started during a new game's load, the old game's corpse still read: "could
        // not be picked up", and the bot stopped).
        var loading = Now().AddSeconds(120);
        while (_reader.ReadMenus().LoadingScreen && Now() < loading)
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(250), "CorpseGuard.Recover", cancellationToken: cancellationToken).ConfigureAwait(false);
        if (_reader.ReadMainPlayer() is { } dead && (dead.GetStat(StatId.Life) ?? 0) == 0)
        {
            Log(_logger, "Dead at the start: back to life first.");
            _corpses.Died(dead.Area);
            if (!await ComeBackAsync(cancellationToken).ConfigureAwait(false))
                throw new AutomationStoppedException("Dead at the start, and Esc did not bring her back.");
        }

        var corpse = _corpses.CorpseHere;
        if (!corpse && !_corpses.Pending)
            return;
        Log(_logger, corpse ? "Her corpse lies here: picking it up before anything else." : $"A corpse is marked ({_corpses.PendingDescription}): a new game, to bring it to town.");
        if (!corpse || _legacy.Player().Area != _legacy.Town)
            await _session().NewGameAsync(cancellationToken: cancellationToken).ConfigureAwait(false); // (it picks up the corpse it finds in town)
        else
            await _corpses.PickUpAsync(cancellationToken).ConfigureAwait(false);
        // Not taken in this game (the click on it was taken for an attack, "Not in town", seven tries, two runs in a
        // row): a new game puts it down again, up to twice.
        for (var game = 0; game < 2 && _corpses.CorpseHere; game++)
        {
            Log(_logger, $"The corpse was not taken in this game: a new game for it ({game + 1} of 2).");
            await _session().NewGameAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            if (_corpses.CorpseHere)
                await _corpses.PickUpAsync(cancellationToken).ConfigureAwait(false);
        }

        if (_corpses.CorpseHere)
            throw new AutomationStoppedException("Her corpse lies in town and could not be picked up: stopping rather than playing on without her gear.");
        if (_corpses.Pending)
        {
            _legacy.Failure($"The marked corpse ({_corpses.PendingDescription}) is not in town after a new game: its gear is lost.");
            _corpses.ForgetPending();
        }
    }

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
