using System.Collections.Immutable;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Items;

// Moved verbatim at stage 69 (step 19) of the architecture's migration from the SampleBot's TownChores: the carried upgrades worn, a
// set's items worn together, the wand put on the weapon swap, whether something worn is broken. What they asked of the bot
// is given to it: the reader, the game's tables, the keys (the hands swapped), the gear rules, the inventory panel, the
// stash, the skills their weapon casts, the class's profile and the town's roles (them, the cursor's item stowed, the failures
// and moments pictured). The visit's panels' clicks are passed in (the GameUi the town chores clicked through). The log
// lines go through ILogger in the same words; the waits are the game clock's under the same names (TownChores.Wait's loop
// the town's, awaited).

/// <summary>Better gear worn out of the inventory and the stash, and a curse's wand put on the weapon swap.</summary>
public sealed partial class GearWearer
{
    // The two ring slots on the inventory panel (playerinventory*layouthd, a right panel); the other worn slots are
    // QuestWeapons.SlotRects.

    private readonly GameReader _reader;
    private readonly GameDatabase _data;
    private readonly IGameInput _input;
    private readonly IGameClock _clock;
    private readonly KeyBindingsCache _keys;
    private readonly GearEvaluator _rules;
    private readonly InventoryPanel _inventory;
    private readonly Wolverine.IMessageBus _bus;
    private readonly WeaponSkills _weapons;
    private readonly ICharacterProfileProvider _profiles;
    private readonly TownServiceRoles _roles;
    private readonly ILogger _logger;

