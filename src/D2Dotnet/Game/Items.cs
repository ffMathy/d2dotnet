using D2Dotnet.Data;

namespace D2Dotnet.Game;

/// <summary>An item's quality, numbered as the game numbers them.</summary>
public enum ItemQuality
{
    /// <summary>Low quality (cracked, damaged...).</summary>
    LowQuality = 0x01,

    /// <summary>Normal.</summary>
    Normal = 0x02,

    /// <summary>Superior.</summary>
    Superior = 0x03,

    /// <summary>Magic.</summary>
    Magic = 0x04,

    /// <summary>Set item.</summary>
    Set = 0x05,

    /// <summary>Rare.</summary>
    Rare = 0x06,

    /// <summary>Unique.</summary>
    Unique = 0x07,

    /// <summary>Crafted.</summary>
    Crafted = 0x08,
}

/// <summary>Normal, exceptional or elite: which of its base item's three versions an item is.</summary>
public enum ItemTier
{
    /// <summary>The normal version.</summary>
    Normal = 0,

    /// <summary>The exceptional version.</summary>
    Exceptional = 1,

    /// <summary>The elite version.</summary>
    Elite = 2,
}

/// <summary>Where an item is.</summary>
public enum ItemLocation
{
    /// <summary>In the main player's inventory.</summary>
    Inventory,

    /// <summary>Equipped by the main player.</summary>
    Equipped,

    /// <summary>In the main player's belt (see <see cref="Inventory.Belt"/>).</summary>
    Belt,

    /// <summary>On the ground (or dropping to it).</summary>
    Ground,

    /// <summary>On the mouse cursor.</summary>
    Cursor,

    /// <summary>Socketed into another item.</summary>
    Socket,

    /// <summary>In the main player's personal stash tab.</summary>
    Stash,

    /// <summary>In one of the shared stash tabs (<see cref="Item.Page"/> 1 to 3).</summary>
    SharedStash,

    /// <summary>For sale at a vendor.</summary>
    Vendor,

    /// <summary>
    /// Worn by the main player's mercenary (its <see cref="Item.Position"/> X is the body location: 1 head, 3 torso, 4 the
    /// weapon hand, 5 the shield hand).
    /// </summary>
    Mercenary,

    /// <summary>
    /// In the stash's gems, materials or runes tab (Reign of the Warlock), where each kind stacks in its own slot: the
    /// stack is listed once per item it holds, every copy with the stack's unit id (a click on the slot takes one out,
    /// as a new unit).
    /// </summary>
    StackedStash,

    /// <summary>In the main player's Horadric Cube (inventory page 3; its <see cref="Item.Position"/> is the cell in its 3 by 4 grid).</summary>
    Cube,
}

/// <summary>A kind of potion that goes in the belt.</summary>
public enum PotionType
{
    /// <summary>Healing potions (item type <c>hpot</c>).</summary>
    Healing,

    /// <summary>Mana potions (item type <c>mpot</c>).</summary>
    Mana,

    /// <summary>Rejuvenation potions (item type <c>rpot</c>).</summary>
    Rejuvenation,

    /// <summary>Antidote potions (item type <c>apot</c>): cure poison and resist it for a while.</summary>
    Antidote,

    /// <summary>Thawing potions (item type <c>wpot</c>): thaw a frozen character and resist cold for a while.</summary>
    Thawing,

    /// <summary>Stamina potions (item type <c>spot</c>): all stamina at once, and none lost for 30 seconds.</summary>
    Stamina,
}

/// <summary>An item unit.</summary>
public sealed record Item
{
    /// <summary>The unit id.</summary>
    public UnitId Id { get; init; }

    /// <summary>The base item (its row across weapons.txt, armor.txt and misc.txt).</summary>
    public ItemId Class { get; init; }

    /// <summary>The base item's row from the game data; null when the game data has no such row.</summary>
    public ItemInfo? Info { get; init; }

    /// <summary>The quality.</summary>
    public ItemQuality Quality { get; init; }

    /// <summary>
    /// The position: the cell of the inventory, stash or belt (in the belt, X is the column and Y the row, 0 at the
    /// bottom), or the world position on the ground.
    /// </summary>
    public Point Position { get; init; }

