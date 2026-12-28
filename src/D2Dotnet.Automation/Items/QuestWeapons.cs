using System.Collections.Immutable;
using System.Collections.Frozen;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Items;

// Stage 69 (step 15) of the architecture's migration: the SampleBot's QuestEquipment (what was left of the quest forwarders when
// they went: RewardsQuest.Anvil, Act3's WearInHand and WearOldWeapon), moved verbatim with its wait names, its drop region
// and accept button, and TownChores.SlotRects (the worn slots on the inventory panel), which the GearWearer reads
// from here. The bot's static-free OldWeapon (stage 69: was Act3.OldWeapon) is this role's. What the bot gave it are the
// roles it forwarded to: them (the heartbeat's read), the reader, the gear rules (Bot.Items, the GearEvaluator), the room
// made (the InventoryKeeper's MakeRoomForAsync and ClearCursorAsync), the panels closed, the inventory panel and the game's
// panels' clicks (Bot.InventoryUi, Bot.Ui), the NPC's menu (Shop.ChooseOptionAsync: the ShopService's), the trail, the
// quest items and the items left (the LootCollector's); the log's lines go through ILogger in the same words.

/// <summary>A quest weapon worn for a moment and the one it replaced worn again (the clicks of the EquipmentService).</summary>
/// <remarks>
/// Default <see cref="QuestWeapons"/>. Quests wear a weapon through the <see cref="EquipmentService"/>, which puts
/// the old one back. Register one of your own before <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/ItemRoles.cs" region="IWeaponSwap"/></example>
public interface IWeaponSwap
{
    /// <summary>True while a quest's weapon (Khalim's Will, the Hellforge Hammer) is in their hand.</summary>
    bool HasQuestWeaponInHand { get; }

    /// <summary>
    /// <paramref name="item"/> from the inventory into the weapon slot; what was there goes where it was. Returns the
    /// unit id of the weapon taken off (null when none was, or <paramref name="item"/> was already worn).
    /// </summary>
    Task<UnitId?> WearInHandAsync(ItemId item, CancellationToken cancellationToken = default);

    /// <summary>
    /// <paramref name="old"/> (or, when it is not carried, the best weapon the character carries) worn again instead of
    /// <paramref name="instead"/> (or another quest's weapon in hand), which goes to the inventory, or is dropped when it
    /// has no room. Nothing happens when the character has another weapon in hand, unless <paramref name="old"/> is carried: a thing
    /// picked up into their empty hand does not stand in for their own weapon.
    /// </summary>
    /// <returns>True when a weapon of theirs is in hand; false when none could be worn (ask again later).</returns>
    Task<bool> WearOldWeaponAsync(ItemId instead = ItemId.KhalimsWill, UnitId? old = null, CancellationToken cancellationToken = default);
}

/// <summary>
/// The clicks of the quests' equipment: an item onto a reward giver's anvil (Charsi's imbue, Larzuk's sockets, Anya's
/// personalizing) and a quest weapon worn for a moment (Khalim's Will, the Hellforge Hammer).
/// </summary>
public sealed partial class QuestWeapons : IWeaponSwap, IRewardAnvil
{
    /// <summary>Where each worn slot is on the inventory panel (the rings' two aside), in the game window's pixels.</summary>
    // (TownChores.SlotRects, moved verbatim.)
    public static readonly FrozenDictionary<GearSlot, (int X, int Y, int Width, int Height)> SlotRects = new Dictionary<GearSlot, (int X, int Y, int Width, int Height)>()
    {
        [GearSlot.Head] = (482, 185, 196, 196), [GearSlot.Neck] = (718, 353, 98, 98), [GearSlot.Torso] = (482, 428, 196, 294),
        [GearSlot.Weapon] = (108, 232, 196, 392), [GearSlot.Shield] = (860, 232, 196, 392), [GearSlot.Belt] = (483, 769, 196, 98),
        [GearSlot.Feet] = (859, 672, 196, 196), [GearSlot.Gloves] = (107, 672, 196, 196),
    }.ToFrozenDictionary();

    /// <summary>The two ring slots on the inventory panel, the left one first (a ring worn at inventory x 7 is the right one).</summary>
    public static readonly ImmutableArray<(int X, int Y, int Width, int Height)> RingRects = [(344, 770, 98, 98), (718, 770, 98, 98)];

