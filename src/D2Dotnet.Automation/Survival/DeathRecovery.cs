using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Wolverine;

namespace D2Dotnet.Automation.Survival;

// Stage 26 of the architecture's migration: the SampleBot's Bot.ComeBackFromDeath and Bot.Respawn, and CorpseGuard.Recover (the
// corpse at the start of a run), moved verbatim. After a death: back to life with Esc, then a new game, which brings the
// corpse to town (the default of section 5.4's IDeathPolicy, the only one today: the policy waits for a second, by
// principle 6).
// Stage 62: ComeBackAsync, RespawnAsync and RecoverAtStartAsync, the Esc's waits, the wait for the area and the loading
// screen's awaited, a token passed down; the new game, the pickup and the healer were still the bot's then,
// synchronous until stage 63 (the new game) and stage 64 (the pickup and the healer).
// Stage 69 (step 7): ILegacyDeath retired. What the recovery did through the bot is given to it: them (the heartbeat's read,
// Bot.Player), the town (the Traveler's, Bot.Town), the healing (the HealInTown command, since 18 December 2026), a death's surroundings (the
// SceneDescriber), its picture (the screenshots, Bot.Screenshot) and a lost corpse's failure (the ProofTrail's, Bot.Failure).
// The town and the healer are taken late (Lazy): the travel and the healer's talk end in the new game, which comes back here.

/// <summary>
/// After a death (.claude/rules/roles-and-registration.md): Esc until the character is alive again in town, then a new game, which brings
/// their corpse with all its gear to town (only the gold dropped is lost), and the corpse picked up: quicker and safer than
/// going back through what killed them. At the start of a run, a corpse left by an earlier one is got back first.
/// </summary>
public sealed partial class DeathRecovery
{
    private StepScope? _steps;

    /// <summary>Its checkpoints (.claude/rules/flow-and-interrupts.md): the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(); init => _steps = value; }

    private readonly GameReader _reader;
    private readonly IGameInput _input;
    private readonly IGameClock _clock;
    private readonly IAreaTransitionWaiter _transitions;
    private readonly DeathGuard _deathGuard;
    private readonly CorpseRecovery _corpses;
    private readonly Func<INewGames> _session;
    private readonly Func<MainPlayer> _player;
    private readonly Lazy<ITraveler> _traveler;
    private readonly IMessageBus _bus;
    private readonly SceneDescriber _scenes;
    private readonly IScreenshots _screenshots;
    private readonly ProofTrail _proof;
    private readonly ILogger _logger;