    /// <summary>Where the item is.</summary>
    public ItemLocation Location { get; init; }

    /// <summary>
    /// Whether the item, on the ground, is still dropping to it (the game's item mode 5, out of a chest or a monster): it
    /// can be picked up once it lies (mode 3).
    /// </summary>
    public bool IsDropping { get; init; }

    /// <summary>
    /// For <see cref="ItemLocation.SharedStash"/> the shared stash tab, 1 to 3; for <see cref="ItemLocation.Stash"/> and
    /// <see cref="ItemLocation.Inventory"/> 0; otherwise the inventory page byte the game stores.
    /// </summary>
    public byte Page { get; init; }

    /// <summary>True for an ethereal item.</summary>
    public bool IsEthereal { get; init; }

    /// <summary>True for an item that bears a character's name (Anya's personalizing).</summary>
    public bool IsPersonalized { get; init; }

    /// <summary>True for an identified item.</summary>
    public bool IsIdentified { get; init; }

    /// <summary>
    /// True for a broken item (no durability left: it does nothing worn until repaired). The game drops a stat that is
    /// 0, so a broken item's durability does not read at all; this is the item's own flag (0x100).
    /// </summary>
    public bool IsBroken { get; init; }

    /// <summary>
    /// For a set or unique item, its row index in setitems.txt or uniqueitems.txt (see
    /// <see cref="Data.GameDatabase.SetItems"/>, <see cref="Data.GameDatabase.UniqueItems"/>); otherwise meaningless.
    /// </summary>
    public int FileIndex { get; init; }

    /// <summary>True for a runeword.</summary>
    public bool IsRuneword { get; init; }

    /// <summary>
    /// True for an item with sockets (its flag 0x800), filled or not; the number is the <see cref="StatId.NumSockets"/>
    /// stat, which a carried item does not always show.
    /// </summary>
    public bool IsSocketed { get; init; }

    /// <summary>True when the mouse is over the item.</summary>
    public bool IsHovered { get; init; }

    /// <summary>The item's stats, modifiers included.</summary>
    public StatList Stats { get; init; } = StatList.Empty;

    /// <summary>The item's base stats.</summary>
    public StatList BaseStats { get; init; } = StatList.Empty;

    /// <summary>
    /// The stats whose number in <see cref="Stats"/> is rescaled with a loss, as the game stores them: what a character
    /// level gives in eighths (halves for attack rating; life and mana 256 times as fine), cold and poison lengths in
    /// frames (25 a second), the replenish rates. Empty when the item has none, or was read before they were kept.
    /// </summary>
    public StatList RawStats { get; init; } = StatList.Empty;

    /// <summary>For an item in a socket (<see cref="ItemLocation.Socket"/>), the item it sits in; null when that is not known.</summary>
    public UnitId? SocketedIn { get; init; }

    /// <summary>The affixes that name a magic, rare or crafted item, as its data numbers them; null when it has none.</summary>
    public ItemAffixes? Affixes { get; init; }

    /// <summary>The value of a stat from <see cref="Stats"/>, else from <see cref="BaseStats"/>; null when neither has it.</summary>
    public int? GetStat(StatId id, ushort layer = 0) => Stats.GetValue(id, layer) ?? BaseStats.GetValue(id, layer);

    /// <summary>The base item's type code (see <see cref="ItemTypeCode"/>), or null when <see cref="Info"/> is unknown.</summary>
    public string? TypeCode => Info?.Type;

    /// <summary>
    /// Normal, exceptional or elite, from the base item's tier codes; null for base items without tier codes (misc.txt
    /// items) or when <see cref="Info"/> is unknown.
    /// </summary>
    public ItemTier? Tier => Info is not { NormalCode.Length: > 0 } info ? null
        : info.Code == info.UltraCode ? ItemTier.Elite
        : info.Code == info.UberCode ? ItemTier.Exceptional
        : ItemTier.Normal;

    /// <summary>True when the base item's type is exactly <paramref name="typeCode"/> (parent types are not considered).</summary>
    public bool IsType(string typeCode) => string.Equals(TypeCode, typeCode, StringComparison.Ordinal);

    /// <summary>A healing potion.</summary>
    public bool IsHealingPotion => IsType(ItemTypeCode.HealingPotion);

