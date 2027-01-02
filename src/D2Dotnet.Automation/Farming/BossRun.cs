using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Farming;

// Stage 52 of the architecture's migration (.claude/rules/roles-and-registration.md): the SampleBot's CountessRunesQuest (CountessRunesQuest.cs), moved
// verbatim. Its constants are BossRunOptions', the boss and their lair the preset's (BossRuns.CountessForRunewordRunes), its
// state (the runs left, the next round, the target and when it was worked out) a BossRunState the caller keeps, so the
// run itself can be made anew each time. DateTime.UtcNow is the clock's TimeProvider.
// Stage 69 (step 17): the ILegacyFarming seam is retired; the roles it forwarded to are the FarmRoles (the reads, the act's
// map, the travel, the explore, the pick-up, the new game), what the character carries, the Countess's target and the boss fight.

/// <summary>A boss farmed in its lair for the runes of a runeword: where, who, and what the log calls them.</summary>
/// <param name="Lair">The level the character is in.</param>
/// <param name="Name">Their name, as a player says it ("The Countess").</param>
/// <param name="IsBoss">Picks them out of the monsters about.</param>
public sealed record BossRunPreset(AreaId Lair, string Name, Func<Monster, bool> IsBoss);

/// <summary>The boss runs the library knows.</summary>
public static class BossRuns
{
    /// <summary>
    /// The Countess in the Forgotten Tower's cellar, for the runes of a runeword worth having that the character drops often at the
    /// difficulty (see <see cref="RunewordPlanner.CountessTarget"/>).
    /// </summary>
    public static BossRunPreset CountessForRunewordRunes { get; } =
        new(AreaId.TowerCellarLevel5, "The Countess", m => m.IsEnemy && m.Type == MonsterType.SuperUnique);
}

/// <summary>How often a boss is run.</summary>
public sealed class BossRunOptions
{
    // The runs in a row before the game goes on, and how long it goes on before the next three.

    /// <summary>The runs in a row before the game goes on.</summary>
    public int RunsInARow { get; set; } = 3;

    /// <summary>How long the game goes on before the next runs.</summary>
    public TimeSpan Between { get; set; } = TimeSpan.FromMinutes(20);

    /// <summary>How long the game is played before the first runs of a program's start; zero (the default): they come at once.</summary>
    // (Begun anew with the program, and three runs of six minutes made again before each try at Diablo: run4395 01:03:29 and 01:48:56, 29 December 2026.)
    public TimeSpan FirstAfter { get; set; } = TimeSpan.Zero;

    /// <summary>The runeword gain (as gear is weighed: about this much life's worth) that is worth the runs.</summary>
    public double WorthRuns { get; set; } = 30;

    /// <summary>Not below this level.</summary>
    public int MinimumLevel { get; set; } = 12;
}

/// <summary>What a boss run keeps between its runs (kept by the caller: one for each boss run of the list).</summary>
public sealed class BossRunState
{
    /// <summary>The runs left in this round.</summary>
    public int RunsLeft { get; set; } = -1;

    /// <summary>When the next round may start.</summary>
    public DateTimeOffset NextRound { get; set; } = DateTimeOffset.MinValue;

    /// <summary>The runeword the runs are for, or null.</summary>
    public CountessRunewordPlan? Target { get; set; }

    /// <summary>When <see cref="Target"/> was last worked out.</summary>
    public DateTimeOffset TargetAt { get; set; } = DateTimeOffset.MinValue;

    // Whether the round kept from before the restart was asked for.
    internal bool Recalled { get; set; }

    // The time the runs took so far, those cut short included, and how many of them were made to their end; and the target last passed over for it, logged once.
    internal TimeSpan Spent { get; set; }

    internal int Made { get; set; }

    internal string? TooSlowFor { get; set; }

    // (One run of the usual length counted in, until theirs say more.)
    internal double MinutesARun => (CountessRunewordPlan.MinutesARun + Spent.TotalMinutes) / (1 + Made);
}

/// <summary>
/// Runes from a boss for a runeword worth having: when a runeword their runes do not make yet would be clearly better than
/// what the character or the mercenary wears (in its best base kind), and every rune it still needs is one the boss drops often at
/// this difficulty (the Countess: Normal up to Ral, Nightmare up to Io, Hell up to Ist, the low ones far the likeliest),
/// <see cref="BossRunOptions.RunsInARow"/> runs, a new game each; then the game goes on for
/// <see cref="BossRunOptions.Between"/> before more. The base is bought by the shop hunt, the runeword made by the town
/// chores.
/// </summary>
public sealed partial class BossRun : IDeferrableActivity, Goals.INeedsFromTown
{
    private readonly StepScope _steps = new();

