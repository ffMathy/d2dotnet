using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Survival;

// Moved verbatim at stage 69 (step 4) of the architecture's migration: the SampleBot's InventoryPanel.RefillBeltAsync
// (TownChores.cs) and Bot.Survival's RefillBeltWhenQuietAsync with its _lastRefill. What they asked of the bot is given
// to it: the reader, the input and the key bindings (the belt's keys), the clock, the inventory panel, the panels' clicks
// (a town visit passes its own), the belt's layout (the restock plan: Shop.BeltLayout and Shop.Surplus were its
// forwarders), them (the bot's Player), the monsters near them and the failure picture. Its lines go through ILogger in the
// same words; the times read the clock's (the system's in the bot, as DateTime.UtcNow was).

/// <summary>Potions moved from the inventory into the belt: in town, and on the way when no monster is near.</summary>
public sealed partial class BeltRefiller : IBeltRefill
{
    private readonly GameReader _reader;
    private readonly IGameInput _input;
    private readonly Func<KeyBindings> _keys;
    private readonly IGameClock _clock;
    private readonly InventoryPanel _panel;
    private readonly GameUi _ui;
    private readonly IRestockPlan _plan;
    private readonly Func<MainPlayer> _player;
    private readonly MonsterQueries _monsters;
    private readonly Action<string> _failure;
    private readonly ILogger _logger;
    private DateTimeOffset _lastRefill = DateTimeOffset.MinValue;

