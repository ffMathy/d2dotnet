using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Town;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Automation.Interaction;

// Stage 33 of the architecture's migration: the SampleBot's Bot.IsWanted (Bot.Loot.cs; Bot.cs:3588-3662 before the split),
// moved verbatim with its comments, without its side effect: a valuable item with no room for it is NeedsRoom, and the
// selling trip it started there is the TownTripCheck's (LootCollector asks it at the same moment, Town.TownTripCheck).
// What an item is worth, the loose scrolls, the belt's layout and the no-potion rule were still the SampleBot's then
// (the seam ILegacyInteraction).
// Stage 69 (step 13): the seam is retired. What an item is worth and whether it is worn are the IItemEvaluator's (the
// GearEvaluator's IsWorthPickingUp and SlotOf, as the bot answered), the loose scrolls KeepPolicy.IsLooseScroll with a full
// tome, the belt's layout the IRestockPlan's and the no-potion rule the FieldMode's: the same questions in the same order.

/// <summary>What the pick-up makes of an item on the ground.</summary>
public enum PickupVerdict
{
    /// <summary>Left lying.</summary>
    Leave,

    /// <summary>Picked up.</summary>
    Take,

    /// <summary>Wanted (a valuable item), but there is no room for it: the town-trip check decides on a selling trip.</summary>
    NeedsRoom,
}

/// <summary>What the pick-up makes of an item on the ground.</summary>
/// <param name="Verdict">Left, taken, or wanted with no room for it.</param>
public readonly record struct PickupDecision(PickupVerdict Verdict)
{
    /// <summary>Left lying.</summary>
    public static PickupDecision Leave => new(PickupVerdict.Leave);

    /// <summary>Picked up.</summary>
    public static PickupDecision Take => new(PickupVerdict.Take);

    /// <summary>Wanted, with no room for it.</summary>
    public static PickupDecision NeedsRoom => new(PickupVerdict.NeedsRoom);

    /// <summary>A decision of <paramref name="take"/>: picked up when true, else left.</summary>
    public static PickupDecision Of(bool take) => take ? Take : Leave;
}

/// <summary>What the pick-up knows when it looks at an item: them, what the character carries, their mercenary.</summary>
/// <param name="Player">Them.</param>
/// <param name="Inventory">What the character carries, wears and has on the ground round them.</param>
/// <param name="Mercenary">Their mercenary, when one is about.</param>
public sealed record PickupContext(MainPlayer Player, Inventory Inventory, Monster? Mercenary);

/// <summary>Pick it up off the ground? Pure: today's IsWanted (Bot.cs:3588-3662) without its side effect.
/// NeedsRoom is returned, and the town-trip check decides on the selling trip.</summary>
/// <remarks>
/// Default <see cref="DefaultPickupPolicy"/>, over the <see cref="D2Dotnet.Automation.Items.IItemEvaluator"/> (what
/// is worth it) and the <see cref="D2Dotnet.Automation.Town.IRestockPlan"/> (the potions the character wants). Register one
/// of your own before <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/InteractionRoles.cs" region="IPickupPolicy"/></example>
public interface IPickupPolicy
{
    /// <summary>What to make of <paramref name="ground"/>.</summary>
    PickupDecision Decide(Item ground, PickupContext context);
}

/// <summary>
/// The default pick-up: supplies, items worth selling or wearing, quest items; what does not fit in the inventory is
/// left (gold and potions need no room: gold is counted, potions go to the belt first).
/// </summary>
public sealed class DefaultPickupPolicy : IPickupPolicy
{
    /// <summary>Rejuvenation potions carried in the inventory until the belt has a place for them, at most.</summary>
    public const int RejuvenationsWaiting = 3;

    private readonly IItemEvaluator _items;
    private readonly IRestockPlan _restock;
    private readonly FieldMode _field;

