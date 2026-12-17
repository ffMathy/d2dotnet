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

// Stage 52 of docs/architecture.md, sections 5.6 and 9: the SampleBot's CountessRunesQuest (CountessRunesQuest.cs), moved
// verbatim. Its constants are BossRunOptions', the boss and her lair the preset's (BossRuns.CountessForRunewordRunes), its
// state (the runs left, the next round, the target and when it was worked out) a BossRunState the caller keeps, so the
// run itself can be made anew each time. DateTime.UtcNow is the clock's TimeProvider.
// Stage 69 (step 17): the ILegacyFarming seam is retired; the roles it forwarded to are the FarmRoles (the reads, the act's
// map, the travel, the explore, the pick-up, the new game), what she carries, the Countess's target and the boss fight.

/// <summary>A boss farmed in its lair for the runes of a runeword: where, who, and what the log calls her.</summary>
/// <param name="Lair">The level she is in.</param>
/// <param name="Name">Her name, as a player says it ("The Countess").</param>
/// <param name="IsBoss">Picks her out of the monsters about.</param>
public sealed record BossRunPreset(AreaId Lair, string Name, Func<Monster, bool> IsBoss);

/// <summary>The boss runs the library knows.</summary>
public static class BossRuns
{
    /// <summary>
    /// The Countess in the Forgotten Tower's cellar, for the runes of a runeword worth having that she drops often at the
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
}

/// <summary>
/// Runes from a boss for a runeword worth having: when a runeword her runes do not make yet would be clearly better than
/// what she or the mercenary wears (in its best base kind), and every rune it still needs is one the boss drops often at
/// this difficulty (the Countess: Normal up to Ral, Nightmare up to Io, Hell up to Ist, the low ones far the likeliest),
/// <see cref="BossRunOptions.RunsInARow"/> runs, a new game each; then the game goes on for
/// <see cref="BossRunOptions.Between"/> before more. The base is bought by the shop hunt, the runeword made by the town
/// chores.
/// </summary>
public sealed partial class BossRun : IDeferrableActivity, IActivitySteps
{
    private readonly FarmRoles _roles;
    private readonly ICarriedItems _carried;
    private readonly ICountessTargets _targets;
    private readonly IBossFight _bosses;
    private readonly IGameClock _clock;
    private readonly BossRunPreset _preset;
    private readonly BossRunState _state;
    private readonly BossRunOptions _options;
    private readonly ILogger _logger;

    /// <summary>Runs of <paramref name="preset"/> through <paramref name="roles"/>, keeping <paramref name="state"/>.</summary>
    /// <param name="roles">The reads, the travel, the explore, the pick-up and the new game.</param>
    /// <param name="carried">Whether a rune is carried by now.</param>
    /// <param name="targets">The runeword the runs are for.</param>
    /// <param name="bosses">The fight with the boss.</param>
    /// <param name="clock">The waits and the time of the next round.</param>
    /// <param name="preset">The boss and her lair.</param>
    /// <param name="state">What the runs keep between them.</param>
    /// <param name="options">How often she is run.</param>
    /// <param name="logger">The log lines.</param>
    public BossRun(FarmRoles roles, ICarriedItems carried, ICountessTargets targets, IBossFight bosses, IGameClock clock, BossRunPreset preset,
        BossRunState state, BossRunOptions? options = null, ILogger<BossRun>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(roles);
        ArgumentNullException.ThrowIfNull(carried);
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(bosses);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(preset);
        ArgumentNullException.ThrowIfNull(state);
        (_roles, _carried, _targets, _bosses, _clock, _preset, _state) = (roles, carried, targets, bosses, clock, preset, state);
        _options = options ?? new BossRunOptions();
        _logger = logger ?? (ILogger)NullLogger.Instance;
        if (_state.RunsLeft < 0)
            _state.RunsLeft = _options.RunsInARow;
    }

