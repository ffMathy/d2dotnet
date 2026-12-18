using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Activities;

// Stage 59 of the architecture's migration (.claude/rules/roles-and-registration.md): a runeword obtained, as the GameAgent's Runewords.ObtainAsync and
// ObtainBestAsync and the ObtainRuneword goal ask it. The making is the RunewordCrafter's, as the town chores make the
// runewords (Make for one asked by name, MakeAll for the best her runes and bases give); this activity says when it can
// run (the runes owned, a base carried) and goes to town for it. Wearing what is made stays the town visit's (its usual
// upgrade checks, for her or the mercenary), as after the chores' making.

/// <summary>
/// A runeword made in town from the runes she owns (carried or stashed) and a base she carries: one asked for by name, or
/// the best her runes and bases give.
/// </summary>
public sealed class ObtainRunewordActivity : IActivitySteps
{
    private readonly StepScope _steps = new();

    private readonly string? _name;
    private readonly bool _forMercenary;
    private readonly RunewordPlanner _planner;
    private readonly Wolverine.IMessageBus _bus;
    private readonly QuestServices _bot;
    private readonly GameDatabase _data;
    private bool _made;

    /// <summary>
    /// The runeword called <paramref name="name"/> (its name in runes.txt: "Insight"), for her or, with
    /// <paramref name="forMercenary"/>, the mercenary; null for the best her runes and bases give.
    /// </summary>
    public ObtainRunewordActivity(string? name, bool forMercenary, RunewordPlanner planner, Wolverine.IMessageBus bus, QuestServices bot,
        GameDatabase data)
    {
        ArgumentNullException.ThrowIfNull(planner);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(bot);
        ArgumentNullException.ThrowIfNull(data);
        (_name, _forMercenary, _planner, _bus, _bot, _data) = (name, forMercenary, planner, bus, bot, data);
    }

    /// <inheritdoc/>
    public string Title => _name is null
        ? "The best runeword her runes make"
        : $"{_name} for {(_forMercenary ? "the mercenary" : "her")}";

    /// <inheritdoc/>
    public string LogName => _name is null ? "BestRuneword" : $"Runeword {_name}";

    /// <inheritdoc/>
    public IReadOnlyList<MonsterId> RewardGivers => [];

    /// <summary>True once it is made in this run.</summary>
    public bool IsDone(ActivityContext context) => _made;

    /// <inheritdoc/>
    public int MinimumLevel(ActivityContext context) => 1;

    /// <summary>
    /// Ready with the runes and a base for it; not yet while a rune or a base is missing (said by name); blocked when no
    /// runeword is called so.
    /// </summary>
    public Readiness Readiness(ActivityContext context)
    {
        if (_name is null)
            return BestPlan() is null ? Activities.Readiness.NotYet("no runeword worth making with the runes and bases she has") : Activities.Readiness.Ready;
        if (Runeword() is not { } runeword)
            return Activities.Readiness.Blocked($"no runeword is called {_name}");
        var owned = _planner.OwnedRunes();
        var missing = runeword.Runes.GroupBy(r => r).Where(g => owned.GetValueOrDefault(g.Key) < g.Count()).Select(g => g.Key).ToList();
        if (missing.Count > 0)
            return Activities.Readiness.NotYet($"{string.Join(" and ", missing.Select(RuneName))} missing for {runeword.Name}");
        return Base(runeword) is null ? Activities.Readiness.NotYet($"no base for {runeword.Name} carried") : Activities.Readiness.Ready;
    }

    /// <summary>To town when she is out, then the runeword made.</summary>
    public Task RunAsync(ActivityContext context, CancellationToken cancellationToken = default) => _bot.Runner.RunAsync(Run(context), cancellationToken: cancellationToken);

    /// <summary>The runeword made (<see cref="RunAsync"/>) as a routine: the journey to town nested.</summary>
    /// <param name="context">The run's context.</param>
    public Routine Run(ActivityContext context) => Routines.Do("", RunCore);

    private async Task RunCore(CancellationToken cancellationToken)
    {
        if (_bot.Player().Area != _bot.Town)
        {
            await _steps.PullAsync(_bot.Travel(_bot.Town), cancellationToken).ConfigureAwait(false);
        }

        await _steps.MarkAsync(_name is null ? "making the runewords she can" : $"making {_name}", cancellationToken).ConfigureAwait(false);
        if (_name is null)
        {
            _made = await _bus.InvokeAsync<bool>(new MakeRunewords(), cancellationToken).ConfigureAwait(false);
            return;
        }

        if (Runeword() is not { } runeword || Base(runeword) is not { } @base)
            return;
        var gain = _planner.BestFor(@base) is { } best && best.Runeword == runeword ? best.Gain : 0;
        _made = await _bus.InvokeAsync<bool>(new MakeRuneword(new RunewordPlan(runeword, @base, gain, _forMercenary)), cancellationToken).ConfigureAwait(false);
    }

    private RunewordInfo? Runeword() =>
        _data.Runewords.FirstOrDefault(r => r.Enabled && string.Equals(r.Name, _name, StringComparison.OrdinalIgnoreCase));

    // A carried normal or superior base with as many sockets as the runeword has runes, of a type it goes in.
    private Item? Base(RunewordInfo runeword) =>
        _bot.ReadItems().FirstOrDefault(i => i.Location == ItemLocation.Inventory && _planner.Fits(runeword, i));

    // The best plan among the carried bases, as the crafter's MakeAll picks it.
    private RunewordPlan? BestPlan() =>
        _planner.BestFor(_bot.ReadItems().Where(i => i.Location == ItemLocation.Inventory
                                                     && i.Quality is ItemQuality.Normal or ItemQuality.Superior && !i.IsRuneword
                                                     && _planner.Sockets(i) is > 0))
            .MaxBy(p => p.Gain);

    // "Tir" for the TirRune.
    private static string RuneName(ItemId rune) => rune.ToString().Replace("Rune", "", StringComparison.Ordinal);
}