    /// <summary>Where the worn <paramref name="worn"/> sits on the inventory panel, rings included.</summary>
    public static (int X, int Y, int Width, int Height) WornRect(Item worn, GearSlot slot)
    {
        ArgumentNullException.ThrowIfNull(worn);
        return slot == GearSlot.Ring ? RingRects[worn.Position.X == 7 ? 1 : 0] : SlotRects[slot];
    }

    // The imbue panel (imbueitemspanelhd.json, a left panel): the item dropped at the middle of its region from
    // (411, 570), 335 by 444; the accept button (the cube's Transmute image) at (520, 1084).
    private static readonly (int X, int Y) DropRegion = (411 + 335 / 2, 570 + 444 / 2), AcceptButton = (520 + 60, 1084 + 40);

    private readonly HeartbeatPlayer _player;
    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly IItemEvaluator _items;
    private readonly Wolverine.IMessageBus _bus;
    private readonly ICursorClearer _cursor;
    private readonly PanelCloser _panels;
    private readonly InventoryPanel _inventory;
    private readonly GameUi _ui;
    private readonly Lazy<ShopService> _shops;
    private readonly ProofTrail _proof;
    private readonly Lazy<LootCollector> _loot;
    private readonly ILogger _logger;

    /// <summary>The quests' equipment clicks.</summary>
    /// <param name="player">Them, read afresh at a safe point (was the bot's Player).</param>
    /// <param name="reader">The game's inventory, quest log and menus.</param>
    /// <param name="clock">The one wait.</param>
    /// <param name="items">The gear rules (what slot an item takes, whether the character can wear it, its score).</param>
    /// <param name="bus">The commands' bus: room made in the inventory for what is taken off (<see cref="MakeRoom"/>).</param>
    /// <param name="cursor">An item left on the cursor put back (the InventoryKeeper's).</param>
    /// <param name="panels">The panels closed with Escape.</param>
    /// <param name="inventory">The inventory panel (opened, its cells' centres).</param>
    /// <param name="ui">The game's panels' clicks.</param>
    /// <param name="shops">The NPC's menu (the giver's anvil row).</param>
    /// <param name="proof">The trail's screenshots.</param>
    /// <param name="loot">The quest items kept and the items left lying (the LootCollector's).</param>
    /// <param name="logger">Where the lines go.</param>
    public QuestWeapons(HeartbeatPlayer player, GameReader reader, IGameClock clock, IItemEvaluator items, Wolverine.IMessageBus bus, ICursorClearer cursor,
        PanelCloser panels, InventoryPanel inventory, GameUi ui, Lazy<ShopService> shops, ProofTrail proof, Lazy<LootCollector> loot,
        ILogger<QuestWeapons>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(cursor);
        ArgumentNullException.ThrowIfNull(panels);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(shops);
        ArgumentNullException.ThrowIfNull(proof);
        ArgumentNullException.ThrowIfNull(loot);
        (_player, _reader, _clock, _items, _bus, _cursor, _panels) = (player, reader, clock, items, bus, cursor, panels);
        (_inventory, _ui, _shops, _proof, _loot) = (inventory, ui, shops, proof, loot);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    private bool Waiting(QuestId quest) => (_reader.ReadQuests().GetValueOrDefault(quest) & QuestStatus.RewardPending) != 0;

    // An item the character can wear that the giver takes onto the anvil, accepted: Charsi's imbue (a normal or superior one comes
    // back rare), Larzuk's sockets (one without sockets gets them), Anya's personalizing (a rare, set or unique one gets
    // their name). Their worn armour or weapon of the kind is taken off for it when the character carries none.
    // (The library's RewardsActivity asks it, as the IRewardAnvil, with the giver it read from the
    // same TownNpcs.RewardGivers.)
    /// <summary>
    /// An item the character can wear that fits handed to <paramref name="giver"/>'s anvil (the third row of the menu) and accepted;
    /// true when the reward is no longer waiting (or, for the imbue, a rare came back).
    /// </summary>
    public async Task<bool> AnvilAsync(QuestId quest, MonsterId giver, string what, Func<Item, bool> fits, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fits);
        var player = _player.Player();
        // (Larzuk's base may be the mercenary's polearm: the character need not have the strength for it.)
        // (Not an unidentified one: the anvil refuses it. A unique Full Helm just found stayed on the cursor over Anya's empty anvil, the reward still
        // waiting; run4104 17:21:52-17:22:01, 25 December 2026.)
        bool Imbuable(Item i) => fits(i) && _items.SlotOf(i) != GearSlot.None && !i.IsQuestItem
            && (i.IsIdentified || i.Quality is not (ItemQuality.Magic or ItemQuality.Rare or ItemQuality.Set or ItemQuality.Unique or ItemQuality.Crafted))
            && (quest == QuestId.Act5SiegeOnHarrogath || _items.CanWear(player, i));
        var inventory = _reader.ReadInventory();
        var item = inventory.Items.Where(i => i.Location == ItemLocation.Inventory && Imbuable(i)).MaxBy(i => _items.Score(i, player.Class) ?? 0);
        if (item is null && inventory.Items.Where(i => i.Location == ItemLocation.Equipped && Imbuable(i) && CanComeOff(i))
                .OrderBy(i => _items.SlotOf(i) == GearSlot.Torso ? 0 : _items.SlotOf(i) == GearSlot.Weapon ? 1 : 2).FirstOrDefault() is { } worn)
        {
            // Off into the inventory, to be imbued and worn again.
            var slot = _items.SlotOf(worn);
            int width = worn.Info?.InventoryWidth ?? 2, height = worn.Info?.InventoryHeight ?? 3;
            // (Room made first, spare potions dropped if need be: the potions bought filled the space, and the imbue was
            // given up at every restart for an hour.)
            if (InventoryPanel.FreePlace(inventory.Items, width, height) is null)
            {
                await _bus.InvokeAsync(new MakeRoom(width, height), cancellationToken).ConfigureAwait(false);
                inventory = _reader.ReadInventory();
            }

            if (InventoryPanel.FreePlace(inventory.Items, width, height) is not { } place)
            {
                Log(_logger, $"No room to take off the {worn.Class} for {what}.");
                return false;
            }

            _panels.ClosePanels();
            await _inventory.OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            // (A ring too: Anya's personalizing chose a worn rare ring, and SlotRects had no ring; run3786 15:25:01.)
            var rect = WornRect(worn, slot);
            await ClickItemAsync(() => _ui.ClickRightPanel((rect.X + rect.Width / 2, rect.Y + rect.Height / 2)), "RewardsQuest.Anvil", cancellationToken).ConfigureAwait(false);
            await ClickItemAsync(() => _ui.ClickRightPanel(_inventory.CentreOfCells(place, width, height)), "RewardsQuest.Anvil", cancellationToken).ConfigureAwait(false);
            _panels.ClosePanels();
            item = _reader.ReadInventory().Items.FirstOrDefault(i => i.Id == worn.Id && i.Location == ItemLocation.Inventory);
            Log(_logger, item is null ? $"Could not take off the {worn.Class} for {what}." : $"Took off the {worn.Quality} {worn.Class} for {what}.");
        }

        if (item is null)
        {
            Log(_logger, $"No item the character can wear for {what}.");
            return false;
        }

        // (Charsi's Imbue and Larzuk's Sockets are the third row; Anya's Personalize the fourth, below the Gamble of one who gambles: the third
        // opened that, 8 s at each reward; run4104 17:21:43-17:21:51, 25 December 2026.)
        var row = TownNpcs.All.Any(t => t.Gambler == giver) ? 3 : 2;
        if (!await _shops.Value.ChooseOptionAsync(giver, () => _reader.ReadMenus().Anvil, settle: 2, option: row, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            _proof.Proof($"no anvil for {what}");
            Log(_logger, $"Could not open {what}.");
            return false;
        }

        // (The anvil's flag is seen up; its region takes a click once drawn.)
        await _clock.DelayAsync(GameFrames.ClickTaken, "RewardsQuest.Anvil", cancellationToken).ConfigureAwait(false);
        var now = _reader.ReadInventory().Items.FirstOrDefault(i => i.Id == item.Id) ?? item;
        await ClickItemAsync(() => _ui.ClickRightPanel(_inventory.CentreOf(now)), "RewardsQuest.Anvil", cancellationToken).ConfigureAwait(false);
        await ClickItemAsync(() => _ui.ClickLeftPanel(DropRegion), "RewardsQuest.Anvil", cancellationToken).ConfigureAwait(false);
        _proof.Proof($"{what}: the {item.Class}");
        // The button: Charsi's at the panel's foot; Anya's Personalize sits higher (their panel is shorter: the click at
        // Charsi's fell below it, the boots stayed on the anvil). Charsi's first (on Anya's panel it is empty ground),
        // then the higher one while the reward still waits.
        var before = _reader.ReadInventory().Items.Select(i => i.Id).ToHashSet();
        // The giver's work is back: a new unit of the item's kind (the imbued one is a new unit at once, while the quest log
        // says the reward waits a few seconds more: the wait below ran out its 4 s at every imbue, run3675 22:49:48-52).
        // Anya and Larzuk hand the same unit back, with the name or the sockets on it: seen on the item, for the quest log says so only
        // some seconds later (the named mace called "could not be collected" after 9 s, run3884 00:11:08-00:11:26).
        bool Back() => _reader.ReadInventory().Items.Any(i => i.Class == item.Class && (!before.Contains(i.Id) || i.Id == item.Id && WorkedOn(item, i)));
        var done = false;
        foreach (var button in new[] { AcceptButton, (AcceptButton.X, 1073) })
        {
            // (What the anvil shows before and after its button, to find why Anya hands an item back with the reward still
            // waiting: their panel was gone a second after the drop, run3791 15:49:31, 21 December 2026.)
            string Seen() => $"the anvil {(_reader.ReadMenus().Anvil ? "open" : "shut")}, the {item.Class} {_reader.ReadInventory().Items.FirstOrDefault(i => i.Id == item.Id)?.Location.ToString() ?? "gone"}, the reward {(Waiting(quest) ? "waiting" : "taken")}";
            Log(_logger, $"{what}: clicking the button at {button}: {Seen()}.");
            _ui.ClickLeftPanel(button);
            // (Until the reward no longer waits or the item is back; 4 s caps a button that missed.)
            await _clock.UntilAsync(() => !Waiting(quest) || Back(), TimeSpan.FromSeconds(4), "RewardsQuest.Anvil", cancellationToken).ConfigureAwait(false);
            done = !Waiting(quest) || Back();
            Log(_logger, $"{what}: after the button: {Seen()}.");
            if (done || quest == QuestId.Act1ToolsOfTheTrade)
                break;
        }

        // (The item handed over is gone from their items once the giver has it: the imbued one comes back as a new unit.
        // 500 ms caps it, the fixed wait it was.)
        if (!done)
            await _clock.UntilAsync(() => !_reader.ReadInventory().Items.Any(i => i.Id == item.Id), TimeSpan.FromMilliseconds(500),
                "RewardsQuest.Anvil", cancellationToken).ConfigureAwait(false);
        _panels.ClosePanels();
        await _cursor.ClearCursorAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        if (quest != QuestId.Act1ToolsOfTheTrade)
        {
            Log(_logger, done ? $"{what}: the {item.Class} is done." : $"{what}: the {item.Class} handed over, the reward still waiting.");
            // (What the character took off for it is worn again: the ring and the circlet the character took off for Anya stayed in their bag,
            // run3790-3791, 21 December 2026.)
            await _bus.InvokeAsync(new WearUpgrades(), cancellationToken).ConfigureAwait(false);
            return done;
        }

        // The imbued item comes back as a new unit (a new id), rare; the quest log may still say the reward waits a while.
        var rare = _reader.ReadInventory().Items.FirstOrDefault(i => i.Class == item.Class && i.Quality == ItemQuality.Rare
            && i.Location is ItemLocation.Inventory or ItemLocation.Equipped or ItemLocation.Cursor);
        Log(_logger, rare is not null ? $"Imbued: the {item.Class} came back rare." : $"Imbued: no rare {item.Class} came back.");
        return rare is not null || !Waiting(quest);
    }

    // (Not the belt: the potions in it come out into the bag and fill the place it was to go; run4118 22:43:48, 25 December 2026.)
    private bool CanComeOff(Item worn) => _items.SlotOf(worn) != GearSlot.Belt;

    // The giver's work on the same unit: a name on it, or more sockets.
    internal static bool WorkedOn(Item before, Item now) =>
        now.IsPersonalized && !before.IsPersonalized || (now.GetStat(StatId.NumSockets) ?? 0) > (before.GetStat(StatId.NumSockets) ?? 0);

    /// <summary>
    /// The weapon worn before Khalim's Will back in its slot (the will is no use once the orb is smashed: the character went to
    /// Mephisto with it in hand); the will into the inventory, or dropped when it has no room, and left once its quest is
    /// done. True when a weapon of theirs is in hand.
    /// </summary>
    // (Stage 53 of the architecture's migration: the library's EquipmentService passes the weapon it kept as old. This role
    // kept it a second time, in OldWeapon, until the EquipmentService was the only one to ask for it back.)
    public async Task<bool> WearOldWeaponAsync(ItemId instead = ItemId.KhalimsWill, UnitId? old = null, CancellationToken cancellationToken = default)
    {
        var inventory = _reader.ReadInventory();
        if (!NeedsOwnWeapon(inventory.Items, instead, _items.SlotOf, old))
            return true;
        // (Named in the log as what it is: the will, the hammer, or the thing picked up into their empty hand.)
        var inHand = inventory.Items.FirstOrDefault(i => InHand(i) && _items.SlotOf(i) == GearSlot.Weapon)?.Class.ToString() ?? "their bare hands";
        // (Not remembered after a restart: the best weapon the character carries.)
        var player = _player.Player();
        var weapon = inventory.Items.FirstOrDefault(i => i.Id == old && i.Location == ItemLocation.Inventory)
            ?? inventory.Items.Where(i => i.Location == ItemLocation.Inventory && !i.IsQuestItem && _items.SlotOf(i) == GearSlot.Weapon
                                          && _items.CanWear(player, i))
                .MaxBy(i => _items.Score(i, player.Class) ?? 0);
        if (weapon is null)
        {
            Log(_logger, $"No weapon of theirs to wear again instead of {inHand}.");
            return false;
        }

        _panels.ClosePanels();
        await _inventory.OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        await ClickItemAsync(() => _ui.ClickRightPanel(_inventory.CentreOf(weapon)), "Act3.WearOldWeapon", cancellationToken).ConfigureAwait(false);
        var rect = SlotRects[GearSlot.Weapon];
        await ClickItemAsync(() => _ui.ClickRightPanel((rect.X + rect.Width / 2, rect.Y + rect.Height / 2)), "Act3.WearOldWeapon", cancellationToken).ConfigureAwait(false);
        if (_reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor) is { } will)
        {
            int width = will.Info?.InventoryWidth ?? 2, height = will.Info?.InventoryHeight ?? 3;
            var carried = _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();
            if (InventoryPanel.FreePlace(carried, width, height) is { } place)
            {
                await ClickItemAsync(() => _ui.ClickRightPanel(_inventory.CentreOfCells(place, width, height)), "Act3.WearOldWeapon", cancellationToken).ConfigureAwait(false);
            }
        }

        _panels.ClosePanels();
        if (_reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor) is { } held)
        {
            // (Left lying only once its quest is done: before, the will or the hammer is picked up again.)
            var spent = held.Class switch
            {
                ItemId.KhalimsWill => Met(QuestId.Act3KhalimsWill),
                ItemId.HellforgeHammer => Met(QuestId.Act4HellForge),
                _ => false,
            };
            if (spent)
                _loot.Value.QuestItems.Remove(held.Class);
            await _cursor.ClearCursorAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            if (spent)
                _loot.Value.Ignore(held.Id);
        }