    private readonly FarmRoles _roles;
    private readonly ICarriedItems _carried;
    private readonly ICountessTargets _targets;
    private readonly IGameClock _clock;
    private readonly BossRunPreset _preset;
    private readonly BossRunState _state;
    private readonly BossRunOptions _options;
    private readonly ILogger _logger;

    /// <summary>Runs of <paramref name="preset"/> through <paramref name="roles"/>, keeping <paramref name="state"/>.</summary>
    /// <param name="roles">The reads, the travel, the explore, the pick-up and the new game.</param>
    /// <param name="carried">Whether a rune is carried by now.</param>
    /// <param name="targets">The runeword the runs are for.</param>
    /// <param name="clock">The waits and the time of the next round.</param>
    /// <param name="preset">The boss and their lair.</param>
    /// <param name="state">What the runs keep between them.</param>
    /// <param name="options">How often the character is run.</param>
    /// <param name="logger">The log lines.</param>
    public BossRun(FarmRoles roles, ICarriedItems carried, ICountessTargets targets, IGameClock clock, BossRunPreset preset,
        BossRunState state, BossRunOptions? options = null, ILogger<BossRun>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(roles);
        ArgumentNullException.ThrowIfNull(carried);
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(preset);
        ArgumentNullException.ThrowIfNull(state);
        (_roles, _carried, _targets, _clock, _preset, _state) = (roles, carried, targets, clock, preset, state);
        _options = options ?? new BossRunOptions();
        _logger = logger ?? (ILogger)NullLogger.Instance;
        if (_state.RunsLeft < 0)
            _state.RunsLeft = _options.RunsInARow;
    }

    private DateTimeOffset Now => _clock.Time.GetUtcNow();

    /// <summary>Told before the town visit that comes before a run, so that a dead mercenary is brought back there (null: not told).</summary>
    public Action? BossNext { get; init; }

    /// <inheritdoc/>
    public void BeforeTown() => BossNext?.Invoke();

    /// <summary>
    /// True while what is done in the game the character is in is lost with it (the seals open in the Chaos Sanctuary): no run then, which begins
    /// a new one. Null: never.
    /// </summary>
    public Func<bool>? KeepsGame { get; init; }

    /// <summary>True while the character cannot kill the boss as they are now (immune to all the character has): no run then. Null: never.</summary>
    public Func<bool>? Beyond { get; init; }

    /// <summary>How far the round has come, for each character; null: not told apart.</summary>
    public Learned.FarmRounds? Rounds { get; init; }

    private void Keep() => Rounds?.Keep(_preset.Name, _state.RunsLeft, _state.NextRound);

    // (The SampleBot's list keeps it as the Countess runes it was.)
    /// <inheritdoc/>
    public string Title => _state.Target is { } t ? $"Countess runes for {t.Plan.Runeword.Name}" : "Countess runes";

    /// <inheritdoc/>
    public string LogName => "CountessRunes";

    /// <inheritdoc/>
    public IReadOnlyList<MonsterId> RewardGivers => [];

    /// <inheritdoc/>
    public int MinimumLevel(ActivityContext context) => _options.MinimumLevel;

    /// <inheritdoc/>
    public Readiness Readiness(ActivityContext context) => Activities.Readiness.Ready;

    /// <summary>True between rounds, below the level, or with no runeword the runs are worth.</summary>
    public bool IsDone(ActivityContext context)
    {
        // (Asked in the game, once: who plays, and so whose round it is, cannot be told before.)
        if (!_state.Recalled)
        {
            _state.Recalled = true;
            _state.NextRound = _options.FirstAfter > TimeSpan.Zero ? Now + _options.FirstAfter : _state.NextRound;
            if (Rounds?.Of(_preset.Name) is { } kept && kept.NextRound <= Now + _options.Between)
                (_state.RunsLeft, _state.NextRound) = (Math.Clamp(kept.RunsLeft, 1, _options.RunsInARow), kept.NextRound);
        }

        if (KeepsGame?.Invoke() == true || Now < _state.NextRound || _roles.Reader.ReadMainPlayer() is not { } player || player.Level < _options.MinimumLevel || Beyond?.Invoke() == true)
            return true;
        // (Worked out again every 5 minutes: it weighs every runeword in every base kind.)
        if (Now - _state.TargetAt > TimeSpan.FromMinutes(5))
        {
            _state.TargetAt = Now;
            _state.Target = _targets.CountessTarget(_roles.Act.Act.Difficulty, _options.WorthRuns);
        }

        return _state.Target is not { } target || TakesTooLong(target);
    }