    private DateTimeOffset Now => _clock.Time.GetUtcNow();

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
        if (Now < _state.NextRound || _roles.Reader.ReadMainPlayer() is not { } player || player.Level < _options.MinimumLevel)
            return true;
        // (Worked out again every 5 minutes: it weighs every runeword in every base kind.)
        if (Now - _state.TargetAt > TimeSpan.FromMinutes(5))
        {
            _state.TargetAt = Now;
            _state.Target = _targets.CountessTarget(_roles.Act.Act.Difficulty, _options.WorthRuns);
        }

        return _state.Target is null;
    }

    /// <summary>One run: to the lair, the boss found and fought, her drop picked up, a new game.</summary>
    public Task RunAsync(ActivityContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        return _roles.Runner.RunAsync(Run(context), cancellationToken: cancellationToken);
    }

    /// <summary>One run (<see cref="RunAsync"/>) as a routine, for the goal to nest.</summary>
    /// <param name="context">The run's context.</param>
    public Routine Run(ActivityContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return ct => Run(context, ct);
    }

    // The run as a routine (docs/architecture/supervisor.md 7.4): the journey, the exploring and the new game nested.
    private async IAsyncEnumerable<RoutineMark> Run(ActivityContext context, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (_state.Target is not { } target)
            yield break;
        var missing = target.Missing.Where(r => !_carried.HasItem(r)).Distinct().ToList();
        if (missing.Count == 0)
        {
            Log(_logger, $"Countess runes: the runes for {target.Plan.Runeword.Name} are all owned now.");
            _state.TargetAt = DateTimeOffset.MinValue;
            yield break;
        }

        var runsInARow = _options.RunsInARow;
        Log(_logger, $"Countess runes for {target.Plan} (missing {string.Join(", ", target.Missing.Select(r => r.ToString().Replace("Rune", "")))}, "
                + $"about {target.Runs:F0} runs; run {runsInARow - _state.RunsLeft + 1} of {runsInARow}).");
        using var reason = context.Reporter.Because($"{target.Plan} wants {string.Join(", ", target.Missing.Select(r => r.ToString().Replace("Rune", "")))}, which the Countess drops: run {runsInARow - _state.RunsLeft + 1} of {runsInARow}");
        await foreach (var mark in Journeys.To(_roles.Traveler, _preset.Lair)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        await foreach (var mark in Explorations.Of(_roles.Explorer, until: () => _roles.Reader.ReadMonsters().Any(_preset.IsBoss))(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        yield return new RoutineMark($"fighting {_preset.Name}");
        await _bosses.FightAsync(_preset.IsBoss, _preset.Name, cancellationToken: cancellationToken).ConfigureAwait(false);
        // (What she drops lies once her body is down: until none of hers is still dying, 800 ms, the fixed wait it was,
        // capping it.)
        await _clock.UntilAsync(() => !_roles.Reader.ReadMonsters().Any(m => _preset.IsBoss(m) && m.Mode == Quests.BossLoot.Dying),
            TimeSpan.FromMilliseconds(800), "CountessRunesQuest.Run", cancellationToken).ConfigureAwait(false);
        yield return new RoutineMark($"picking up what {_preset.Name} dropped");
        await _roles.Loot.PickUpNearbyAsync(30, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (--_state.RunsLeft <= 0)
        {
            _state.RunsLeft = runsInARow;
            _state.NextRound = Now + _options.Between;
            _state.TargetAt = DateTimeOffset.MinValue;
            Log(_logger, $"Countess runes: {runsInARow} runs done; on with the game, three more in {_options.Between.TotalMinutes:F0} minutes if still wanted.");
        }

        await foreach (var mark in NewGames.Of(_roles.NewGames)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
    }

    /// <inheritdoc/>
    public void PutOff(string why)
    {
        _state.RunsLeft = _options.RunsInARow;
        _state.NextRound = Now + _options.Between;
        _state.TargetAt = DateTimeOffset.MinValue;
        Log(_logger, $"{Title}: put off for {_options.Between.TotalMinutes:F0} minutes ({why}); on with the game.");
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