    /// <summary>A belt refiller clicking through <paramref name="ui"/> on the way.</summary>
    /// <param name="reader">Reads the belt and the inventory.</param>
    /// <param name="input">The belt's key presses (a column drunk to free it).</param>
    /// <param name="keys">The game's key bindings (the belt's keys).</param>
    /// <param name="clock">The waits and the time since the last refill.</param>
    /// <param name="panel">The inventory panel, opened for the shift clicks.</param>
    /// <param name="ui">The panels' clicks on the way (in town the chores give their own).</param>
    /// <param name="plan">The belt's layout and the columns beyond it.</param>
    /// <param name="player">Them, read anew.</param>
    /// <param name="monsters">The monsters near them (none within 12 or 25 for a refill on the way).</param>
    /// <param name="failure">Logs a failure with a picture (a potion that would not go into the belt).</param>
    /// <param name="logger">Where its lines go.</param>
    public BeltRefiller(GameReader reader, IGameInput input, Func<KeyBindings> keys, IGameClock clock, InventoryPanel panel, GameUi ui,
        IRestockPlan plan, Func<MainPlayer> player, MonsterQueries monsters, Action<string> failure, ILogger<BeltRefiller>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(panel);
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(failure);
        (_reader, _input, _keys, _clock, _panel, _ui, _plan, _player, _monsters, _failure) = (reader, input, keys, clock, panel, ui, plan, player, monsters, failure);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>What the monsters near are to them (null: any near keeps the inventory shut).</summary>
    public IThreatAssessment? Threats { get; init; }

    /// <summary>Closes the shop left open (null: none is ever open here).</summary>
    public Func<CancellationToken, Task>? CloseShop { get; init; }

    /// <summary>
    /// Shuts a shop still open: the game takes no belt key with one open, and a shift click moves nothing into the belt.
    /// </summary>
    // (Osmund, in Charsi's shop after the sale and in Akara's after the purchase: ten belt keys and a shift click for nothing, 9.5 s in
    // one visit, and the belt's mana column stayed healing's; run3901 08:30:06-08:30:29, 23 December 2026.)
    internal async Task ShutTheShopAsync(CancellationToken cancellationToken)
    {
        if (CloseShop is { } close && _reader.ReadMenus().NpcShop)
            await close(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Moves potions from the inventory to the belt when the belt has room and no monster is near (every 8 s at most).
    /// </summary>
    /// <param name="cancellationToken">Stops the waits.</param>
    // (The bot's comment said "every 20 s at most"; the code has said 8 s since.)
    public async Task RefillBeltWhenQuietAsync(CancellationToken cancellationToken = default)
    {
        if (Now() - _lastRefill < TimeSpan.FromSeconds(8))
            return;
        _lastRefill = Now();
        var inventory = _reader.ReadInventory();
        // The same for a rejuvenation, a full belt or not: what heals at once is of no use in the bag. (Three picked up in the Crystalline
        // Passage lay there for over two minutes, none in the belt, and the character left a fight in the Glacial Trail at 57 %, "the best the character can
        // drink heals 23 a second"; run4089 12:41:21-12:43:48, 25 December 2026.)
        var noRejuvenation = RejuvenationWaits(inventory);
        if (inventory.Belt.Items.Count >= inventory.Belt.Rows * 4 && !noRejuvenation
            || !inventory.Items.Any(i => i.Location == ItemLocation.Inventory && (i.IsPotion || i.IsAntidotePotion || i.IsThawingPotion)))
            return;
        // One healing potion or none left in the belt (and some in the inventory): with nothing within 12, not 25. (Rejuvenations
        // not counted: kept for them, they feed neither their small hurts nor their mercenary. Run 2791, the Chaos Sanctuary: 1 healing
        // and 3 rejuvenations in the belt, 4 spares in the bag, and the mercenary died at 17% with nothing given them.)
        var noHealing = inventory.Belt.Items.Count(i => i.IsHealingPotion) <= 1
            && inventory.Items.Any(i => i.Location == ItemLocation.Inventory && i.IsHealingPotion);
        // No mana potion left in the belt and spares in the bag, as urgent as healing: only a build that lives on mana carries
        // spare mana (ProfileRestockPlan), and it cannot fight without. (Run3816, 19:46:09-19:47:34, 21 December 2026: Kessra,
        // a Trap Assassin, their one mana column empty, at 1 to 3 mana for 85 s among Burning Dead in Tal Rasha's Tomb, "no shot"
        // again and again, their spare mana potions in the bag, moved at last at 19:48:14 once all was quiet.)
        noHealing |= !inventory.Belt.Items.Any(i => i.IsManaPotion)
            && inventory.Items.Any(i => i.Location == ItemLocation.Inventory && i.IsManaPotion);
        noHealing |= noRejuvenation;
        // (A potion at a time cost 1.5 s standing with the inventory open, every 8 s: a row's worth of room at once.)
        if (!noHealing && inventory.Belt.Rows * 4 - inventory.Belt.Items.Count < 4)
            return;
        if (Threats.Disturbed(_monsters, _player(), noHealing ? 12 : 25))
            return;
        await RefillBeltAsync(_ui, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Whether a rejuvenation lies in the bag while the belt holds none.</summary>
    /// <param name="inventory">The belt and the bag.</param>
    internal static bool RejuvenationWaits(Inventory inventory) => !inventory.Belt.Items.Any(i => i.IsRejuvenationPotion)
        && inventory.Items.Any(i => i.Location == ItemLocation.Inventory && i.IsRejuvenationPotion);

    /// <summary>
    /// The belt's columns drunk empty for the potions waiting: those of <paramref name="surplus"/> and of a kind the layout does
    /// not plan. Rejuvenations only for healing or mana that has no column at all and gets none otherwise, never for an antidote or a thawing potion.
    /// </summary>
    /// <param name="belt">The potions in the belt.</param>
    /// <param name="layout">The kinds planned for the four columns.</param>
    /// <param name="surplus">The columns of a kind beyond its share.</param>
    /// <param name="waiting">The potions in the bag.</param>
    // (A rejuvenation drunk at full life in Tal Rasha's Tomb, for a thawing potion to have its column: run4019 19:31:00, 24 December 2026.)
    internal static IReadOnlySet<int> ToClear(IReadOnlyList<Item> belt, IReadOnlyList<PotionType> layout, IReadOnlySet<int> surplus, IReadOnlyList<Item> waiting)
    {
        var vital = (waiting.Any(i => i.IsHealingPotion) && !belt.Any(i => i.IsHealingPotion) ? 1 : 0) + (waiting.Any(i => i.IsManaPotion) && !belt.Any(i => i.IsManaPotion) ? 1 : 0);
        var columns = belt.GroupBy(i => i.Position.X % 4).ToList();
        var cleared = columns.Where(g => surplus.Contains(g.Key) || !layout.Any(type => g.All(i => InventoryRoom.FitsColumn(i, type)))).ToList();
        // (Those of other kinds first, and the empty ones, have room for what is vital: BeltNeeds.ColumnToFree.)
        var others = cleared.Where(g => !g.Any(i => i.IsRejuvenationPotion)).ToList();
        return (vital > 4 - columns.Count + others.Count ? cleared : others).Select(g => g.Key).ToHashSet();
    }

    /// <summary>
    /// Moves potions from the inventory into the belt's free slots (a shift click on each): healing potions first, a
    /// third of the room for mana potions. Returns how many moved.
    /// </summary>
    /// <param name="ui">The panels' clicks (the town chores' own, each with the calibration it loaded).</param>
    /// <param name="most">The most moved.</param>
    /// <param name="cancellationToken">Stops the waits.</param>
    /// <returns>How many potions moved.</returns>
    internal async Task<int> RefillBeltAsync(GameUi ui, int most = int.MaxValue, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ui);
        var inventory = _reader.ReadInventory();
        var room = inventory.Belt.Rows * 4 - inventory.Belt.Items.Count;
        var potions = inventory.Items.Where(i => i.Location == ItemLocation.Inventory && (i.IsPotion || i.IsAntidotePotion || i.IsThawingPotion)).ToList();
        if (potions.Count == 0)
            return 0;

        // Each kind up to its columns in the layout (Shop.BeltLayout), in the layout's order: a kind with more than its
        // columns would take an empty column that another kind is planned for (a belt all healing and mana left the
        // antidotes for Radament in the inventory).
        var layout = _plan.BeltLayout();

        // A column held by a potion the layout has no column for (a thawing potion left from Act 5's way, an antidote
        // after Radament) while a planned kind waits with no column free: drunk, so its column opens (a thawing potion
        // in the fourth column kept their healing potions in the inventory, the belt's one healing column full, and the character
        // died in the River of Flame with two full rejuvenations in their pack).
        var columnsFree = Enumerable.Range(0, 4).Count(c => inventory.Belt.Items.All(i => i.Position.X % 4 != c));
        var waiting = layout.Distinct().Any(type => potions.Any(p => InventoryRoom.FitsColumn(p, type))
            && !Enumerable.Range(0, 4).Any(c => inventory.Belt.Items.Where(i => i.Position.X % 4 == c).ToList() is var column
                                              && column.Count > 0 && column.Count < inventory.Belt.Rows && InventoryRoom.FitsColumn(column[0], type)));
        // (With columns empty too, when the planned kinds lack more columns than are empty: BeltNeeds.ColumnsLacking.)
        if (waiting && BeltNeeds.ColumnsLacking(inventory.Belt, layout) > columnsFree)
        {
            // (Also a column of a kind beyond its columns in the layout, the one with the fewest: the two mana columns
            // held healing potions picked up, and their mana potions stayed in the inventory, none bought, the inventory
            // counted; the character fought Diablo's seals at 0 to 10% mana.)
            var surplus = layout.Distinct().Select(type => _plan.Surplus(inventory.Belt, type)).OfType<Item>().Select(i => i.Position.X % 4).ToHashSet();
            var cleared = ToClear(inventory.Belt.Items, layout, surplus, potions);
            if (cleared.Count > 0)
                await ShutTheShopAsync(cancellationToken).ConfigureAwait(false);
            if (cleared.Any(surplus.Contains))
                Log(_logger, $"Belt columns {string.Join(", ", cleared.Where(surplus.Contains).Select(c => c + 1))} hold a kind beyond the layout's ({string.Join(", ", layout)}): drunk, for the potions waiting.");
            foreach (var column in inventory.Belt.Items.GroupBy(i => i.Position.X % 4)
                         .Where(g => cleared.Contains(g.Key)))
            {
                Log(_logger, $"Drinking the {column.First().Class} in belt column {column.Key + 1} (more of its kind than the layout plans, or none planned): room for the potions waiting.");
                foreach (var _ in column)
                {
                    // Until the potion has left the belt, at most 400 ms (a fixed 400 ms after each, 1.2 s idle in town for three).
                    var held = _reader.ReadInventory().Belt.Items.Count;
                    _input.Press(_keys().UseBelt[column.Key]);
                    await _clock.UntilAsync(() => _reader.ReadInventory().Belt.Items.Count < held, TimeSpan.FromMilliseconds(400), "InventoryPanel.RefillBelt",
                        cancellationToken).ConfigureAwait(false);
                }
            }

            inventory = _reader.ReadInventory();
            room = inventory.Belt.Rows * 4 - inventory.Belt.Items.Count;
        }

        // (Asked only now: a full belt returned before a column was cleared for a kind with none, and the rejuvenation just made in the cube
        // stayed in the bag while Duriel, at 26 %, took the character from 56 to 27 % in a second and a half; run3913 12:01:43, 23 December 2026.)
        if (room <= 0)
            return 0;

        var kinds = new List<IReadOnlyList<Item>>();
        var places = Places(inventory.Belt, layout);
        foreach (var type in layout.Distinct())
        {
            var wanted = Math.Min(places[type], inventory.Belt.Rows * layout.Count(t => t == type) - inventory.Belt.Items.Count(i => InventoryRoom.FitsColumn(i, type)));
            kinds.Add([.. potions.Where(p => InventoryRoom.FitsColumn(p, type) && !kinds.Any(k => k.Contains(p))).Take(Math.Max(0, wanted))]);
        }

        var order = InOrder(kinds, room, most);
        if (order.Count == 0)
            return 0;
        await ShutTheShopAsync(cancellationToken).ConfigureAwait(false);
        await _panel.OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        var moved = 0;
        foreach (var potion in order)
        {
            var belt = _reader.ReadInventory().Belt;
            var before = belt.Items.Count;
            ui.ClickRightPanel(_panel.CentreOf(potion), shift: true);
            // Moved once the potion is in the belt: by its own id, not the belt's count, as a potion drunk from the belt meanwhile
            // (theirs, or one given to the mercenary, by the survival watch) leaves the count as it was. (Run3812, 17:56:11 and
            // 18:03:32, 21 December 2026: "Could not move" logged twice, each time beside such a drink, the potion in the belt.)
            // Gone from their bag and their cursor alike is moved too: it reached the belt and was drunk there at once. (Run3815,
            // 19:43:23, 21 December 2026: "Could not move LightManaPotion", their mana at 2%, the potion in neither the bag, the
            // cursor nor the belt.)
            bool InBelt() => _reader.ReadInventory().Belt.Items.Any(i => i.Id == potion.Id);
            bool Gone() => !_reader.ReadInventory().Items.Any(i => i.Id == potion.Id && i.Location is ItemLocation.Inventory or ItemLocation.Cursor);
            await _clock.UntilAsync(() => InBelt() || _reader.ReadInventory().Belt.Items.Count > before || Gone(), TimeSpan.FromSeconds(1), "InventoryPanel.RefillBelt", cancellationToken)
                .ConfigureAwait(false);
            if (!InBelt() && _reader.ReadInventory().Belt.Items.Count <= before && !Gone())
            {
                var now = _reader.ReadInventory();
                var cursor = now.Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor);
                _failure($"Could not move {potion.Class} at {potion.Position} into the belt (belt: "
                         + string.Join(", ", now.Belt.Items.OrderBy(i => i.Position.X).Select(i => $"{i.Class} at {i.Position}"))
                         + $"; layout {string.Join(", ", layout)}; on the cursor: {cursor?.Class.ToString() ?? "nothing"}"
                         + $"; still in the inventory: {now.Items.Any(i => i.Id == potion.Id && i.Location == ItemLocation.Inventory)}).");
                break;
            }

            moved++;
        }

        await _panel.CloseAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        if (moved > 0)
            Log(_logger, $"Moved {moved} potions from the inventory to the belt.");
        return moved;
    }

    // How many potions of each kind the belt can take: what is free in its own columns, and the empty columns, each to the first kind of the
    // layout that is short of one. (With an antidote in the third column, a fifth mana potion was clicked for the second mana column planned:
    // a second with the inventory open for nothing, three Burning Dead Mages shooting; run3983 08:39:22, 24 December 2026.)
    internal static IReadOnlyDictionary<PotionType, int> Places(Belt belt, IReadOnlyList<PotionType> layout)
    {
        var columns = Enumerable.Range(0, 4).Select(c => belt.Items.Where(i => i.Position.X % 4 == c).ToList()).ToList();
        var empty = columns.Count(c => c.Count == 0);
        var places = new Dictionary<PotionType, int>();
        foreach (var kind in layout.GroupBy(t => t))
        {
            var own = columns.Where(c => c.Count > 0 && InventoryRoom.FitsColumn(c[0], kind.Key)).ToList();
            var taken = Math.Clamp(kind.Count() - own.Count, 0, empty);
            empty -= taken;
            places[kind.Key] = own.Sum(c => belt.Rows - c.Count) + taken * belt.Rows;
        }

        return places;
    }

    // Kind by kind while all may go; one of each in turn where only a few may (else the first kind took them all, and the one
    // that had run out stayed in the bag), a rejuvenation first: it is what saves them, and the layout names it last.
    internal static IReadOnlyList<Item> InOrder(IReadOnlyList<IReadOnlyList<Item>> kinds, int room, int most)
    {
        List<Item> all = [.. kinds.SelectMany(k => k).Take(room)];
        return all.Count <= most ? all
            : [.. kinds.SelectMany(k => k.Select((item, turn) => (item, turn))).OrderBy(p => p.turn)
                .ThenBy(p => p.item.IsPotionOf(PotionType.Rejuvenation) ? 0 : 1).Select(p => p.item).Take(most)];
    }

    private DateTimeOffset Now() => _clock.Time.GetUtcNow();

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