    /// <summary>Gear worn by clicks in <paramref name="inventory"/>.</summary>
    /// <param name="reader">The inventory read.</param>
    /// <param name="data">The game's tables (the sets' names, the weapons' charges).</param>
    /// <param name="input">The key that swaps the hands.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="keys">The game's key bindings.</param>
    /// <param name="rules">The gear rules: what is an upgrade, what slot it takes, what it replaces.</param>
    /// <param name="inventory">The inventory panel (opened, and where an item is clicked).</param>
    /// <param name="bus">The commands' bus: a set's items taken from the stash, room made in the bag.</param>
    /// <param name="weapons">The skills their weapon casts, read again once another is in their hands.</param>
    /// <param name="profiles">The class's profile (the curses it wants from the weapon swap).</param>
    /// <param name="roles">Them, the cursor's item stowed, the failures and moments pictured.</param>
    /// <param name="logger">The log lines.</param>
    public GearWearer(GameReader reader, GameDatabase data, IGameInput input, IGameClock clock, KeyBindingsCache keys, GearEvaluator rules,
        InventoryPanel inventory, Wolverine.IMessageBus bus, WeaponSkills weapons, ICharacterProfileProvider profiles, TownServiceRoles roles,
        ILogger<GearWearer>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(weapons);
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(roles);
        (_reader, _data, _input, _clock, _keys, _rules) = (reader, data, input, clock, keys, rules);
        (_inventory, _bus, _weapons, _profiles, _roles) = (inventory, bus, weapons, profiles, roles);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>Lays the bag out for what comes off; null: it goes where there is room.</summary>
    public ItemMover? Mover { get; init; }

    /// <summary>Told of what the character takes off for something better, to be kept for a while; null: sold like any other.</summary>
    public FormerGear? Former { get; init; }

    /// <summary>The best outfit of all the character has, worn as a whole (see GearWearer.Outfit.cs); null: one place at a time, as before.</summary>
    public OutfitPlanner? Outfits { get; init; }

    /// <summary>Their own weapon taken in hand when the one with a curse's charges, meant for the swap, is there: before what is worn is compared; null: not looked at.</summary>
    public Func<SkillId, CancellationToken, Task<bool>>? OwnHands { get; init; }

    /// <summary>Told why an outfit is put on.</summary>
    public IActivityReporter? Reporter { get; init; }

    // Something worn broken (the reason for the trip, often): repaired first. (Skipped, their boots stayed
    // broken through five trips back from Baal's waves, each leaving the fight for it, the last to their death.)
    // Still broken (the smith would not: ethereal, or "Repair all: 0" for their chain boots at Larzuk): any
    // other for the slot worn instead, a broken item scoring nothing.
    /// <summary>True when something the character wears is broken.</summary>
    public bool WearsBroken() => Equipped().Any(i => i.IsBroken);

    /// <summary>Whether something the character wears is broken and a smith can repair it: not an ethereal one, which no smith repairs.</summary>
    public bool WearsRepairable() => Equipped().Any(i => i.IsBroken && !i.IsEthereal);

    /// <summary>Wears the carried items that score better than what is worn: picks the item up, clicks its slot, and puts what comes off back in the inventory.</summary>
    /// <param name="ui">The visit's panels' clicks.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    internal async Task WearUpgradesAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ui);
        if (OwnHands is { } own)
        {
            var player = _roles.Player.Player();
            foreach (var curse in SwapCurses.WantedCharges(_profiles.For(player), player, _rules.Difficulty))
                await own(curse, cancellationToken).ConfigureAwait(false);
        }

        if (Outfits is { } outfits)
        {
            await WearOutfitAsync(ui, outfits, cancellationToken).ConfigureAwait(false);
            await TakeBackAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        for (var round = 0; round < 6; round++)
        {
            var player = _roles.Player.Player();
            var equipped = Equipped();
            var upgrade = Carried().Where(i => _rules.IsUpgrade(i, player, equipped)).MaxBy(i => _rules.Gain(i, player, equipped));
            if (upgrade is null)
            {
                await WearPairAsync(ui, cancellationToken).ConfigureAwait(false);
                break;
            }

            if (!await WearAsync(ui, upgrade, cancellationToken: cancellationToken).ConfigureAwait(false))
                break;
        }

        await TakeBackAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// A one-handed weapon and a shield, carried or stashed, clearly better together than the two-handed weapon the character holds
    /// (<see cref="GearEvaluator.PairOfHands"/>): the weapon first, then the shield, in one go. The shield not worn: the old
    /// weapon back. True when both are worn.
    /// </summary>
    /// <param name="ui">The visit's panels' clicks.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    internal async Task<bool> WearPairAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ui);
        var player = _roles.Player.Player();
        var equipped = Equipped();
        var pair = _rules.PairOfHands(player, equipped, _reader.ReadInventory().Items.Where(i => i.Location is ItemLocation.Inventory or ItemLocation.Stash));
        if (pair.Count == 0)
            return false;
        var old = equipped.First(e => _rules.SlotOf(e) == GearSlot.Weapon && !WeaponSkills.IsOnSwap(e));
        // (Room for it beside the pair: with none it would end on the ground, and the pair is not worth losing it.)
        bool Room()
        {
            var others = Carried().Where(i => pair.All(p => p.Id != i.Id)).ToList();
            return (Fits(others, [old]) || HasRoom(others, [pair[1], old])) && (pair.All(p => p.Location == ItemLocation.Inventory) || HasRoom(others, pair));
        }

        if (!await MakeRoomAsync(ui, pair, [old], Room, cancellationToken).ConfigureAwait(false))
            return false;

        Log(_logger, $"The {pair[0].Class} and the {pair[1].Class} together are better than the {old.Class} (the set {_rules.GainOf(pair, player, equipped):+0;-0}).");
        var stashed = pair.Where(i => i.Location == ItemLocation.Stash).ToList();
        if (stashed.Count > 0 && !await _bus.InvokeAsync<bool>(new TakeFromStash(stashed, "to wear together"), cancellationToken).ConfigureAwait(false))
            return false;
        var (width, height) = ItemGrid.SizeOf(old);
        if (Mover is { } mover)
            await mover.RoomInBagAsync(ui, width, height, cancellationToken).ConfigureAwait(false);
        Item? Carry(UnitId id) => Carried().FirstOrDefault(i => i.Id == id);
        if (Carry(pair[0].Id) is not { } weapon || Carry(pair[1].Id) is null || !await WearAsync(ui, weapon, cancellationToken: cancellationToken).ConfigureAwait(false))
            return false;
        if (Carry(pair[1].Id) is { } shield && await WearAsync(ui, shield, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            _roles.Proof.Proof("a weapon and a shield worn together");
            return true;
        }

        Log(_logger, $"The {pair[1].Class} could not be worn: the {old.Class} in hand again.");
        if (Carry(old.Id) is { } back)
            await WearAsync(ui, back, cancellationToken: cancellationToken).ConfigureAwait(false);
        return false;
    }

    /// <summary>
    /// Set items worth wearing together (their bonuses), though no one of them is alone: taken from the stash and worn,
    /// all of the group. True when the group is worn.
    /// </summary>
    /// <param name="ui">The visit's panels' clicks.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    internal async Task<bool> WearSetGroupAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ui);
        var player = _roles.Player.Player();
        var inventory = _reader.ReadInventory();
        var equipped = Equipped();
        var owned = inventory.Items.Where(i => i.Location is ItemLocation.Inventory or ItemLocation.Stash).ToList();
        // (With the whole outfit weighed, its sets are on already.)
        var group = Outfits is null ? _rules.SetGroup(player, equipped, owned) : [];
        if (group.Count == 0)
            return false;
        var gain = _rules.GainOf(group, player, equipped) ?? 0;
        Log(_logger, $"Set items worth wearing together (the set {gain:+0;-0} with them, with their set bonuses): {string.Join(", ", group.Select(i => _data.SetItems.Find(i.FileIndex)?.Name ?? i.Class.ToString()))}.");
        var stashed = group.Where(i => i.Location == ItemLocation.Stash).ToList();
        if (stashed.Count > 0 && !await _bus.InvokeAsync<bool>(new TakeFromStash(stashed, "to wear with the rest of its set"), cancellationToken).ConfigureAwait(false))
            return false;
        _group = group.Select(i => i.Id).ToHashSet();
        foreach (var piece in group)
        {
            if (Carried().FirstOrDefault(i => i.Id == piece.Id) is not { } carried || !await WearAsync(ui, carried, cancellationToken: cancellationToken).ConfigureAwait(false))
                return false;
        }

        _roles.Proof.Proof("set items worn together");
        return true;
    }

    /// <summary>Wears the carried item: picks it up, clicks its slot, and puts what comes off back where it was. True when worn.</summary>
    // (Stage 47: into a slot given, a quiver into the other hand, which the gear rules give no slot.)
    // (With `stays`, the pieces of the outfit it is put on for: of two rings the one that is none of them comes off.)
    internal async Task<bool> WearAsync(GameUi ui, Item upgrade, GearSlot? into = null, IReadOnlySet<UnitId>? stays = null, CancellationToken cancellationToken = default)
    {
        var player = _roles.Player.Player();
        var equipped = Equipped();
        var slot = into ?? _rules.SlotOf(upgrade);
        var replaced = into is null ? ComesOffFor(_rules.Replaces(upgrade, player, equipped), [.. equipped.Where(e => _rules.SlotOf(e) == slot)], stays) : null;
        // (A two-handed weapon takes the shield off too.)
        var comesOff = into is null ? ComesOff(_rules, upgrade, replaced, equipped) : [.. equipped.Where(e => !WeaponSkills.IsOnSwap(e) && _rules.SlotOf(e) == slot)];
        // (For the weapon a wand takes the place of on the swap too: the Spirit sword went into the Horadric Cube with the bag full; run4541 20:22:41, 30 December 2026.)
        if (into is null || comesOff.Count > 0)
        {
            if (!await MakeRoomAsync(ui, [upgrade], comesOff, () => Fits([.. Carried().Where(i => i.Id != upgrade.Id)], comesOff), cancellationToken).ConfigureAwait(false)
                || Carried().FirstOrDefault(i => i.Id == upgrade.Id) is not { } still)
                return false;
            upgrade = still;
        }

        var rect = slot == GearSlot.Ring ? QuestWeapons.RingRects[RingIndex(replaced, equipped)] : QuestWeapons.SlotRects[slot];
        // (What comes off goes where the upgrade lay, or with less room there than it takes elsewhere: the bag laid out for it
        // first. A Spirit was made and not worn for want of room.)
        if (Mover is { } mover)
        {
            var bag = Carried().Where(i => i.Id != upgrade.Id).ToList();
            foreach (var old in comesOff.OrderByDescending(e => ItemGrid.SizeOf(e) is var (w, h) ? w * h : 1))
            {
                var (width, height) = ItemGrid.SizeOf(old);
                if (InventoryPanel.FreePlace(bag, width, height) is null && await mover.RoomInBagAsync(ui, width, height, cancellationToken).ConfigureAwait(false) is not null)
                    upgrade = Carried().FirstOrDefault(i => i.Id == upgrade.Id) ?? upgrade;
            }
        }

        await _inventory.OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        ui.ClickRightPanel(_inventory.CentreOf(upgrade));
        if (!await WaitAsync(() => OnCursor()?.Id == upgrade.Id, 2, cancellationToken).ConfigureAwait(false))
        {
            _roles.Proof.Failure($"Could not pick up {upgrade.Class} to wear it.");
            return false;
        }

        // (Ammunition dropped on a worn stack of its kind is added to it, not worn: the worn quiver's quantity before.)
        var wornStack = equipped.FirstOrDefault(e => e.Class == upgrade.Class && e.GetStat(StatId.Quantity) is not null);
        ui.ClickRightPanel((rect.X + rect.Width / 2, rect.Y + rect.Height / 2));
        if (!await WaitAsync(() => Equipped().Any(e => e.Id == upgrade.Id), 2, cancellationToken).ConfigureAwait(false))
        {
            if (wornStack is not null && Equipped().FirstOrDefault(e => e.Id == wornStack.Id) is { } grown
                && (grown.GetStat(StatId.Quantity) ?? 0) > (wornStack.GetStat(StatId.Quantity) ?? 0))
            {
                // (Taken for a refusal, the rest was put back and refused until their next level: "Could not wear Bolts" at each
                // visit, run3743 23:04:59 and run3748 23:43:57, 20 December 2026.)
                Log(_logger, $"Added {upgrade.Class} to the worn stack: {wornStack.GetStat(StatId.Quantity)} -> {grown.GetStat(StatId.Quantity)}.");
                if (OnCursor() is not null)
                    await _roles.Stower.StowCursorItemAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);
                return true;
            }

            _roles.Proof.Failure($"Could not wear {upgrade.Class}; putting it back.");
            // (In their hand still: the game refused it, as it will until the character has gained a level. Picked up by a missed click, or
            // gone elsewhere, it may go on the next time.)
            if (OnCursor()?.Id == upgrade.Id)
                Outfits?.RefuseAtLevel(upgrade, player);
            ui.ClickRightPanel(_inventory.CentreOf(upgrade));
            await _roles.Stower.StowCursorItemAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);
            return false;
        }

