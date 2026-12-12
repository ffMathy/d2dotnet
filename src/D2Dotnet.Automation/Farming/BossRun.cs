using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Farming;

// Stage 52 of docs/architecture.md, sections 5.6 and 9: the SampleBot's CountessRunesQuest (CountessRunesQuest.cs), moved
// verbatim. Its constants are BossRunOptions', the boss and her lair the preset's (BossRuns.CountessForRunewordRunes), its
// state (the runs left, the next round, the target and when it was worked out) a BossRunState the caller keeps, so the
// run itself can be made anew round the seam each time. DateTime.UtcNow is the clock's TimeProvider.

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
public sealed partial class BossRun : IActivity
{
    private readonly ILegacyFarming _bot;
    private readonly IGameClock _clock;
    private readonly BossRunPreset _preset;
    private readonly BossRunState _state;
    private readonly BossRunOptions _options;
    private readonly ILogger _logger;

    /// <summary>Runs of <paramref name="preset"/> through <paramref name="bot"/>, keeping <paramref name="state"/>.</summary>
    public BossRun(ILegacyFarming bot, IGameClock clock, BossRunPreset preset, BossRunState state, BossRunOptions? options = null,
        ILogger<BossRun>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(bot);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(preset);
        ArgumentNullException.ThrowIfNull(state);
        (_bot, _clock, _preset, _state) = (bot, clock, preset, state);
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
        if (Now < _state.NextRound || _bot.ReadPlayer() is not { } player || player.Level < _options.MinimumLevel)
            return true;
        // (Worked out again every 5 minutes: it weighs every runeword in every base kind.)
        if (Now - _state.TargetAt > TimeSpan.FromMinutes(5))
        {
            _state.TargetAt = Now;
            _state.Target = _bot.CountessTarget(_bot.Difficulty, _options.WorthRuns);
        }

        return _state.Target is null;
    }

    /// <summary>One run: to the lair, the boss found and fought, her drop picked up, a new game.</summary>
    public async Task RunAsync(ActivityContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_state.Target is not { } target)
            return;
        var missing = target.Missing.Where(r => !_bot.HasItem(r)).Distinct().ToList();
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
        await _bot.TravelToAsync(_preset.Lair, fight: true, cancellationToken: cancellationToken).ConfigureAwait(false);
        await _bot.ExploreLevelAsync(until: () => _bot.ReadMonsters().Any(_preset.IsBoss), cancellationToken: cancellationToken).ConfigureAwait(false);
        await _bot.FightBossAsync(_preset.IsBoss, _preset.Name, cancellationToken: cancellationToken).ConfigureAwait(false);
        await _clock.DelayAsync(TimeSpan.FromMilliseconds(800), "CountessRunesQuest.Run", cancellationToken: cancellationToken).ConfigureAwait(false);
        await _bot.PickUpNearbyAsync(30, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (--_state.RunsLeft <= 0)
        {
            _state.RunsLeft = runsInARow;
            _state.NextRound = Now + _options.Between;
            _state.TargetAt = DateTimeOffset.MinValue;
            Log(_logger, $"Countess runes: {runsInARow} runs done; on with the game, three more in {_options.Between.TotalMinutes:F0} minutes if still wanted.");
        }

        await _bot.NewGameAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