        var worn = _reader.ReadInventory().Items.Any(i => i.Id == weapon.Id && i.Location == ItemLocation.Equipped);
        Log(_logger, worn ? $"Wearing their {weapon.Class} again instead of {inHand}." : $"Could not wear their {weapon.Class} again.");
        return worn;
    }

    // A click on an item (picked up, put down, worn, swapped), then until the cursor holds something else; 500 ms caps a
    // click the game did not take (the fixed 400 and 500 ms waits it was).
    private async Task ClickItemAsync(Action click, string why, CancellationToken cancellationToken)
    {
        var held = CursorItem.Held(_reader);
        click();
        await CursorItem.ChangedAsync(_clock, _reader, held, TimeSpan.FromMilliseconds(500), why, cancellationToken).ConfigureAwait(false);
    }

    private bool Met(QuestId quest) =>
        (_reader.ReadQuests().GetValueOrDefault(quest) & (QuestStatus.RewardGranted | QuestStatus.RewardPending | QuestStatus.PrimaryGoalCompleted)) != 0;

    // (The body's locations 4 and 5 are the hands; 11 and 12 the other weapon set's.)
    private static bool InHand(Item i) => i.Location == ItemLocation.Equipped && i.Position.X is 4 or 5;

    /// <summary>
    /// Whether their own weapon is to be worn again: <paramref name="instead"/> or another quest's weapon is worn, their hands
    /// hold no weapon at all, or the weapon taken off (<paramref name="old"/>) is carried, whatever is in hand.
    /// </summary>
    // (The forge takes the hammer with the stone: nothing was "worn instead", so their staff stayed in the inventory and the character
    // went on into the Chaos Sanctuary with bare hands.)
    // (And a Cloudy Sphere picked up in the Durance of Hate went into their empty hand: "another weapon in hand", so Mephisto
    // was walked to with it and their staff in the inventory.)
    public static bool NeedsOwnWeapon(IReadOnlyCollection<Item> items, ItemId instead, Func<Item, GearSlot> slotOf, UnitId? old = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(slotOf);
        var hands = items.Where(InHand).ToList();
        return items.Any(i => i.Class == instead && i.Location == ItemLocation.Equipped)
               || hands.Exists(i => i.IsQuestItem) || !hands.Exists(i => slotOf(i) == GearSlot.Weapon)
               || (old is { } taken && items.Any(i => i.Id == taken && i.Location == ItemLocation.Inventory && !i.IsQuestItem && slotOf(i) == GearSlot.Weapon));
    }

    /// <inheritdoc/>
    public bool HasQuestWeaponInHand => _reader.ReadInventory().Items.Any(i => InHand(i) && i.IsQuestItem);

    /// <summary>A quest weapon (Khalim's Will, the Hellforge Hammer) from the inventory into the weapon slot; what was there goes where it was, remembered.</summary>
    /// <exception cref="NavigationStuckException">The item is not in the inventory, or could not be worn.</exception>
    // (Stage 53: returns the weapon taken off, null when none was, for the library's EquipmentService.)
    public async Task<UnitId?> WearInHandAsync(ItemId item, CancellationToken cancellationToken = default)
    {
        var inventory = _reader.ReadInventory();
        if (inventory.Items.Any(i => i.Class == item && i.Location == ItemLocation.Equipped))
            return null;
        var will = inventory.Items.FirstOrDefault(i => i.Class == item && i.Location == ItemLocation.Inventory)
            ?? throw new NavigationStuckException($"{item} is not in the inventory.");
        _panels.ClosePanels();
        await _inventory.OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        await ClickItemAsync(() => _ui.ClickRightPanel(_inventory.CentreOf(will)), "Act3.WearInHand", cancellationToken).ConfigureAwait(false);
        var rect = SlotRects[GearSlot.Weapon];
        await ClickItemAsync(() => _ui.ClickRightPanel((rect.X + rect.Width / 2, rect.Y + rect.Height / 2)), "Act3.WearInHand", cancellationToken).ConfigureAwait(false);
        // What came off (the old weapon) back where the will was; remembered, to be worn again after the orb.
        UnitId? tookOff = null;
        if (_reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor) is { } old)
        {
            tookOff = old.Id;
            await ClickItemAsync(() => _ui.ClickRightPanel(_inventory.CentreOf(will)), "Act3.WearInHand", cancellationToken).ConfigureAwait(false);
        }

        _panels.ClosePanels();
        await _cursor.ClearCursorAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!_reader.ReadInventory().Items.Any(i => i.Class == item && i.Location == ItemLocation.Equipped))
            throw new NavigationStuckException($"Could not wear {item}.");
        Log(_logger, $"Wearing {item}.");
        return tookOff;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
