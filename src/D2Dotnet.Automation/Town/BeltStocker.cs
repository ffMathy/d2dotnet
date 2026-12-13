using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Town;

// Moved verbatim at stage 69 (step 19) of docs/architecture.md from the SampleBot's TownChores: whether the belt runs short,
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
    private readonly RestockService _restock;
    private readonly BeltRefiller _refiller;
    private readonly ILogger _logger;

    /// <summary>The belt stocked by <paramref name="plan"/>.</summary>
    /// <param name="reader">The belt read.</param>
    /// <param name="input">The belt's keys pressed.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="keys">The game's key bindings.</param>
    /// <param name="plan">What to buy, and whether the belt wants a mana potion.</param>
    /// <param name="restock">The potions bought.</param>
    /// <param name="refiller">The belt refilled from the inventory.</param>
    /// <param name="logger">The log lines.</param>
    public BeltStocker(GameReader reader, IGameInput input, IGameClock clock, KeyBindingsCache keys, IRestockPlan plan, RestockService restock,
        BeltRefiller refiller, ILogger<BeltStocker>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(restock);
        ArgumentNullException.ThrowIfNull(refiller);
        (_reader, _input, _clock, _keys, _plan, _restock) = (reader, input, clock, keys, plan, restock);
        _refiller = refiller;
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>True when the belt is less than half full, or holds no mana potion the build needs.</summary>
    public bool BeltRunsShort()
    {
        var belt = _reader.ReadInventory().Belt;
        // (Or no mana potion in it: a belt full of healing potions bought none, out of mana again in Act 5.)
        return belt.Items.Count < belt.Rows * 4 / 2 || _plan.ManaMissing();
    }

    /// <summary>Potions bought (paid from the stash's gold too: no trip to the stash for it), then the belt refilled.</summary>
    /// <param name="ui">The visit's panels' clicks.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task TopUpPotionsAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ui);
        // (Paid from the stash's gold too: no trip to the stash for it.)
        await _restock.BuyPotionsAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);
        await _refiller.RefillBeltAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// A belt with more than two columns of mana potions has too little room for healing ones: in town, the extra mana
    /// columns are drunk empty (mana potions are cheap), so healing potions get columns.
    /// </summary>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task FreeBeltForHealingAsync(CancellationToken cancellationToken = default)
    {
        for (var round = 0; round < 8; round++)
        {
            var belt = _reader.ReadInventory().Belt;
            var manaColumns = belt.Items.Where(i => i.IsManaPotion).Select(i => i.Position.X % 4).Distinct().ToList();
            if (manaColumns.Count <= 2)
                return;
            // The mana column with the fewest potions goes first; its bottom potion is drunk with its belt key.
            var column = manaColumns.OrderBy(c => belt.Items.Count(i => i.Position.X % 4 == c)).First();
            if (round == 0)
                Log(_logger, $"The belt has {manaColumns.Count} columns of mana potions: drinking one empty for healing potions.");
            _input.Press(_keys.Keys.UseBelt[column]);
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(700), "TownChores.FreeBeltForHealing", cancellationToken).ConfigureAwait(false);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
