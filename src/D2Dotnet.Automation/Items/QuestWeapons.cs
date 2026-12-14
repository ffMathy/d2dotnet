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

// Stage 69 (step 15) of docs/architecture.md: the SampleBot's QuestEquipment (what was left of the quest forwarders when
// they went: RewardsQuest.Anvil, Act3's WearInHand and WearOldWeapon), moved verbatim with its wait names, its drop region
// and accept button, and TownChores.SlotRects (the worn slots on the inventory panel), which the GearWearer reads
// from here. The bot's static-free OldWeapon (stage 69: was Act3.OldWeapon) is this role's. What the bot gave it are the
// roles it forwarded to: her (the heartbeat's read), the reader, the gear rules (Bot.Items, the GearEvaluator), the room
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
    /// <summary>
    /// <paramref name="item"/> from the inventory into the weapon slot; what was there goes where it was. Returns the
    /// unit id of the weapon taken off (null when none was, or <paramref name="item"/> was already worn).
    /// </summary>
    Task<UnitId?> WearInHandAsync(ItemId item, CancellationToken cancellationToken = default);

    /// <summary>
    /// <paramref name="old"/> (or, when it is not carried, the best weapon she carries) worn again instead of
    /// <paramref name="instead"/>, which goes to the inventory, or is dropped and left when it has no room. Nothing
    /// happens when she has another weapon in hand.
    /// </summary>
    Task WearOldWeaponAsync(ItemId instead = ItemId.KhalimsWill, UnitId? old = null, CancellationToken cancellationToken = default);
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

    // The imbue panel (imbueitemspanelhd.json, a left panel): the item dropped at the middle of its region from
    // (411, 570), 335 by 444; the accept button (the cube's Transmute image) at (520, 1084).
    private static readonly (int X, int Y) DropRegion = (411 + 335 / 2, 570 + 444 / 2), AcceptButton = (520 + 60, 1084 + 40);

    private readonly HeartbeatPlayer _player;
    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly IItemEvaluator _items;
    private readonly IRoomMaker _room;
    private readonly ICursorClearer _cursor;
    private readonly PanelCloser _panels;
    private readonly InventoryPanel _inventory;
    private readonly GameUi _ui;
    private readonly Lazy<ShopService> _shops;
    private readonly ProofTrail _proof;
    private readonly Lazy<LootCollector> _loot;
    private readonly ILogger _logger;

    /// <summary>The quests' equipment clicks.</summary>
    /// <param name="player">Her, read afresh at a safe point (was the bot's Player).</param>
    /// <param name="reader">The game's inventory, quest log and menus.</param>
    /// <param name="clock">The one wait.</param>
    /// <param name="items">The gear rules (what slot an item takes, whether she can wear it, its score).</param>
    /// <param name="room">Room made in the inventory for what is taken off (the InventoryKeeper's).</param>
    /// <param name="cursor">An item left on the cursor put back (the InventoryKeeper's).</param>
    /// <param name="panels">The panels closed with Escape.</param>
    /// <param name="inventory">The inventory panel (opened, its cells' centres).</param>
    /// <param name="ui">The game's panels' clicks.</param>
    /// <param name="shops">The NPC's menu (the giver's anvil row).</param>
    /// <param name="proof">The trail's screenshots.</param>
    /// <param name="loot">The quest items kept and the items left lying (the LootCollector's).</param>
    /// <param name="logger">Where the lines go.</param>
    public QuestWeapons(HeartbeatPlayer player, GameReader reader, IGameClock clock, IItemEvaluator items, IRoomMaker room, ICursorClearer cursor,
        PanelCloser panels, InventoryPanel inventory, GameUi ui, Lazy<ShopService> shops, ProofTrail proof, Lazy<LootCollector> loot,
        ILogger<QuestWeapons>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(cursor);
        ArgumentNullException.ThrowIfNull(panels);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(shops);
        ArgumentNullException.ThrowIfNull(proof);
        ArgumentNullException.ThrowIfNull(loot);
        (_player, _reader, _clock, _items, _room, _cursor, _panels) = (player, reader, clock, items, room, cursor, panels);
        (_inventory, _ui, _shops, _proof, _loot) = (inventory, ui, shops, proof, loot);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The weapon Khalim's Will replaced, worn again once the orb is smashed (stage 69: was the bot's, before it the static Act3.OldWeapon).</summary>
    public UnitId? OldWeapon { get; set; }

    private bool Waiting(QuestId quest) => (_reader.ReadQuests().GetValueOrDefault(quest) & QuestStatus.RewardPending) != 0;

    // An item she can wear that the giver takes onto the anvil, accepted: Charsi's imbue (a normal or superior one comes
    // back rare), Larzuk's sockets (one without sockets gets them), Anya's personalizing (a rare, set or unique one gets
    // her name). Her worn armour or weapon of the kind is taken off for it when she carries none.
    // (The library's RewardsActivity asks it, as the IRewardAnvil, with the giver it read from the
    // same TownNpcs.RewardGivers.)
    /// <summary>
    /// An item she can wear that fits handed to <paramref name="giver"/>'s anvil (the third row of the menu) and accepted;
    /// true when the reward is no longer waiting (or, for the imbue, a rare came back).
    /// </summary>
    public async Task<bool> AnvilAsync(QuestId quest, MonsterId giver, string what, Func<Item, bool> fits, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fits);
        var player = _player.Player();
        // (Larzuk's base may be the mercenary's polearm: she need not have the strength for it.)
        bool Imbuable(Item i) => fits(i) && _items.SlotOf(i) != GearSlot.None && !i.IsQuestItem
            && (quest == QuestId.Act5SiegeOnHarrogath || _items.CanWear(player, i));
        var inventory = _reader.ReadInventory();
        var item = inventory.Items.Where(i => i.Location == ItemLocation.Inventory && Imbuable(i)).MaxBy(i => _items.Score(i, player.Class) ?? 0);
        if (item is null && inventory.Items.Where(i => i.Location == ItemLocation.Equipped && Imbuable(i))
                .OrderBy(i => _items.SlotOf(i) == GearSlot.Torso ? 0 : _items.SlotOf(i) == GearSlot.Weapon ? 1 : 2).FirstOrDefault() is { } worn)
        {
            // Off into the inventory, to be imbued and worn again.
            var slot = _items.SlotOf(worn);
            int width = worn.Info?.InventoryWidth ?? 2, height = worn.Info?.InventoryHeight ?? 3;
            // (Room made first, spare potions dropped if need be: the potions bought filled the space, and the imbue was
            // given up at every restart for an hour.)
            if (InventoryPanel.FreePlace(inventory.Items, width, height) is null)
            {
                await _room.MakeRoomForAsync(width, height, cancellationToken: cancellationToken).ConfigureAwait(false);
                inventory = _reader.ReadInventory();
            }

            if (InventoryPanel.FreePlace(inventory.Items, width, height) is not { } place)
            {
                Log(_logger, $"No room to take off the {worn.Class} for {what}.");
                return false;
            }

            _panels.ClosePanels();
            await _inventory.OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            var rect = SlotRects[slot];
            _ui.ClickRightPanel((rect.X + rect.Width / 2, rect.Y + rect.Height / 2));
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(500), "RewardsQuest.Anvil", cancellationToken).ConfigureAwait(false);
            _ui.ClickRightPanel(_inventory.CentreOfCells(place, width, height));
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(500), "RewardsQuest.Anvil", cancellationToken).ConfigureAwait(false);
            _panels.ClosePanels();
            item = _reader.ReadInventory().Items.FirstOrDefault(i => i.Id == worn.Id && i.Location == ItemLocation.Inventory);
            Log(_logger, item is null ? $"Could not take off the {worn.Class} for {what}." : $"Took off the {worn.Quality} {worn.Class} for {what}.");
        }

        if (item is null)
        {
            Log(_logger, $"No item she can wear for {what}.");
            return false;
        }

        // (Each giver's third row: Charsi's Imbue, Larzuk's Sockets, Anya's Personalize.)
        if (!await _shops.Value.ChooseOptionAsync(giver, () => _reader.ReadMenus().Anvil, settle: 2, option: 2, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            _proof.Proof($"no anvil for {what}");
            Log(_logger, $"Could not open {what}.");
            return false;
        }

        await _clock.DelayAsync(TimeSpan.FromMilliseconds(400), "RewardsQuest.Anvil", cancellationToken).ConfigureAwait(false);
        var now = _reader.ReadInventory().Items.FirstOrDefault(i => i.Id == item.Id) ?? item;
        _ui.ClickRightPanel(_inventory.CentreOf(now));
        await _clock.DelayAsync(TimeSpan.FromMilliseconds(400), "RewardsQuest.Anvil", cancellationToken).ConfigureAwait(false);
        _ui.ClickLeftPanel(DropRegion);
        await _clock.DelayAsync(TimeSpan.FromMilliseconds(400), "RewardsQuest.Anvil", cancellationToken).ConfigureAwait(false);
        _proof.Proof($"{what}: the {item.Class}");
        // The button: Charsi's at the panel's foot; Anya's Personalize sits higher (her panel is shorter: the click at
        // Charsi's fell below it, the boots stayed on the anvil). Charsi's first (on Anya's panel it is empty ground),
        // then the higher one while the reward still waits.
        foreach (var button in new[] { AcceptButton, (AcceptButton.X, 1073) })
        {
            _ui.ClickLeftPanel(button);
            var deadline = DateTime.UtcNow.AddSeconds(4);
            while (DateTime.UtcNow < deadline && Waiting(quest))
                await _clock.DelayAsync(TimeSpan.FromMilliseconds(200), "RewardsQuest.Anvil", cancellationToken).ConfigureAwait(false);
            if (!Waiting(quest) || quest == QuestId.Act1ToolsOfTheTrade)
                break;
        }
        await _clock.DelayAsync(TimeSpan.FromMilliseconds(500), "RewardsQuest.Anvil", cancellationToken).ConfigureAwait(false);
        _panels.ClosePanels();
        await _cursor.ClearCursorAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        if (quest != QuestId.Act1ToolsOfTheTrade)
        {
            Log(_logger, Waiting(quest) ? $"{what}: the {item.Class} handed over, the reward still waiting." : $"{what}: the {item.Class} is done.");
            return !Waiting(quest);
        }

        // The imbued item comes back as a new unit (a new id), rare; the quest log may still say the reward waits a while.
        var rare = _reader.ReadInventory().Items.FirstOrDefault(i => i.Class == item.Class && i.Quality == ItemQuality.Rare
            && i.Location is ItemLocation.Inventory or ItemLocation.Equipped or ItemLocation.Cursor);
        Log(_logger, rare is not null ? $"Imbued: the {item.Class} came back rare." : $"Imbued: no rare {item.Class} came back.");
        return rare is not null || !Waiting(quest);
    }

    /// <summary>
    /// The weapon worn before Khalim's Will back in its slot (the will is no use once the orb is smashed: she went to
    /// Mephisto with it in hand); the will into the inventory, or dropped and left when it has no room.
    /// </summary>
    // (Stage 53 of docs/architecture.md: the library's EquipmentService passes the weapon it kept on disk as old; the
    // one remembered otherwise is this role's OldWeapon (stage 69: was the static Act3.OldWeapon, then the bot's), as before.)
    public async Task WearOldWeaponAsync(ItemId instead = ItemId.KhalimsWill, UnitId? old = null, CancellationToken cancellationToken = default)
    {
        var inventory = _reader.ReadInventory();
        if (!NeedsHerWeapon(inventory.Items, instead, _items.SlotOf))
            return;
        // (Not remembered after a restart: the best weapon she carries.)
        var player = _player.Player();
        var weapon = inventory.Items.FirstOrDefault(i => i.Id == (old ?? OldWeapon) && i.Location == ItemLocation.Inventory)
            ?? inventory.Items.Where(i => i.Location == ItemLocation.Inventory && !i.IsQuestItem && _items.SlotOf(i) == GearSlot.Weapon
                                          && _items.CanWear(player, i))
                .MaxBy(i => _items.Score(i, player.Class) ?? 0);
        if (weapon is null)
        {
            Log(_logger, $"No weapon of hers to wear again instead of {instead}.");
            return;
        }

        _panels.ClosePanels();
        await _inventory.OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        _ui.ClickRightPanel(_inventory.CentreOf(weapon));
        await _clock.DelayAsync(TimeSpan.FromMilliseconds(400), "Act3.WearOldWeapon", cancellationToken).ConfigureAwait(false);
        var rect = SlotRects[GearSlot.Weapon];
        _ui.ClickRightPanel((rect.X + rect.Width / 2, rect.Y + rect.Height / 2));
        await _clock.DelayAsync(TimeSpan.FromMilliseconds(500), "Act3.WearOldWeapon", cancellationToken).ConfigureAwait(false);
        if (_reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor) is { } will)
        {
            int width = will.Info?.InventoryWidth ?? 2, height = will.Info?.InventoryHeight ?? 3;
            var carried = _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();
            if (InventoryPanel.FreePlace(carried, width, height) is { } place)
            {
                _ui.ClickRightPanel(_inventory.CentreOfCells(place, width, height));
                await _clock.DelayAsync(TimeSpan.FromMilliseconds(400), "Act3.WearOldWeapon", cancellationToken).ConfigureAwait(false);
            }
        }

        _panels.ClosePanels();
        if (_reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor && i.Class == instead) is { } held)
        {
            _loot.Value.QuestItems.Remove(instead);
            await _cursor.ClearCursorAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            _loot.Value.Ignore(held.Id);
        }

        var worn = _reader.ReadInventory().Items.Any(i => i.Id == weapon.Id && i.Location == ItemLocation.Equipped);
        Log(_logger, worn ? $"Wearing her {weapon.Class} again instead of {instead}." : $"Could not wear her {weapon.Class} again.");
    }

    /// <summary>
    /// Whether her own weapon is to be worn again: <paramref name="instead"/> is worn, or her hands hold no weapon at all.
    /// </summary>
    // (The forge takes the hammer with the stone: nothing was "worn instead", so her staff stayed in the inventory and she
    // went on into the Chaos Sanctuary with bare hands.)
    public static bool NeedsHerWeapon(IReadOnlyCollection<Item> items, ItemId instead, Func<Item, GearSlot> slotOf)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(slotOf);
        // (The body's locations 4 and 5 are the hands; 11 and 12 the other weapon set's.)
        var hands = items.Where(i => i.Location == ItemLocation.Equipped && i.Position.X is 4 or 5).ToList();
        return items.Any(i => i.Class == instead && i.Location == ItemLocation.Equipped) || !hands.Exists(i => slotOf(i) == GearSlot.Weapon);
    }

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
        _ui.ClickRightPanel(_inventory.CentreOf(will));
        await _clock.DelayAsync(TimeSpan.FromMilliseconds(400), "Act3.WearInHand", cancellationToken).ConfigureAwait(false);
        var rect = SlotRects[GearSlot.Weapon];
        _ui.ClickRightPanel((rect.X + rect.Width / 2, rect.Y + rect.Height / 2));
        await _clock.DelayAsync(TimeSpan.FromMilliseconds(500), "Act3.WearInHand", cancellationToken).ConfigureAwait(false);
        // What came off (the old weapon) back where the will was; remembered, to be worn again after the orb.
        UnitId? tookOff = null;
        if (_reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor) is { } old)
        {
            OldWeapon = tookOff = old.Id;
            _ui.ClickRightPanel(_inventory.CentreOf(will));
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(400), "Act3.WearInHand", cancellationToken).ConfigureAwait(false);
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
