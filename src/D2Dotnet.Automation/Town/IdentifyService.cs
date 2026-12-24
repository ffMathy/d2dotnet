using System.Collections.Frozen;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Town;

// Stage 38 of the architecture's migration: the SampleBot's TownChores.Identify (Deckard Cain, else the tome or a scroll) with the
// town's Cain (CainOf, CainIn), moved verbatim with its comments. Cain's menu is the NpcDialog's (through the ShopService);
// the clicks on the tome and the item go through the visit's GameUi.

/// <summary>Identifying what the character carries: at Deckard Cain for nothing, else with the Tome or a Scroll of Identify.</summary>
public sealed partial class IdentifyService
{
    // Deckard Cain, one in each act's town once they are freed.
    private static readonly FrozenSet<MonsterId> Cains = new HashSet<MonsterId>([.. TownNpcs.DeckardCains]).ToFrozenSet();

    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly INpcMenu _shops;
    private readonly InventoryPanel _inventory;
    private readonly TownServiceRoles _roles;
    private readonly ILogger _logger;

    /// <summary>Identifying through Cain's menu, else the tome.</summary>
    /// <param name="reader">The inventory, the monsters (Cain), the quests (Cain freed).</param>
    /// <param name="clock">The waits.</param>
    /// <param name="shops">Cain's menu.</param>
    /// <param name="inventory">The inventory panel.</param>
    /// <param name="roles">The roles that were the SampleBot's (them, the town, what the character carries, the cursor, the panels, the clicks, the pictures).</param>
    /// <param name="logger">The log lines.</param>
    public IdentifyService(GameReader reader, IGameClock clock, INpcMenu shops, InventoryPanel inventory, TownServiceRoles roles,
        ILogger<IdentifyService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(shops);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(roles);
        (_reader, _clock, _shops, _inventory, _roles) = (reader, clock, shops, inventory, roles);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The carried items to identify: magic, rare, set and unique ones not identified yet.</summary>
    public static List<Item> Unknown(IEnumerable<Item> carried) =>
        carried.Where(i => !i.IsIdentified && i.Quality is ItemQuality.Magic or ItemQuality.Rare or ItemQuality.Set or ItemQuality.Unique or ItemQuality.Crafted).ToList();

    /// <summary>A forwarder to TownNpcs: the town's Cain, but none in the Rogue Encampment until they are freed.</summary>
    public static MonsterId? CainIn(AreaId town, bool cainFreed) =>
        town == AreaId.RogueEncampment && !cainFreed ? null : TownNpcs.Of(town)?.Cain;

    // The town's Cain: in every act's town, in the Rogue Encampment once they are freed from Tristram.
    private MonsterId? CainOf() =>
        CainIn(_roles.Town, _roles.Town == AreaId.RogueEncampment && _reader.ReadQuests().GetValueOrDefault(QuestId.Act1TheSearchForCain).IsCompleted());

    /// <summary>The most items read with the tome where Cain is not beside them: half a second each, theirs walk and menu five and more.</summary>
    public const int MostByTome = 6;

    /// <summary>
    /// Whether the tome does it rather than Cain: it has a scroll for each of the <paramref name="unknown"/> items, they are
    /// <see cref="MostByTome"/> at most, and they are not a few steps away (<paramref name="toCain"/>, null when out of sight).
    /// </summary>
    public static bool ByTome(int unknown, int scrolls, double? toCain) => unknown <= Math.Min(scrolls, MostByTome) && toCain is not <= 8;

    /// <summary>True when something identifies: a Tome with a scroll in it, a loose scroll, or Deckard Cain in the town.</summary>
    internal bool CanIdentify() =>
        CainOf() is not null || Carried().Any(i => i.Class == ItemId.ScrollOfIdentify || i.Class == ItemId.TomeOfIdentify && (i.GetStat(StatId.Quantity) ?? 0) > 0);

    /// <summary>
    /// The one of the carried items to sell unread, when nothing identifies and the gold does not buy a tome: a magic one, the cheapest
    /// of base, whose price pays for the tome that reads the others. Null: none is.
    /// </summary>
    /// <param name="carried">What the character carries.</param>
    /// <param name="canIdentify">Whether something identifies (<see cref="CanIdentify"/>).</param>
    /// <param name="gold">Their gold, carried and stashed.</param>
    /// <param name="tome">What a Tome of Identify costs.</param>
    // (Osmund, a Necromancer of level 4 with 9 gold, carried two magic armours out of town again and again, no tome nor scroll to
    // read them with nor the gold for either, no potion bought: run3893 07:36:58, 23 December 2026.)
    internal static Item? SoldUnread(IEnumerable<Item> carried, bool canIdentify, int gold, Func<int> tome) =>
        !canIdentify && carried.Where(i => !i.IsIdentified && i.Quality is ItemQuality.Magic).MinBy(i => i.Info?.Cost ?? 0) is { } unread && gold < tome() ? unread : null;

    /// <summary>Identifies the carried magic items: with the Tome of Identify (right click on it, left click on the item), or at Deckard Cain.</summary>
    internal async Task IdentifyAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ui);
        var unknown = Unknown(Carried());
        if (unknown.Count == 0)
            return;