        // What came off is on the cursor: back into the inventory, where the upgrade was. (Until it is there; 200 ms caps a
        // slot that held nothing, the fixed wait it was.)
        await _clock.UntilAsync(() => OnCursor() is not null, TimeSpan.FromMilliseconds(200), "TownChores.Wear", cancellationToken).ConfigureAwait(false);
        if (into is null)
            Former?.Replaced(equipped.Where(e => !WeaponSkills.IsOnSwap(e) && Equipped().All(now => now.Id != e.Id)), upgrade);
        if (OnCursor() is { } off)
        {
            await _roles.Stower.StowInItsPlaceAsync(ui, upgrade, cancellationToken).ConfigureAwait(false);
            Log(_logger, $"Wearing {upgrade.Quality} {upgrade.Class} instead of {off.Class}.");
        }
        else
        {
            Log(_logger, $"Wearing {upgrade.Quality} {upgrade.Class}.");
        }

        return true;
    }

    /// <summary>The carried stack to throw from once the one in their hands runs out (<see cref="WeaponSkills.SpareThrows"/>); null for none.</summary>
    public Item? SpareThrows()
    {
        var player = _roles.Player.Player();
        return WeaponSkills.SpareThrows(_data, _reader.ReadInventory().Items, i => _rules.CanWear(player, i), _rules.WeaponsWanted(player));
    }

    /// <summary>True when the stack carried has enough more throws than the one in hand to change them (<see cref="WeaponSkills.WorthTaking"/>).</summary>
    public bool SpareThrowsWorthTaking() => SpareThrows() is { } spare
        && WeaponSkills.WorthTaking(spare, WeaponSkills.WeaponOf(_data, _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Equipped)));

    /// <summary>The share of throws left in their hands; 0 with empty hands and an attack that is thrown, 1 with a weapon that is not thrown.</summary>
    public double ThrowsLeft()
    {
        var worn = _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Equipped).ToList();
        return WeaponSkills.WeaponOf(_data, worn) is null && Throws(_rules.WeaponsWanted(_roles.Player.Player())) ? 0 : WeaponSkills.ThrowsLeft(_data, worn);
    }

    /// <summary>The throws in their hands and in the stack carried beside it, for an attack that is thrown; null for any other.</summary>
    public int? ThrowsCarried()
    {
        var items = _reader.ReadInventory().Items;
        var worn = WeaponSkills.WeaponOf(_data, items.Where(i => i.Location == ItemLocation.Equipped));
        return (worn is null ? Throws(_rules.WeaponsWanted(_roles.Player.Player())) : WeaponSkills.IsThrown(_data, worn))
            ? (worn is null ? 0 : WeaponSkills.Left(worn)) + (SpareThrows() is { } spare ? WeaponSkills.Left(spare) : 0) : null;
    }

    private bool Throws(IReadOnlyList<string> wanted) => wanted.Count > 0 && wanted.All(t => _data.IsItemType(t, "thro"));

    // The spare stack in hand, the spent one in the bag: true when it was put there.
    internal async Task<bool> WearSpareThrowsAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        if (SpareThrows() is not { } spare)
            return false;
        Log(_logger, $"{ThrowsLeft():P0} of the throws in hand left: the {spare.Class} with {WeaponSkills.Left(spare)} from the bag instead.");
        try
        {
            return await WearAsync(ui, spare, GearSlot.Weapon, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await _inventory.CloseAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// A carried or stashed weapon with charges of a curse their build wants from the weapon swap (the Amazon's Wand of Lower Resistance)
    /// put in the swap's weapon hand: the inventory opened, the hands swapped, the wand worn, the hands swapped back. True
    /// when worn.
    /// </summary>
    /// <param name="ui">The visit's panels' clicks.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    internal async Task<bool> WearOnSwapAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ui);
        var player = _roles.Player.Player();
        var profile = _profiles.For(player);
        foreach (var curse in SwapCurses.WantedCharges(profile, player, _rules.Difficulty))
        {
            if (SwapCurses.ToWear(_data, _reader.ReadInventory().Items, curse, i => _rules.CanWear(player, i)) is not { } wand)
                continue;
            if (wand.Location != ItemLocation.Inventory
                && (!await _bus.InvokeAsync<bool>(new ParkInStash([wand], new HashSet<UnitId>()), cancellationToken).ConfigureAwait(false)
                    || !await _bus.InvokeAsync<bool>(new TakeFromStash([wand], "for their weapon swap"), cancellationToken).ConfigureAwait(false)
                    || Carried().FirstOrDefault(i => i.Id == wand.Id) is null))
                return false;
            // (Where it lies in the bag, not in the stash.)
            wand = Carried().FirstOrDefault(i => i.Id == wand.Id) ?? wand;
            await _inventory.OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!await SwapHandsAsync(cancellationToken).ConfigureAwait(false))
                return false;
            var worn = await WearAsync(ui, wand, GearSlot.Weapon, cancellationToken: cancellationToken).ConfigureAwait(false);
            await SwapHandsAsync(cancellationToken).ConfigureAwait(false);
            _weapons.Forget();
            if (!worn)
                return false;
            Log(_logger, $"The {wand.Info?.Name ?? wand.Class.ToString()} with {WeaponSkills.ChargesOf(wand, curse)?.Charges} charges of "
                    + $"{SkillWords.Of(curse)} is on their weapon swap.");
            _roles.Proof.Proof("a wand put on the weapon swap");
            return true;
        }

        return false;
    }

    /// <summary>The other hands in use, and what was known of the weapons in them forgotten.</summary>
    internal async Task<bool> ChangeHandsAsync(CancellationToken cancellationToken)
    {
        var swapped = await SwapHandsAsync(cancellationToken).ConfigureAwait(false);
        _weapons.Forget();
        return swapped;
    }

    // The other hands in use: what was in hand is on the swap then. Bare hands on both show nothing, and the cap is waited out. False when the key was not taken: the wand would go in place of their weapon.
    private async Task<bool> SwapHandsAsync(CancellationToken cancellationToken)
    {
        HashSet<UnitId> InHand() => [.. Equipped().Where(i => !WeaponSkills.IsOnSwap(i) && _rules.SlotOf(i) is GearSlot.Weapon or GearSlot.Shield).Select(i => i.Id)];
        var was = InHand();
        _input.Press(_keys.Keys.SwapWeapons);
        return await _clock.UntilAsync(() => !InHand().SetEquals(was), TimeSpan.FromMilliseconds(500), "TownChores.WearOnSwap", cancellationToken).ConfigureAwait(false) || was.Count == 0;
    }

    // Which ring slot holds the ring to replace: 0 (right hand) or 1 (left hand). The equipped item's position is taken
    // as its body location (7 for the left hand), else the first slot. Where none is replaced: the hand that is free.
    // (Always the left one beside a ring worn: with that one on the left hand, two rings took each other's place at every visit to town and the
    // right hand stayed bare; run4180 16:14:45 to run4181 16:41:05, 26 December 2026.)
    internal static int RingIndex(Item? replaced, IReadOnlyList<Item> equipped)
    {
        static bool OnTheLeft(Item ring) => ring.Position.X == 7;
        return replaced is not null ? OnTheLeft(replaced) ? 1 : 0
            : equipped.Where(e => e.Info?.Type == "ring").ToList() is { Count: > 0 } worn && !worn.Any(OnTheLeft) ? 1 : 0;
    }

    // Which of those worn in the piece's slot comes off: the one weighed as the least loss, or of two rings the one the outfit does without.
    // (Weighed alone, a Crafted Ring and a Rare Ring took each other's place at fourteen visits to town in half an hour, and the Carrion Wind both were to replace stayed on;
    // run4657 07:39:07 to run4659 08:12:31, 2 January 2027.)
    internal static Item? ComesOffFor(Item? weighed, IReadOnlyList<Item> worn, IReadOnlySet<UnitId>? stays) =>
        weighed is not null && stays?.Contains(weighed.Id) == true ? worn.FirstOrDefault(w => !stays.Contains(w.Id)) ?? weighed : weighed;

    private IReadOnlyList<Item> Carried() => _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();

    private IReadOnlyList<Item> Equipped() => _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Equipped).ToList();

    private Item? OnCursor() => _reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor);

    private Task<bool> WaitAsync(Func<bool> condition, double seconds, CancellationToken cancellationToken) =>
        TownWaits.WaitAsync(_clock, condition, seconds, "TownChores.Wait", cancellationToken);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