    /// <summary>The recovery from a death, through <paramref name="session"/>'s new game.</summary>
    /// <param name="reader">The game's memory.</param>
    /// <param name="input">The Esc key.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="transitions">The waits for the loading screen and for an area.</param>
    /// <param name="deathGuard">The heartbeat's death guard, suspended while the character is brought back.</param>
    /// <param name="corpses">The corpse's marker and pickup.</param>
    /// <param name="session">The new-game path (late: it brings them back to life itself when the character dies as the character leaves).</param>
    /// <param name="player">Them, read anew (a safe point: the heartbeat's guards run).</param>
    /// <param name="traveler">The town of the act the character is in (late: the travel's last leg is a new game).</param>
    /// <param name="bus">The commands' bus: the healing in town after a death (<see cref="HealInTown"/>).</param>
    /// <param name="scenes">What was round them at their death, in words.</param>
    /// <param name="screenshots">A death's picture.</param>
    /// <param name="proof">A corpse's gear lost logged as a failure, with its picture.</param>
    /// <param name="logger">The log lines.</param>
    public DeathRecovery(GameReader reader, IGameInput input, IGameClock clock, IAreaTransitionWaiter transitions, DeathGuard deathGuard,
        CorpseRecovery corpses, Func<INewGames> session, Func<MainPlayer> player, Lazy<ITraveler> traveler, IMessageBus bus,
        SceneDescriber scenes, IScreenshots screenshots, ProofTrail proof, ILogger<DeathRecovery>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(transitions);
        _transitions = transitions;
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(deathGuard);
        ArgumentNullException.ThrowIfNull(corpses);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(traveler);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(scenes);
        ArgumentNullException.ThrowIfNull(screenshots);
        ArgumentNullException.ThrowIfNull(proof);
        (_reader, _input, _clock, _deathGuard, _corpses, _session) = (reader, input, clock, deathGuard, corpses, session);
        (_player, _traveler, _bus, _scenes, _screenshots, _proof) = (player, traveler, bus, scenes, screenshots, proof);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The corpse's marker and pickup.</summary>
    public CorpseRecovery Corpses => _corpses;

    /// <summary>
    /// Dead: Esc pressed every 1.5 seconds (the death screen takes it only once the fall is over) until the character is alive
    /// again in town, up to 30 seconds. True when the character is alive.
    /// </summary>
    public async Task<bool> ComeBackAsync(CancellationToken cancellationToken = default)
    {
        _corpses.Died(_reader.ReadMainPlayer()?.Area ?? AreaId.None);
        using var held = HoldGuard();
        var deadline = Now().AddSeconds(30);
        while (Now() < deadline && _reader.ReadMainPlayer() is { } p && (p.GetStat(StatId.Life) ?? 0) == 0)
        {
            _input.PressKey(VirtualKeys.Escape);
            // (Until the character is alive; 1.5 s caps an Escape the game did not take, and the next one goes.)
            await _clock.UntilAsync(() => _reader.ReadMainPlayer() is not { } q || (q.GetStat(StatId.Life) ?? 0) > 0, TimeSpan.FromMilliseconds(1500),
                "ComeBackFromDeath", cancellationToken).ConfigureAwait(false);
        }

        return _reader.ReadMainPlayer() is { } back && (back.GetStat(StatId.Life) ?? 0) > 0;
    }

    /// <summary>
    /// Holds the heartbeat's death guard until disposed, then leaves it as it was: while a game is being left, which looks for a death itself
    /// (<see cref="GameSessionManager"/>) and whose last reads are of a character half gone.
    /// </summary>
    internal IDisposable HoldGuard() => new Held(_deathGuard);

    private sealed class Held : IDisposable
    {
        private readonly DeathGuard _guard;
        private readonly bool _before;

        public Held(DeathGuard guard) => (_guard, _before, guard.Suspended) = (guard, guard.Suspended, true);

        public void Dispose() => _guard.Suspended = _before;
    }

    /// <summary>
    /// After a death: presses Esc to come back to life in the act's town, then a new game for the corpse to come to
    /// town, the corpse picked up, and healed.
    /// </summary>
    public async Task RespawnAsync(CharacterDiedException death, CancellationToken cancellationToken = default) =>
        // (A run of its own: the step shown before it comes back after it.)
        await Steps.RunAsync(ct => RespawnCoreAsync(death, ct), cancellationToken: cancellationToken).ConfigureAwait(false);

    private async Task RespawnCoreAsync(CharacterDiedException death, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(death);
        await RespawnCore(death, cancellationToken).ConfigureAwait(false);
    }

    private async Task RespawnCore(CharacterDiedException death, CancellationToken cancellationToken)
    {
        _screenshots.Screenshot($"died in {death.Area}");
        Log(_logger, $"Died in {death.Area}. Pressing Esc to come back in town.");
        // What was round them (a death from 68% in two seconds in the Flayer Jungle, beside big beasts, said nothing).
        try
        {
            Log(_logger, $"Round them at their death: {_scenes.Surroundings(death.Position)}");
        }
        catch (Exception e) when (e is not AutomationInterruptedException)
        {
            // (Read while the game shows the death: nothing this time.)
        }
        await Steps.MarkAsync("back to life in town", cancellationToken).ConfigureAwait(false);
        if (!await ComeBackAsync(cancellationToken).ConfigureAwait(false) || _reader.ReadMainPlayer() is not { } back)
            throw new AutomationStoppedException("Pressing Esc did not bring the character back.");
        await _transitions.WaitForAreaAsync(back.Area, seconds: 10, cancellationToken: cancellationToken).ConfigureAwait(false);

        // In a single player game a new game brings the corpse, with all its gear, to town (only the gold dropped is
        // lost): quicker and safer than going back through what killed the character.
        Log(_logger, "A new game, for the corpse to come to town.");
        // (A new game, for their corpse to come to town.)
        await _session().NewGameAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        await Steps.MarkAsync("picking up their corpse", cancellationToken).ConfigureAwait(false);
        await _corpses.PickUpAsync(cancellationToken).ConfigureAwait(false);
        await Steps.MarkAsync("healed in town", cancellationToken).ConfigureAwait(false);
        await _bus.InvokeAsync(new HealInTown(Below: 100), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The wait before a run starts, which nothing the character meets ends (a death, low life): it beats no heartbeat, and the goal
    /// runner, or <see cref="RecoverAtStartAsync"/> for a death, answers what it finds after it. (Runs 2632 to 2635: the character had died while no bot ran, the wait's heartbeat threw for it, and each
    /// run ended before it could bring them back, the next one the same.)
    /// </summary>
    /// <param name="duration">How long.</param>
    /// <param name="cancellationToken">Ends the wait early.</param>
    public async Task WaitToStartAsync(TimeSpan duration, CancellationToken cancellationToken = default)
    {
        _deathGuard.Suspended = true;
        try
        {
            // Off the flow, so the wait beats no heartbeat: no guard of it may throw before the goal runner is there to
            // answer it, which reads them again at its start. (Runs 3514 to 3517: low on life in the Catacombs as the run
            // began, the survival guard sent them to town from this wait, and each run ended there, the next the same. The
            // death guard alone was held before, for runs 2632 to 2635.)
            await DetachedStart.Run(() => Task.Run(() => _clock.DelayAsync(duration, "Main", cancellationToken).AsTask(), cancellationToken)).ConfigureAwait(false);
        }
        finally
        {
            _deathGuard.Suspended = false;
        }
    }

    /// <summary>
    /// At the start of a run, before anything else: dead, back to life; a corpse in town picked up; a corpse marked but
    /// not here (left in a level, or the game ended), a new game brings it to town to be picked up. Stops
    /// (<see cref="AutomationStoppedException"/>) when the corpse cannot be got back rather than playing on without the
    /// gear.
    /// </summary>
    public async Task RecoverAtStartAsync(CancellationToken cancellationToken = default) =>
        // (A run of its own: the step shown before it comes back after it.)
        await Steps.RunAsync(ct => RecoverAtStartCoreAsync(ct), cancellationToken: cancellationToken).ConfigureAwait(false);

    private async Task RecoverAtStartCoreAsync(CancellationToken cancellationToken)
    {
        await RecoverAtStartCore(cancellationToken).ConfigureAwait(false);
    }

    private async Task RecoverAtStartCore(CancellationToken cancellationToken)
    {
        // A game still loading first (started during a new game's load, the old game's corpse still read: "could
        // not be picked up", and the bot stopped).
        // (The death guard held meanwhile: a death found here is this recovery's to answer, not the waits' heartbeat's. The character had
        // died on a flight to town and the run ended; each restart threw for the death from this wait and ended again, run3565
        // to run3568, 21:55-21:56.)
        _deathGuard.Suspended = true;
        MainPlayer? dead;
        try
        {
            await _clock.UntilAsync(() => !_reader.ReadMenus().LoadingScreen, TimeSpan.FromSeconds(120), "CorpseGuard.Recover", cancellationToken).ConfigureAwait(false);
            dead = _reader.ReadMainPlayer();
        }
        finally
        {
            _deathGuard.Suspended = false;
        }

        if (dead is not null && (dead.GetStat(StatId.Life) ?? 0) == 0)
        {
            Log(_logger, "Dead at the start: back to life first.");
            await Steps.MarkAsync("back to life in town", cancellationToken).ConfigureAwait(false);
            _corpses.Died(dead.Area);
            if (!await ComeBackAsync(cancellationToken).ConfigureAwait(false))
                throw new AutomationStoppedException("Dead at the start, and Esc did not bring them back.");
        }

        var corpse = _corpses.CorpseHere;
        if (!corpse && !_corpses.Pending)
            return;
        Log(_logger, corpse ? "Their corpse lies here: picking it up before anything else." : $"A corpse is marked ({_corpses.PendingDescription}): a new game, to bring it to town.");
        await Steps.MarkAsync(corpse ? "picking up their corpse" : "a new game, for their corpse to come to town", cancellationToken).ConfigureAwait(false);
        var brought = !corpse || _player().Area != _traveler.Value.Town;
        if (brought)
            await _session().NewGameAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        else
            await _corpses.PickUpAsync(cancellationToken).ConfigureAwait(false);
        // Not taken in this game (the click on it was taken for an attack, "Not in town", seven tries, two runs in a
        // row): a new game puts it down again, up to twice.
        for (var game = 0; game < 2 && _corpses.CorpseHere; game++)
        {
            brought = true;
            Log(_logger, $"The corpse was not taken in this game: a new game for it ({game + 1} of 2).");
            await Steps.MarkAsync("a new game, for their corpse to come to town again", cancellationToken).ConfigureAwait(false);
            await _session().NewGameAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            if (_corpses.CorpseHere)
                await _corpses.PickUpAsync(cancellationToken).ConfigureAwait(false);
        }

        // (Just back to life, the corpse out in the level is still read for a moment: "picked up" in town, where none lay, and then
        // given up as lost with no new game made to bring it. Osmund walked back to the Dark Wood with nothing on; run3896
        // 08:06:28, 23 December 2026.)
        if (_corpses.Pending && !brought)
        {
            Log(_logger, $"The marked corpse ({_corpses.PendingDescription}) was not the one in town: a new game, to bring it.");
            await Steps.MarkAsync("a new game, for their corpse to come to town", cancellationToken).ConfigureAwait(false);
            await _session().NewGameAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            if (_corpses.CorpseHere)
                await _corpses.PickUpAsync(cancellationToken).ConfigureAwait(false);
        }

        if (_corpses.CorpseHere)
            throw new AutomationStoppedException("Their corpse lies in town and could not be picked up: stopping rather than playing on without their gear.");
        if (_corpses.Pending)
        {
            _proof.Failure($"The marked corpse ({_corpses.PendingDescription}) is not in town after a new game: its gear is lost.");
            _corpses.ForgetPending();
        }
    }

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