    /// <summary>An antidote potion (not one of <see cref="IsPotion"/>, which are the belt's).</summary>
    public bool IsAntidotePotion => IsType(ItemTypeCode.AntidotePotion);

    /// <summary>A thawing potion (not one of <see cref="IsPotion"/>, which are the belt's).</summary>
    public bool IsThawingPotion => IsType(ItemTypeCode.ThawingPotion);

    /// <summary>A stamina potion (not one of <see cref="IsPotion"/>, which are the belt's).</summary>
    public bool IsStaminaPotion => IsType(ItemTypeCode.StaminaPotion);

    /// <summary>A chipped gem (misc.txt type2 <c>gem0</c>): the Horadric Cube makes a rejuvenation potion with one.</summary>
    public bool IsChippedGem => Class is ItemId.ChippedAmethyst or ItemId.ChippedTopaz or ItemId.ChippedSapphire
        or ItemId.ChippedEmerald or ItemId.ChippedRuby or ItemId.ChippedDiamond or ItemId.ChippedSkull;

    /// <summary>A standard gem (type2 <c>gem2</c>): the Horadric Cube makes a full rejuvenation potion with one.</summary>
    public bool IsStandardGem => Class is ItemId.Amethyst or ItemId.Topaz or ItemId.Sapphire or ItemId.Emerald
        or ItemId.Ruby or ItemId.Diamond or ItemId.Skull;

    /// <summary>A mana potion.</summary>
    public bool IsManaPotion => IsType(ItemTypeCode.ManaPotion);

    /// <summary>A rejuvenation potion.</summary>
    public bool IsRejuvenationPotion => IsType(ItemTypeCode.RejuvPotion);

    /// <summary>A healing, mana or rejuvenation potion.</summary>
    public bool IsPotion => IsHealingPotion || IsManaPotion || IsRejuvenationPotion;

    /// <summary>
    /// True for what the character has to use: in their bag, their own stash or its stacks, or on the shared stash's pages (offline, all
    /// of the account's characters reach those). Not what the character wears, their belt, a shop's or the ground's.
    /// </summary>
    public bool IsOwned => Location is ItemLocation.Inventory or ItemLocation.Stash or ItemLocation.StackedStash or ItemLocation.SharedStash;

    /// <summary>A quest item: item type <c>ques</c>, or the <c>quest</c> column set (the Staff of Kings is a staff).</summary>
    public bool IsQuestItem => IsType(ItemTypeCode.Quest) || Info is { IsQuest: true };

    /// <summary>
    /// True for a quest-type item that belongs to no quest (misc.txt's <c>quest</c> column empty): the Pandemonium keys,
    /// organs, essences and Token of Absolution, the Standard of Heroes, the worldstone shards. Kept like a quest item, but in
    /// the stash, not the bag.
    /// </summary>
    public bool IsCollectible => IsType(ItemTypeCode.Quest) && Info is { IsQuest: false };

    /// <summary>True when the item is a potion of <paramref name="type"/>.</summary>
    public bool IsPotionOf(PotionType type) => type switch
    {
        PotionType.Healing => IsHealingPotion,
        PotionType.Mana => IsManaPotion,
        PotionType.Rejuvenation => IsRejuvenationPotion,
        PotionType.Antidote => IsAntidotePotion,
        PotionType.Thawing => IsThawingPotion,
        PotionType.Stamina => IsStaminaPotion,
        _ => false,
    };
}

/// <summary>
/// The affixes of a magic, rare or crafted item, by the numbers its data holds (0 is none). What they name is
/// <see cref="Data.ItemNames"/>'s to say, which believes a number only when the item has what the affix gives.
/// </summary>
/// <param name="RarePrefix">The first word of a rare or crafted item's name ("Storm").</param>
/// <param name="RareSuffix">The second word of a rare or crafted item's name ("Loop").</param>
/// <param name="MagicPrefix">A magic item's prefix ("Shimmering").</param>
/// <param name="MagicSuffix">A magic item's suffix ("of Health").</param>
public sealed record ItemAffixes(int RarePrefix, int RareSuffix, int MagicPrefix, int MagicSuffix)
{
    /// <summary>The further prefixes and suffixes of a rare or crafted item (two of each at the most), by their numbers; none on a magic item.</summary>
    public IReadOnlyList<int> More { get; init; } = [];
}

