using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Town;

// Moved verbatim at stage 69 (step 19) of the architecture's migration from the SampleBot's TownChores: whether the belt runs short,
// the potions bought and the belt refilled, the extra mana columns drunk empty. What they asked of the bot is given to it:
// the reader, the belt's keys, what to buy, the purchases and the belt's refill. The visit's panels' clicks are passed in.
// The log line goes through ILogger in the same words; the wait is the game clock's under the same name, awaited.

/// <summary>The belt's potions seen to in town: bought when it runs short, its columns shared between healing and mana.</summary>
public sealed partial class BeltStocker
{
    private readonly GameReader _reader;
    private readonly IGameInput _input;
    private readonly IGameClock _clock;
    private readonly KeyBindingsCache _keys;
    private readonly IRestockPlan _plan;
    private readonly Wolverine.IMessageBus _bus;
    private readonly BeltRefiller _refiller;
    private readonly ILogger _logger;

    /// <summary>The belt stocked by <paramref name="plan"/>.</summary>
    /// <param name="reader">The belt read.</param>
    /// <param name="input">The belt's keys pressed.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="keys">The game's key bindings.</param>
    /// <param name="plan">What to buy, and whether the belt wants a mana potion.</param>
    /// <param name="bus">The commands' bus: the potions bought.</param>
    /// <param name="refiller">The belt refilled from the inventory.</param>
    /// <param name="logger">The log lines.</param>
    public BeltStocker(GameReader reader, IGameInput input, IGameClock clock, KeyBindingsCache keys, IRestockPlan plan, Wolverine.IMessageBus bus,
        BeltRefiller refiller, ILogger<BeltStocker>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(refiller);
        (_reader, _input, _clock, _keys, _plan, _bus) = (reader, input, clock, keys, plan, bus);
        _refiller = refiller;
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>Whether gold is being farmed: the belt's potions are kept for the fight it is for then, none drunk to change a column's kind; null: never.</summary>
    public Func<bool>? HuntsGold { get; init; }

    /// <summary>True when a slot of the belt is empty, or it holds fewer mana potions than the build's columns take: all the character drinks from is the belt, so no visit leaves it short.</summary>
    public bool BeltRunsShort()
    {
        var belt = _reader.ReadInventory().Belt;
        // (Or too few mana potions in it: a belt full of healing potions bought none, out of mana again in Act 5.)
        return belt.Items.Count < belt.Rows * 4 || _plan.ManaMissing();
    }

    /// <summary>Potions bought (paid from the stash's gold too: no trip to the stash for it), then the belt refilled.</summary>
    /// <param name="ui">The visit's panels' clicks.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    internal async Task TopUpPotionsAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ui);
        // A column of a kind beyond the layout's drunk empty first, so the potions bought have their place.
        await FreeBeltForHealingAsync(cancellationToken).ConfigureAwait(false);
        // (Paid from the stash's gold too: no trip to the stash for it.)
        await _bus.InvokeAsync(new BuyPotions(), cancellationToken).ConfigureAwait(false);
        await _bus.InvokeAsync<int>(new Survival.RefillBelt(), cancellationToken).ConfigureAwait(false);
    }

    // The table's cost of the weakest potion of a kind, which every act's shop sells first (none for a rejuvenation, which none sells).
    private int Cheapest(PotionType kind) => kind switch
    {
        PotionType.Healing => _reader.Database.Items.Find(ItemId.MinorHealingPotion)?.Cost ?? 0,
        PotionType.Mana => _reader.Database.Items.Find(ItemId.MinorManaPotion)?.Cost ?? 0,
        _ => 0,
    };

    /// <summary>
    /// The belt's columns made those of the layout: while a kind it plans lacks a column and another holds one too many
    /// (healing potions picked up in a mana column, a third column of mana), that column is drunk empty in town, where
    /// potions are cheap, and filled with its own kind. Not when their gold does not buy what would fill it.
    /// </summary>
    /// <param name="cancellationToken">Ends the waits early.</param>
    internal async Task FreeBeltForHealingAsync(CancellationToken cancellationToken = default)
    {
        // The belt as it came back: what the character drank shares its columns between healing and mana (IBeltUse).
        // (Here, for every visit: a whole one buys without TopUpPotions, and learned nothing. Thornwyn drank 33 mana potions and 10 healing ones, the rejuvenations' column taken
        // from mana all the while by what was learned three days before, and was in town for mana four times in ten minutes; run4312-4313 05:18-05:33, 28 December 2026.)
        if ((_plan as IBeltUse)?.Observe(_reader.ReadInventory().Belt) is { } learned)
            Log(_logger, learned);
        // (No mana potion is planned for a hunt, so a mana column was one too many: Super Mana Potions of 900 gold each drunk in town, with Baal waiting at 57 %; run4552 23:41:26,
        // 30 December 2026.)
        if (HuntsGold?.Invoke() == true)
            return;
        var told = -1;
        for (var round = 0; round < 8; round++)
        {
            var belt = _reader.ReadInventory().Belt;
            if (BeltNeeds.ColumnToFree(belt, _plan.BeltLayout()) is not { } column
                || !BeltNeeds.PaysToFree(belt, _plan.BeltLayout(), column, _reader.ReadMainPlayer()?.TotalGold ?? 0, Cheapest))
                return;
            await _refiller.ShutTheShopAsync(cancellationToken).ConfigureAwait(false);
            if (told != column)
                Log(_logger, $"Belt column {column + 1} holds {belt.Items.First(i => i.Position.X % 4 == column).Class}, more columns of it than wanted: drinking it empty for another kind.");
            told = column;
            _input.Press(_keys.Keys.UseBelt[column]);
            // (The next as soon as this one is gone from the belt; 700 ms caps a key the game did not take.)
            await _clock.UntilAsync(() => _reader.ReadInventory().Belt.Items.Count < belt.Items.Count, TimeSpan.FromMilliseconds(700),
                "TownChores.FreeBeltForHealing", cancellationToken).ConfigureAwait(false);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