        // Deckard Cain in town identifies everything at once, for nothing: their menu's second row (Talk, Identify Items).
        // The tome when they are not there (Act 1 before they are freed), and for a few items with them some way off (every visit
        // walked to them for one or two: ByTome).
        // (Out of sight too: the dialog walks to where the town's map places them, as for the vendors.)
        var inSight = _reader.ReadMonsters().FirstOrDefault(m => Cains.Contains(m.Class));
        var scrolls = Carried().Where(i => i.Class == ItemId.TomeOfIdentify).Sum(i => i.GetStat(StatId.Quantity) ?? 0);
        var cain = inSight?.Class ?? CainOf();
        if (ByTome(unknown.Count, scrolls, inSight is null ? null : _roles.Player.Player().Position.DistanceTo(inSight.Position)))
        {
            if (await WithTheTomeAsync(ui, unknown, cancellationToken).ConfigureAwait(false) || cain is null)
                return;
            // (What the tome did not read is theirs after all.)
            await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            await AtCainAsync(cain.Value, Unknown(Carried()), cancellationToken).ConfigureAwait(false);
            return;
        }

        if (cain is { } them)
        {
            if (await AtCainAsync(them, unknown, cancellationToken).ConfigureAwait(false))
                return;
            _roles.Proof.Failure("Deckard Cain did not identify the items: the tome instead.");
        }

        await WithTheTomeAsync(ui, Unknown(Carried()), cancellationToken).ConfigureAwait(false);
    }

    // What it turned out to give. (A Magic Short Staff was sold for 5,000, the most a shop pays, and nothing told whether it had
    // given the Fire Bolt a new Sorceress lives by: run3980 06:57:29, 24 December 2026.)
    private string Now(Item item) => Carried().FirstOrDefault(i => i.Id == item.Id) is { } known ? StatWords.Bonuses(known) : "gone";

    // At Deckard Cain, all at once; true when every one is known.
    private async Task<bool> AtCainAsync(MonsterId cain, List<Item> unknown, CancellationToken cancellationToken)
    {
        bool AllKnown() => Carried().All(i => !unknown.Any(u => u.Id == i.Id) || i.IsIdentified);
        await _shops.ChooseOptionByKeysAsync(cain, AllKnown, settle: 2, option: 1, cancellationToken: cancellationToken).ConfigureAwait(false);
        await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        if (AllKnown())
            Log(_logger, $"Identified {unknown.Count} items at Deckard Cain: {string.Join(", ", unknown.Select(i => $"{i.Quality} {i.Class} ({Now(i)})"))}.");
        return AllKnown();
    }

    // With the tome, else a scroll, one by one; false when one could not be.
    private async Task<bool> WithTheTomeAsync(GameUi ui, List<Item> unknown, CancellationToken cancellationToken)
    {
        await _inventory.OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        foreach (var item in unknown)
        {
            // The tome, else a scroll.
            // (An empty tome identifies nothing: a loose scroll then, else nothing.)
            var tome = Carried().FirstOrDefault(i => i.Class == ItemId.TomeOfIdentify && (i.GetStat(StatId.Quantity) ?? 0) > 0)
                       ?? Carried().FirstOrDefault(i => i.Class == ItemId.ScrollOfIdentify);
            if (tome is null)
            {
                Log(_logger, "Nothing to identify with (no Tome or Scroll of Identify).");
                return false;
            }

            // The tome's right click is not always taken right after an item was identified (three times in three runs it
            // was the second item, the tome's count the same and the item picked up by the click meant for it: runs 3673,
            // 3675, 3677, 19 December 2026); the game has no flag for its identify cursor to wait on. So a click that
            // picked the item up puts it back and the tome is taken again, once.
            var identified = false;
            for (var attempt = 1; attempt <= 2 && !identified; attempt++)
            {
                ui.ClickRightPanel(_inventory.CentreOf(tome), right: true);
                // (The identify cursor is in no flag the reader has: the frames a click takes.)
                await _clock.DelayAsync(GameFrames.ClickTaken, "TownChores.Identify", cancellationToken: cancellationToken).ConfigureAwait(false);
                ui.ClickRightPanel(_inventory.CentreOf(item));
                // (Until it is known, or picked up instead: no use waiting the 2 s out once it is on the cursor.)
                await WaitAsync(() => Carried().FirstOrDefault(i => i.Id == item.Id) is { IsIdentified: true } || OnCursor()?.Id == item.Id, 2, cancellationToken).ConfigureAwait(false);
                identified = Carried().FirstOrDefault(i => i.Id == item.Id) is { IsIdentified: true };
                if (!identified && OnCursor()?.Id == item.Id)
                {
                    ui.ClickRightPanel(_inventory.CentreOf(item));
                    await WaitAsync(() => OnCursor() is null, 2, cancellationToken).ConfigureAwait(false);
                }

                if (identified)
                    Log(_logger, $"Identified {item.Quality} {item.Class}{(attempt > 1 ? ", the tome taken again: its first click picked the item up" : "")}: {Now(item)}.");
            }

            if (identified)
                continue;

            var tomeNow = Carried().FirstOrDefault(i => i.Id == tome.Id)?.GetStat(StatId.Quantity);
            _roles.Proof.Failure($"Could not identify {item.Class}: {(OnCursor() is { } held ? $"the {held.Class} on the cursor" : "nothing on the cursor")}, "
                + $"the {tome.Class} at {tome.GetStat(StatId.Quantity)} before and {tomeNow?.ToString() ?? "gone"} now.");
            return false;
        }

        return true;
    }

    private List<Item> Carried() => _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();

    private Item? OnCursor() => _reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor);

    private Task<bool> WaitAsync(Func<bool> condition, double seconds, CancellationToken cancellationToken) => TownWaits.WaitAsync(_clock, condition, seconds, "TownChores.Wait", cancellationToken);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