/// <summary>The equipped belt and the items in it.</summary>
public sealed record Belt
{
    /// <summary>The items in the belt.</summary>
    public IReadOnlyList<Item> Items { get; init; } = [];

    /// <summary>The equipped belt's base item, or null without a belt.</summary>
    public ItemId? Equipped { get; init; }

    /// <summary>The belt's rows: 1 without a belt, 2 for a sash or light belt, 3 for a belt or heavy belt, else 4.</summary>
    public int Rows => Equipped switch
    {
        null => 1,
        ItemId.Sash or ItemId.LightBelt => 2,
        ItemId.Belt or ItemId.HeavyBelt => 3,
        _ => 4,
    };

    /// <summary>The first potion of <paramref name="type"/> in the bottom row (row 0, columns 0 to 3), or null.</summary>
    public Item? FindPotion(PotionType type) =>
        Items.FirstOrDefault(i => i.IsPotionOf(type) && i.Position.Y == 0 && i.Position.X is >= 0 and <= 3);

    /// <summary>
    /// The smallest (minor before light before greater...) or, with <paramref name="largest"/>, the largest potion of
    /// <paramref name="type"/> in the bottom row, or null.
    /// </summary>
    public Item? FindPotion(PotionType type, bool largest)
    {
        var row = Items.Where(i => i.IsPotionOf(type) && i.Position.Y == 0 && i.Position.X is >= 0 and <= 3);
        return largest ? row.MaxBy(i => i.Class) : row.MinBy(i => i.Class);
    }
}

/// <summary>The main player's items, the items around it, and its gold.</summary>
public sealed record Inventory
{
    /// <summary>
    /// Every known item except the belt's: equipped, inventory, stashes, cursor, sockets, vendors and the ground; nearest
    /// to the main player first.
    /// </summary>
    public IReadOnlyList<Item> Items { get; init; } = [];

    /// <summary>The belt.</summary>
    public Belt Belt { get; init; } = new();

    /// <summary>The gold in the inventory.</summary>
    public int Gold { get; init; }

    /// <summary>The pages the shared stash has: three, or (the game of late 2026) five.</summary>
    public int SharedStashPages { get; init; } = 3;

    /// <summary>The gold in each stash tab: the personal tab, then each page of the shared one.</summary>
    public IReadOnlyList<int> StashGold { get; init; } = [0, 0, 0, 0];

    /// <summary>
    /// Whether <paramref name="item"/> is a quest item of a kind the character already holds one of (in the bag, the belt,
    /// the stash, the cube, on the cursor or worn): the game gives no second, so one lying on the ground cannot be picked up.
    /// </summary>
    /// <param name="item">An item, most often one on the ground.</param>
    // (Brakka clicked a second Wirt's Leg nine times at Wirt's body in every Tristram game, run3661 21:04:56-21:05:01,
    // 19 December 2026: the game refused each, their own leg in their bag.)
    public bool HoldsAnother(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!item.IsQuestItem)
            return false;
        foreach (var it in Items)
        {
            if (it.Class == item.Class && it.Id != item.Id
                && it.Location is ItemLocation.Inventory or ItemLocation.Belt or ItemLocation.Stash or ItemLocation.SharedStash
                    or ItemLocation.StackedStash or ItemLocation.Cube or ItemLocation.Cursor or ItemLocation.Equipped)
                return true;
        }

        return false;
    }

    /// <summary>
    /// The first item of base item <paramref name="item"/> in one of <paramref name="locations"/>, or anywhere when none are
    /// given; null when there is none.
    /// </summary>
    public Item? Find(ItemId item, params ReadOnlySpan<ItemLocation> locations)
    {
        foreach (var it in Items)
        {
            if (it.Class == item && (locations.IsEmpty || locations.Contains(it.Location)))
                return it;
        }

        return null;
    }

    /// <summary>The items in any of <paramref name="locations"/>, in <see cref="Items"/> order, each once.</summary>
    public IReadOnlyList<Item> InLocation(params ReadOnlySpan<ItemLocation> locations)
    {
        var result = new List<Item>();
        foreach (var it in Items)
        {
            if (locations.Contains(it.Location))
                result.Add(it);
        }

        return result;
    }
}
