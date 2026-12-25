using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Town;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Farming;

// Stage 52 of the architecture's migration (.claude/rules/roles-and-registration.md): the SampleBot's GoldFarmQuest kept a purchase waiting for gold
// in statics (_requested, _target, _farming; GoldFarmQuest.cs), and QuestRunner.Next asked every quest twice over so that a
// request made by a later quest's check was seen. They are this blackboard now, and the selector puts the gold farming
// first while a request is open (Goals.PriorityActivitySelector). Departure, and why: it lives in Farming (L4), not Goals,
// since GoldFarmRun (L4) reads and writes it and a layer uses only those below it; and the farming state is kept here
// beside the request (Request's guard reads it, as it read _farming), not in GoldFarmRun, which is made anew each time.

/// <summary>A purchase waiting for gold.</summary>
/// <param name="Gold">What it costs.</param>
/// <param name="ForWhat">What it is for, as a player says it ("a mercenary").</param>
public sealed record FundsRequest(int Gold, string ForWhat);

/// <summary>A blackboard for "I need gold before this", which the gold farming reads.</summary>
/// <remarks>
/// Default <see cref="FundsRequests"/>, which is the <see cref="D2Dotnet.Automation.Town.IGoldRequests"/> too.
/// Register one of your own before <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/GoalRoles.cs" region="IFundsRequests"/></example>
public interface IFundsRequests
{
    /// <summary>The request waiting for the farming to start, or null.</summary>
    FundsRequest? Open { get; }

    /// <summary>The gold farmed to, fixed as the farming starts; before it, what the open request costs.</summary>
    int Target { get; }

    /// <summary>True while gold is being farmed (until <see cref="Target"/> is reached).</summary>
    bool Farming { get; }

    /// <summary>Asks for gold farming for <paramref name="forWhat"/>, which costs <paramref name="gold"/>.</summary>
    void Request(int gold, string forWhat);

    /// <summary>The farming starts: the open request is taken up.</summary>
    void BeginFarming();

    /// <summary>The open request is dropped: the gold is there already.</summary>
    void Withdraw();

    /// <summary>The farming reached its target: done, nothing farmed for any more.</summary>
    void Satisfied();
}

/// <summary>The gold farmed for one purchase, fixed as its farming starts.</summary>
/// <param name="ForWhat">What is bought with it, as a player says it ("the mercenary's resurrection").</param>
/// <param name="Needed">What it costs (0: nothing waits for it, the gold is for a later one).</param>
/// <param name="Had">The gold the character had as the farming started.</param>
/// <param name="Target">The gold farmed to.</param>
public sealed record FundsGoal(string ForWhat, int Needed, int Had, int Target)
{
    /// <summary>
    /// The goal for <paramref name="needed"/> gold with <paramref name="had"/>: what is missing, <paramref name="timesMissing"/>
    /// times over (the repairs and potions on the way come out of it, and the next small thing), at most what purse and stash
    /// hold; what the character has when nothing is missing. (The user's rule, 14 December 2026: 20,000 of 50,000 farms to 110,000.)
    /// </summary>
    public static FundsGoal For(string forWhat, int needed, int had, double timesMissing, long holds) =>
        new(forWhat, needed, had, needed <= had ? had : (int)Math.Max(needed, Math.Min(had + (timesMissing * ((double)needed - had)), Math.Min(holds, int.MaxValue))));
}

/// <summary>What gold is being farmed for, for the panel.</summary>
/// <remarks>Default <see cref="FundsRequests"/>.</remarks>
/// <example><code source="../../../docs/samples/Roles/GoalRoles.cs" region="IFundsGoal"/></example>
public interface IFundsGoal
{
    /// <summary>The purchase farmed for, or null while none is.</summary>
    FundsGoal? Goal { get; }
}

// (Stage 69, step 14: also the town's IGoldRequests, which the mercenary's hire asks for gold farming through; the same
// Request.)
/// <summary>The default <see cref="IFundsRequests"/>: gold only for something named that the character is to buy.</summary>
public sealed partial class FundsRequests : IFundsRequests, IGoldRequests, IFundsGoal
{
    private readonly int _floor;
    private readonly ILogger _logger;

    // The purchase waiting for gold (the mercenary's resurrection, a runeword's base).
    private FundsRequest? _open;