    /// <summary>A pick-up over the gear rules, the belt's layout and the field's mode.</summary>
    /// <param name="items">What an item is worth to them and their mercenary, and whether it is worn.</param>
    /// <param name="restock">The belt's layout (what each of its columns is for).</param>
    /// <param name="field">Gold farming's no-potion rule.</param>
    public DefaultPickupPolicy(IItemEvaluator items, IRestockPlan restock, FieldMode field)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(restock);
        ArgumentNullException.ThrowIfNull(field);
        (_items, _restock, _field) = (items, restock, field);
    }

    /// <summary>What the character wants now: picked up whatever it sells for, and worth a trip to make room for. Null: the gear rules alone.</summary>
    public IWishList? Wishes { get; init; }

    /// <summary>What each potion gives, to leave one far weaker than those of its kind the character carries.</summary>
    public PotionEffects Potions { get; init; } = PotionEffects.BuiltIn;

    /// <summary>The hunt for gold (null: none): late in one, or with no room for them, magic items to sell are left lying.</summary>
    public GoldHunt? Hunt { get; init; }

    /// <summary>
    /// The gold their named purchases want, already times what is missing over (null: none). While what the character holds covers it and
    /// <see cref="SellPolicy.SellingBelowGold"/>, a find kept only to be sold is worth nothing to them.
    /// </summary>
    public Func<int>? GoldWanted { get; init; }

    /// <summary>
    /// The gold a town visit needs (<see cref="Town.Upkeep"/>: repairs and a belt of potions). While what the character holds is
    /// under it, plain and magic weapons and armour that sell for a potion are picked up to be sold. Null: never.
    /// </summary>
    public Func<int>? VisitNeeds { get; init; }

    /// <summary>What such a piece has to sell for to be carried to town: a Minor Mana Potion, the cheapest that gives mana.</summary>
    public const int WorthCarrying = 60;

    private bool _saidRich;

    /// <summary>Told once when magic items begin to be left lying, and why.</summary>
    public ILogger? Logger { get; init; }

    // Only for the vendor: a magic or plain one to wear, that nobody needs. One for a slot the character has nothing in is wanted, and
    // one better than what the character wears is the wish list's (asked first); a charm, a jewel, a base for a runeword, a rare, a set one and a unique
    // are not asked about.
    private bool OnlySells(Item item, MainPlayer player, List<Item> equipped) =>
        item.Quality is ItemQuality.Magic or ItemQuality.Normal or ItemQuality.Superior && _items.SlotOf(item) is var slot and not GearSlot.None && !_items.IsBase(item)
        && !(_items.CanWear(player, item) && equipped.All(e => _items.SlotOf(e) != slot));

    // A piece for the vendor, while the gold does not cover a visit. (Osmund, a Necromancer of level 3 with 39 gold: two wands, two
    // quilted armours left lying in the Den of Evil, no mana potion nor scroll to be paid, and the game left at 21 % life after
    // four minutes at 0 to 4 mana; run3893, 07:10:33-07:16:03, 23 December 2026. A vendor pays half the table's cost: 62 for a
    // Healing Potion of 125, 75 for a Light Mana Potion of 150.)
    // A magic one sells for more, so it goes along too, and wherever there is a place for it: with 995 gold and the mercenary dead, every
    // magic item and a Bardiche were left lying for a free 2 by 4 block that 20 scattered cells did not hold; run3907 10:06:54-10:12:47,
    // the same day.
    private bool SellsWhilePoor(Item item, Inventory inventory) =>
        VisitNeeds is not null && item.Quality is ItemQuality.Normal or ItemQuality.Superior or ItemQuality.Magic && (item.Info?.Cost ?? 0) / 2 >= WorthCarrying
        && _items.SlotOf(item) != GearSlot.None && inventory.Gold + inventory.StashGold.Sum() < VisitNeeds!()
        && InventoryRoom.FitsFind(inventory.Items, item, valuable: item.Quality == ItemQuality.Magic);

    private bool LeavesToSell(Item item, Inventory inventory)
    {
        var why = Hunt?.WhyNoMagic(InventoryRoom.FitsFind(inventory.Items, item, valuable: true));
        if (Hunt is null || why is null)
            return false;
        if (!Hunt.SaidNoMagic && Logger is { } logger)
            InteractionLog.Line(logger, $"Magic items are left lying now, {why}: only gold, rare, set and unique items, and what the character needs.");
        Hunt.SaidNoMagic = true;
        return true;
    }

    /// <inheritdoc/>
    // What the bot picks up: supplies, items worth selling or wearing (ItemRules), quest items; what does not fit in
    // the inventory is left (gold and potions need no room: gold is counted, potions go to the belt first).
    public PickupDecision Decide(Item ground, PickupContext context)
    {
        ArgumentNullException.ThrowIfNull(ground);
        ArgumentNullException.ThrowIfNull(context);
        var (item, player, inventory, mercenary) = (ground, context.Player, context.Inventory, context.Mercenary);
        var noPotions = _field.NoPotions;
        var equipped = inventory.Items.Where(i => i.Location == ItemLocation.Equipped).ToList();
        var mercenaryWears = inventory.Items.Where(i => i.Location == ItemLocation.Mercenary).ToList();
        if (SellsWhilePoor(item, inventory))
            return PickupDecision.Take;
        if (KeepPolicy.IsStackFull(item, inventory.Items) && Wishes?.For(item) is null)
            return PickupDecision.Leave;
        if (!_items.IsWorthPickingUp(item, player, equipped, inventory.Gold + inventory.StashGold.Sum(), mercenary, mercenaryWears)
            && (item.IsPotion || item.Class == ItemId.Gold || Wishes?.For(item) is null))
            return PickupDecision.Leave;
        if (item.Class == ItemId.Gold)
            return PickupDecision.Take;
        // (Gold covers what the character wants: an unidentified magic one for a slot the character has filled is taken only to be sold. Run2727,
        // 2.2 million gold: a magic maul, two-handed sword, great helm and throwing spear each cost a trip by portal of 24 s
        // and sold for 655 to 5,641. Gold falling under the goal brings the sale back; an empty slot still takes them.)
        if (item.Quality == ItemQuality.Magic && !item.IsIdentified && !_items.IsBase(item)
            && _items.SlotOf(item) is var slot and not GearSlot.None && equipped.Any(e => _items.SlotOf(e) == slot)
            && inventory.Gold + inventory.StashGold.Sum() is var held && held >= Math.Max(SellPolicy.SellingBelowGold, GoldWanted?.Invoke() ?? 0)
            && Wishes?.For(item) is null)
        {
            if (!_saidRich && Logger is { } said)
                InteractionLog.Line(said, $"Magic finds for a slot the character has filled are left lying now: their {held:N0} gold covers what the character wants to buy.");
            _saidRich = true;
            return PickupDecision.Leave;
        }
        if (Hunt is { On: true } && Wishes?.For(item) is null && OnlySells(item, player, equipped) && LeavesToSell(item, inventory))
            return PickupDecision.Leave;
        // (Gold farming: plain weapons and armour too, they sell.)
        if (noPotions && item.Quality is ItemQuality.Normal or ItemQuality.Superior && _items.SlotOf(item) != GearSlot.None
            && InventoryRoom.FitsKeepingReserve(inventory.Items, item.Info?.InventoryWidth ?? 1, item.Info?.InventoryHeight ?? 1))
            return PickupDecision.Take;
        if (KeepPolicy.IsLooseScroll(item, inventory.Items.Where(i => i.Location == ItemLocation.Inventory), full: true))
            return PickupDecision.Leave;
        // Always a free 2 by 4 block left for a really big item or a treasure (InventoryRoom.FitsFind; the next town visit
        // makes it again, see InventoryPacker.KeepReserveAsync). (A small one, 2 cells or fewer, such as a charm: also when the
        // block is already gone. A small charm with 8 cells free sent them to town mid-Countess.)
        var fits = InventoryRoom.FitsFind(inventory.Items, item, valuable: false);
        if (item.IsPotion)
        {
            // Healing and mana potions for the belt only (the user's rule: the character relies on the belt, which every town visit
            // fills, and the inventory is for loot). A potion picked up goes into the belt by itself: into a column of its
            // kind with room, else into an empty column. One is left lying when the belt has neither, or when it would take
            // a column beyond its kind's in the layout: a belt all mana left nothing to heal with at the Countess, and one
            // all healing had the Chaos Sanctuary fought at 0 to 10% mana.
            var belt = inventory.Belt;
            var kind = item.IsManaPotion ? PotionType.Mana : PotionType.Healing;
            var columns = Enumerable.Range(0, 4).Select(c => belt.Items.Where(i => i.Position.X % 4 == c).ToList()).ToList();
            var ofKind = columns.Where(column => column.Count > 0 && InventoryRoom.FitsColumn(column[0], kind)).ToList();
            var roomInKind = ofKind.Any(column => column.Count < belt.Rows);
            var emptyColumn = columns.Any(column => column.Count == 0);
            // (Not one that gives less than half of the strongest of its kind the character carries: a Healing Potion picked up in Hell
            // went into a column above the Super ones the character buys, and with the Supers given to the mercenary, the best the character could
            // drink gave 15 a second when the character needed 112; the character died, run2946 00:42:55.)
            if (!item.IsRejuvenationPotion && Potions.AmountOf(item.Class) is { } gives
                && belt.Items.Concat(inventory.Items.Where(i => i.Location == ItemLocation.Inventory))
                    .Where(i => i.IsPotion && !i.IsRejuvenationPotion && i.IsManaPotion == item.IsManaPotion)
                    .Select(i => Potions.AmountOf(i.Class) ?? 0).DefaultIfEmpty(0).Max() is var strongest && gives < strongest / 2)
                return PickupDecision.Of(false);
            if (!item.IsRejuvenationPotion)
                return PickupDecision.Of(roomInKind || (emptyColumn && ofKind.Count < _restock.BeltLayout().Count(t => t == kind)));
            // A rejuvenation (no vendor sells it) also waits in the inventory, up to the number carried, for a place in the
            // belt; it is never drunk from there.
            return PickupDecision.Of(emptyColumn || columns.Any(column => column.Count > 0 && column.Count < belt.Rows && column[0].IsRejuvenationPotion)
                   || (fits && !noPotions && inventory.Items.Count(i => i.Location == ItemLocation.Inventory && i.IsRejuvenationPotion) < RejuvenationsWaiting));
        }

        // A valuable item that fits only into the 2 by 4 block kept free: taken (the next town visit makes the block
        // again). A trip to town to sell only once the inventory is really full.
        // (A runeword's base too: a plain 4-socket polearm for the mercenary's Insight was left lying for want of room.)
        var valuable = item.Quality is ItemQuality.Magic or ItemQuality.Rare or ItemQuality.Set or ItemQuality.Unique or ItemQuality.Crafted || _items.IsBase(item)
            // (A quest item, a rune, gear for the mercenary: not left for want of room either. Keys, scrolls and the low gems are.)
            || (!WantedGuard.GivesWay(item) && Wishes?.For(item) is not null);
        if (!fits && valuable && InventoryRoom.FitsFind(inventory.Items, item, valuable))
            return PickupDecision.Take;

        // A valuable item with no room for it: to town to sell (by town portal), once in a while (the TownTripCheck's).
        if (!fits && valuable)
            return PickupDecision.NeedsRoom;

        return PickupDecision.Of(fits);
    }
}
