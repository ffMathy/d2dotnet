using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Town;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Farming;

// Stage 52 of docs/architecture.md, sections 5.6 and 8.2: the SampleBot's GoldFarmQuest kept a purchase waiting for gold
// in statics (_requested, _target, _farming; GoldFarmQuest.cs), and QuestRunner.Next asked every quest twice over so that a
// request made by a later quest's check was seen. They are this blackboard now, and the selector puts the gold farming
// first while a request is open (Goals.PriorityActivitySelector). Departure, and why: it lives in Farming (L4), not Goals,
// since GoldFarmRun (L4) reads and writes it and a layer uses only those below it; and the farming state is kept here
// beside the request (Request's guard reads it, as it read _farming), not in GoldFarmRun, which is made anew each time.

/// <summary>A purchase waiting for gold.</summary>
/// <param name="Gold">The gold to farm to.</param>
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

    /// <summary>The gold farmed to: the floor, or more for a dearer purchase.</summary>
    int Target { get; }

    /// <summary>True while gold is being farmed (until <see cref="Target"/> is reached).</summary>
    bool Farming { get; }

    /// <summary>Asks for gold farming until <paramref name="gold"/> (at least the floor), for <paramref name="forWhat"/>.</summary>
    void Request(int gold, string forWhat);

    /// <summary>The farming starts: the open request is taken up.</summary>
    void BeginFarming();

    /// <summary>The open request is dropped: the gold is there already.</summary>
    void Withdraw();

    /// <summary>The farming reached its target: done, the target back to the floor.</summary>
    void Satisfied();
}

// (Stage 69, step 14: also the town's IGoldRequests, which the mercenary's hire asks for gold farming through; the same
// Request.)
/// <summary>The default <see cref="IFundsRequests"/>.</summary>
public sealed partial class FundsRequests : IFundsRequests, IGoldRequests
{
    private readonly int _floor;
    private readonly ILogger _logger;

    // Something to buy is waiting for gold (the Leaf staff, the mercenary's resurrection): farming until _target.
    private bool _requested;
    private string _forWhat = "";

    /// <summary>Requests farmed at least to <paramref name="floor"/>.</summary>
    public FundsRequests(int floor = GoldFarmOptions.DefaultStopAt, ILogger<FundsRequests>? logger = null)
    {
        _floor = floor;
        Target = floor;
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <inheritdoc/>
    public FundsRequest? Open => _requested ? new FundsRequest(Target, _forWhat) : null;

    // The gold farmed to: StopAt, or more for a dearer purchase (a resurrection took 11,000).
    /// <inheritdoc/>
    public int Target { get; private set; }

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

    /// <summary>
    /// Asks for gold farming until <paramref name="gold"/> (at least the floor): a purchase waiting for the gold.
    /// </summary>
    public void Request(int gold, string forWhat)
    {
        Target = Math.Max(Target, gold);
        if (_requested || Farming)
            return;
        _requested = true;
        _forWhat = forWhat;
        Log(_logger, $"Gold farming first: {forWhat} (to {Target:N0}).");
    }

    /// <inheritdoc/>
    // (Run 2638: 26,230 gold asked for the resurrection, the loot sold and the mercenary back 30 s later in the same visit,
    // and then farmed for all the same.)
    public void Bought(string forWhat)
    {
        if (!(_requested || Farming) || _forWhat != forWhat)
            return;
        _requested = false;
        Target = _floor;
        Log(_logger, $"No gold farming for {forWhat} any more: bought.");
    }

    /// <inheritdoc/>
    public void BeginFarming()
    {
        Farming = true;
        _requested = false;
    }

    /// <inheritdoc/>
    public void Withdraw() => _requested = false;

    /// <inheritdoc/>
    public void Satisfied()
    {
        Farming = false;
        Target = _floor;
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