    /// <summary>The purchases waiting for gold.</summary>
    /// <param name="floor">The least that is ever asked for; no request is smaller.</param>
    /// <param name="logger">The log lines.</param>
    public FundsRequests(int floor = GoldFarmOptions.DefaultStopAt, ILogger<FundsRequests>? logger = null)
    {
        _floor = floor;
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The gold the character has (carried and stashed) and the most purse and stash hold at their level; null: exactly the price is farmed to.</summary>
    public Func<(int Gold, long Holds)>? Held { get; init; }

    /// <summary>Whether what is farmed for now will be bought again soon (a mercenary, before a boss only they can hurt): the price once more is farmed for after it is bought (null: never).</summary>
    public Func<bool>? OnceMore { get; init; }

    /// <summary>Whether something waits that is lost with time (a hurt boss): nothing is farmed for once more then (null: never).</summary>
    public Func<bool>? Hurries { get; init; }

    // Whether the goal farmed for now is one to have the price of once more.
    private bool _onceMore;

    /// <summary>How many times what is missing is farmed.</summary>
    public double TimesMissing { get; init; } = 3;

    /// <inheritdoc/>
    public FundsRequest? Open => Farming ? null : _open;

    /// <inheritdoc/>
    public FundsGoal? Goal { get; private set; }

    /// <inheritdoc/>
    // (The price while it waits; the goal, fixed, while it is farmed for; 0 with nothing to buy.)
    public int Target => Goal?.Target ?? _open?.Gold ?? 0;

    /// <inheritdoc/>
    public bool Farming
    {
        get;
        private set
        {
            field = value;
            // (Stage 69, step 5: the field's mode follows it, for what reads the farming below this layer: the repairs.)
            FieldMode?.Farming = value;
        }
    }

    /// <summary>The field's mode, whose farming flag follows <see cref="Farming"/> (null: none kept).</summary>
    public FieldMode? FieldMode { get; init; }

    /// <summary>Asks for gold farming for <paramref name="forWhat"/>, which costs <paramref name="gold"/>.</summary>
    /// <remarks>Gold farmed for one thing is not farmed for a second at once: the second is asked for again at its next look.</remarks>
    public void Request(int gold, string forWhat)
    {
        if (Farming)
            return;
        gold = Math.Max(_floor, gold);
        var news = _open?.ForWhat != forWhat;
        // (The dearest of those waiting, and of one purchase what it is known to cost now.)
        if (news && _open is { } waiting && waiting.Gold >= gold)
            return;
        _open = new FundsRequest(gold, forWhat);
        if (news)
            Log(_logger, $"Gold farming first: {forWhat} ({gold:N0} needed).");
    }

    /// <inheritdoc/>
    // (Run 2638: 26,230 gold asked for the resurrection, the loot sold and the mercenary back 30 s later in the same visit,
    // and then farmed for all the same.)
    public void Bought(string forWhat)
    {
        if ((Goal?.ForWhat ?? _open?.ForWhat) != forWhat)
            return;
        // (Bought with the last of the gold before the Grand Vizier of Chaos, the mercenary dead again half a minute later, and nine minutes of farming for the
        // next, in which the boss's life came back: 2 % to 93 %; run4060 04:53:04-05:02:39, 25 December 2026.)
        if (Farming && Goal is { } goal && _onceMore && Hurries?.Invoke() != true && Held?.Invoke().Gold is { } left && left < goal.Needed)
        {
            _onceMore = false;
            Goal = new FundsGoal($"{forWhat} once more", 0, left, goal.Needed); // (nothing is waiting for it: any of it will do when the farming has to end)
            Log(_logger, $"Bought {forWhat}; farming on for the next: {left:N0} of {goal.Needed:N0}.");
            return;
        }

        Satisfied();
        Log(_logger, $"No gold farming for {forWhat} any more: bought.");
    }

    /// <inheritdoc/>
    public void BeginFarming()
    {
        if (_open is not { } open)
            return;
        var (had, holds) = Held?.Invoke() ?? (0, open.Gold);
        Goal = FundsGoal.For(open.ForWhat, open.Gold, had, TimesMissing, holds);
        Farming = true;
        _onceMore = OnceMore?.Invoke() == true;
        Log(_logger, $"Gold for {Goal.ForWhat}: {had:N0} of {Goal.Target:N0} ({Goal.Needed:N0} needed).");
    }

    /// <inheritdoc/>
    public void Withdraw() => _open = null;

    /// <inheritdoc/>
    public void Satisfied()
    {
        Farming = false;
        (Goal, _open, _onceMore) = (null, null, false);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}

/// <summary>An activity that answers <see cref="IFundsRequests"/>: the selector puts it first while one is open.</summary>
/// <remarks>
/// The default is <see cref="GoldFarmRun"/>, which a bot registers itself as a
/// <see cref="D2Dotnet.Automation.Goals.PlacedActivity"/> (the library registers none).
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/GoalRoles.cs" region="IFundsActivity"/></example>
public interface IFundsActivity : IActivity;