    // Whether the runs take this character so long that what the runeword adds is had sooner by going on.
    // (Reckoned at three minutes a run, a Lum for the mercenary's Smoke was worth 21 of them; they took a Paladin of 69 five minutes each in Hell, and then sixteen for none, driven out of the
    // cellar time after time between the quests of Act 3; run4655 06:10:49-06:20:47 and 06:42:40-06:59:16, 2 January 2027.)
    private bool TakesTooLong(CountessRunewordPlan target)
    {
        if (target.GainPerHourAt(_state.MinutesARun) is var hourly && (hourly >= RunewordPlanner.WorthAnHour || hourly >= target.GainPerHour))
            return false;
        if (_state.TooSlowFor != target.Plan.Runeword.Name)
        {
            _state.TooSlowFor = target.Plan.Runeword.Name;
            Log(_logger, $"No more Countess runs for {target.Plan}: a run takes the character {_state.MinutesARun:F0} minutes, about {target.Runs:F0} of them for it, {hourly:F0} an hour, less than the {RunewordPlanner.WorthAnHour:F0} worth going for.");
        }

        return true;
    }

    /// <summary>One run: to the lair, the boss found and fought, their drop picked up, a new game.</summary>
    public Task RunAsync(ActivityContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Run(context, cancellationToken);
    }

    // The run (.claude/rules/flow-and-interrupts.md): the journey, the exploring and the new game awaited in its marks.
    private async Task Run(ActivityContext context, CancellationToken cancellationToken)
    {
        var began = Now;
        try
        {
            await RunOnceAsync(context, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _state.Spent += Now - began;
        }
    }

    private async Task RunOnceAsync(ActivityContext context, CancellationToken cancellationToken)
    {
        if (_state.Target is not { } target)
            return;
        var missing = target.Missing.Where(r => !_carried.HasItem(r)).Distinct().ToList();
        if (missing.Count == 0)
        {
            Log(_logger, $"Countess runes: the runes for {target.Plan.Runeword.Name} are all owned now.");
            _state.TargetAt = DateTimeOffset.MinValue;
            return;
        }

        var runsInARow = _options.RunsInARow;
        Log(_logger, $"Countess runes for {target.Plan} (missing {string.Join(", ", target.Missing.Select(r => r.ToString().Replace("Rune", "")))}, "
                + $"about {target.Runs:F0} runs; run {runsInARow - _state.RunsLeft + 1} of {runsInARow}).");
        using var reason = context.Reporter.Because($"{target.Plan} wants {string.Join(", ", target.Missing.Select(r => r.ToString().Replace("Rune", "")))}, which the Countess drops: run {runsInARow - _state.RunsLeft + 1} of {runsInARow}");
        await _roles.Bus.InvokeAsync(new Navigation.TravelTo(_preset.Lair), cancellationToken).ConfigureAwait(false);
        await _roles.Bus.InvokeAsync(new Navigation.ExploreLevel(() => _roles.Reader.ReadMonsters().Any(_preset.IsBoss)), cancellationToken).ConfigureAwait(false);
        await _steps.MarkAsync($"fighting {_preset.Name}", cancellationToken).ConfigureAwait(false);
        // (Said outright: one killed by hammers meant for their guards left no line of their end; run4122 23:33:54, 25 December 2026.)
        // (Their drop picked up as a quest's boss's is, the monsters about it fought first: a pick-up alone leaves off while one is near, and with a minion of the
        // Countess's 5 off the character left for a new game in the second they fell, their runes left lying; run4179 15:50:20, 26 December 2026.)
        var killed = await _roles.Bus.InvokeAsync<bool>(new Quests.KillBoss(_preset.IsBoss, _preset.Name), cancellationToken).ConfigureAwait(false);
        Log(_logger, $"{_preset.Name} {(killed ? "killed" : "not killed")}: run {runsInARow - _state.RunsLeft + 1} of {runsInARow}.");
        _state.Made++;
        if (--_state.RunsLeft <= 0)
        {
            _state.RunsLeft = runsInARow;
            _state.NextRound = Now + _options.Between;
            _state.TargetAt = DateTimeOffset.MinValue;
            Log(_logger, $"Countess runes: {runsInARow} runs done; on with the game, three more in {_options.Between.TotalMinutes:F0} minutes if still wanted.");
        }

        Keep();

        await _roles.NewGames.NewGameAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public void PutOff(string why)
    {
        _state.RunsLeft = _options.RunsInARow;
        _state.NextRound = Now + _options.Between;
        _state.TargetAt = DateTimeOffset.MinValue;
        Keep();
        Log(_logger, $"{Title}: put off for {_options.Between.TotalMinutes:F0} minutes ({why}); on with the game.");
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
