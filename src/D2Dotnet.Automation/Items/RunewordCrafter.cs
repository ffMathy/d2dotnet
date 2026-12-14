using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Items;

// Stage 39 of docs/architecture.md: the SampleBot's Runewords.MakeAll and Make, moved verbatim with their comments. The
// runes come out of the stash through the Town's StashService (StashPanel.Take forwarded there since stage 38), the clicks
// go through the inventory panel and the bot's own GameUi (was bot.Ui), the waits are the game's clock with their old names;
// a base the rune did not go into is the planner's (Refuse). The panels' close, the cursor, Failure and Proof were
// the bot's (ILegacyTownServices), the TownServiceRoles' since stage 69 (step 14). The log lines go through [LoggerMessage] in the same words.

/// <summary>In town: the runewords her runes make in the bases she carries, made (the runes put in, in order).</summary>
public sealed partial class RunewordCrafter
{
    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly RunewordPlanner _planner;
    private readonly StashService _stash;
    private readonly InventoryPanel _inventory;
    private readonly GameUi _ui;
    private readonly TownServiceRoles _roles;
    private readonly ILogger _logger;

    /// <summary>The crafter over the planner's plans.</summary>
    /// <param name="reader">The inventory.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="planner">The runewords worth making, and the bases refused.</param>
    /// <param name="stash">The runes taken from the stash.</param>
    /// <param name="inventory">The inventory panel.</param>
    /// <param name="ui">The panels' clicks (the bot's own).</param>
    /// <param name="roles">The roles that were the SampleBot's (her, the town, what she carries, the cursor, the panels, the clicks, the pictures).</param>
    /// <param name="logger">The log lines.</param>
    public RunewordCrafter(GameReader reader, IGameClock clock, RunewordPlanner planner, StashService stash, InventoryPanel inventory, GameUi ui,
        TownServiceRoles roles, ILogger<RunewordCrafter>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(planner);
        ArgumentNullException.ThrowIfNull(stash);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(roles);
        (_reader, _clock, _planner, _stash, _inventory, _ui, _roles) = (reader, clock, planner, stash, inventory, ui, roles);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>
    /// In town: every carried base whose best runeword is worth making gets it: the runes taken from the stash, put in
    /// in order (a rune picked up and put on the base), then worn by the usual upgrade checks. True when one was made.
    /// </summary>
    public async Task<bool> MakeAllAsync(CancellationToken cancellationToken = default)
    {
        var made = false;
        for (var round = 0; round < 4; round++)
        {
            var carried = _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();
            var plan = carried.Where(i => i.Quality is ItemQuality.Normal or ItemQuality.Superior && !i.IsRuneword && _planner.Sockets(i) is > 0)
                .Select(i => _planner.BestFor(i)).OfType<RunewordPlan>().MaxBy(p => p.Gain);
            if (plan is null)
                return made;
            Log(_logger, $"Runeword: making {plan}.");
            if (!await MakeAsync(plan, cancellationToken: cancellationToken).ConfigureAwait(false))
                return made;
            made = true;
        }

        return made;
    }

    /// <summary>
    /// In town: <paramref name="plan"/>'s runeword made in its carried base: the runes taken from the stash, put in in order.
    /// True when the base is the runeword after them. (Public from stage 59, for the GameAgent's runeword asked by name.)
    /// </summary>
    public async Task<bool> MakeAsync(RunewordPlan plan, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        // The runes into the inventory: those carried first, the rest from the stash.
        var items = _reader.ReadInventory().Items;
        var carried = items.Where(i => i.Location == ItemLocation.Inventory && KeepPolicy.IsRune(i)).ToList();
        var fromStash = new List<Item>();
        foreach (var group in plan.Runeword.Runes.GroupBy(r => r))
        {
            var missing = group.Count() - carried.Count(i => i.Class == group.Key);
            fromStash.AddRange(items.Where(i => i.Location is ItemLocation.Stash or ItemLocation.StackedStash && i.Class == group.Key).Take(Math.Max(0, missing)));
        }

        if (fromStash.Count > 0 && !await _stash.TakeAsync(fromStash, $"for {plan.Runeword.Name}", cancellationToken).ConfigureAwait(false))
        {
            _roles.Proof.Failure($"Runeword: could not take the runes for {plan.Runeword.Name} from the stash.");
            return false;
        }

        foreach (var rune in plan.Runeword.Runes)
        {
            var inventory = _reader.ReadInventory().Items;
            if (inventory.FirstOrDefault(i => i.Location == ItemLocation.Inventory && i.Class == rune) is not { } stone
                || inventory.FirstOrDefault(i => i.Id == plan.Base.Id && i.Location == ItemLocation.Inventory) is not { } @base)
            {
                _roles.Proof.Failure($"Runeword: no {rune} or base to socket for {plan.Runeword.Name}.");
                return false;
            }

            _roles.Panels.ClosePanels();
            await _inventory.OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            _ui.ClickRightPanel(_inventory.CentreOf(stone));
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(400), "Runewords.Make", cancellationToken: cancellationToken).ConfigureAwait(false);
            _ui.ClickRightPanel(_inventory.CentreOf(@base));
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(600), "Runewords.Make", cancellationToken: cancellationToken).ConfigureAwait(false);
            await _roles.Cursor.ClearCursorAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            if (_reader.ReadInventory().Items.Any(i => i.Id == stone.Id && i.Location == ItemLocation.Socket))
                Log(_logger, $"Runeword: {rune} is in the {@base.Class}.");
            else
            {
                _roles.Proof.Failure($"Runeword: {rune} did not go into the {@base.Class}: that base is left alone from now on.");
                _planner.Refuse(plan.Base.Id);
                _roles.Panels.ClosePanels();
                return false;
            }
        }

        _roles.Panels.ClosePanels();
        var done = _reader.ReadInventory().Items.Any(i => i.Id == plan.Base.Id && i.IsRuneword);
        if (done)
            Log(_logger, $"Runeword: {plan.Runeword.Name} is made.");
        else
            _roles.Proof.Failure($"Runeword: the {plan.Base.Class} is no runeword after the runes of {plan.Runeword.Name}.");
        _roles.Proof.Proof(done ? $"{plan.Runeword.Name} made" : $"{plan.Runeword.Name} not made");
        return done;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
