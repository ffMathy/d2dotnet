using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;

/// <summary>Where an item is worn.</summary>
internal enum Slot
{
    None, Head, Neck, Torso, Weapon, Shield, Ring, Belt, Feet, Gloves,
}

/// <summary>
/// What the bot thinks of items: which slot an item is for, whether the character can wear it, how good it is for the
/// class, and what to pick up and keep.
/// </summary>
internal sealed class ItemRules(GameDatabase data)
{
    /// <summary>Total gold (carried and stashed) below which the bot picks up and sells magic items.</summary>
    public const int SellingBelowGold = 100_000;

    // itemtypes.txt codes, the most specific first where one is a kind of another.
    private static readonly (string Type, Slot Slot)[] SlotTypes =
    [
        ("helm", Slot.Head), ("circ", Slot.Head), ("tors", Slot.Torso), ("shie", Slot.Shield), ("glov", Slot.Gloves),
        ("boot", Slot.Feet), ("belt", Slot.Belt), ("amul", Slot.Neck), ("ring", Slot.Ring), ("weap", Slot.Weapon),
    ];

    /// <summary>The slot an item is worn in; <see cref="Slot.None"/> for potions, scrolls, gems, charms...</summary>
    public Slot SlotOf(Item item)
    {
        if (item.TypeCode is not { } type)
            return Slot.None;
        foreach (var (code, slot) in SlotTypes)
        {
            if (data.IsItemType(type, code))
                return slot;
        }

        return Slot.None;
    }

    /// <summary>True when the character meets the item's level, strength and dexterity (the base item's; magic changes to them are not counted).</summary>
    public bool CanWear(MainPlayer player, Item item) =>
        item.Info is { } info
        && IsForClass(item, player.Class)
        && player.Level >= info.RequiredLevel
        && (player.BaseStats.GetValue(StatId.Strength) ?? 0) >= info.RequiredStrength
        && (player.BaseStats.GetValue(StatId.Dexterity) ?? 0) >= info.RequiredDexterity;

    // itemtypes.txt class codes.
    private static readonly Dictionary<CharacterClass, string> ClassCodes = new()
    {
        [CharacterClass.Amazon] = "ama", [CharacterClass.Sorceress] = "sor", [CharacterClass.Necromancer] = "nec",
        [CharacterClass.Paladin] = "pal", [CharacterClass.Barbarian] = "bar", [CharacterClass.Druid] = "dru",
        [CharacterClass.Assassin] = "ass", [CharacterClass.Warlock] = "war",
    };

    /// <summary>True when the class may use the item: it has no class of its own (a Wolf Head is for druids only).</summary>
    public bool IsForClass(Item item, CharacterClass characterClass) =>
        item.TypeCode is not { } type || data.ClassOf(type) is var only && (only.Length == 0 || ClassCodes.GetValueOrDefault(characterClass) == only);

    /// <summary>
    /// How good the item is for the class, from its stats (null while it is not identified, when its magic is unknown).
    /// Casters weigh skills, cast rate, life, mana and resistances; the others damage and defense more.
    /// </summary>
    public double? Score(Item item, CharacterClass characterClass)
    {
        if (!item.IsIdentified && item.Quality is ItemQuality.Magic or ItemQuality.Rare or ItemQuality.Set or ItemQuality.Unique)
            return null;
        // Broken (no durability left: the stat is gone): worth nothing worn, so anything for the slot replaces it.
        if (IsBroken(item))
            return 0;
        var caster = characterClass is CharacterClass.Sorceress or CharacterClass.Necromancer or CharacterClass.Warlock;
        double Stat(StatId id) => item.GetStat(id) ?? 0;
        // Life and mana bonuses on items are kept in 1/256 points.
        double Points(StatId id) => Math.Abs(Stat(id)) >= 256 ? Stat(id) / 256 : Stat(id);

        var score = 0.0;
        score += Stat(StatId.AllSkills) * 40;
        score += item.Stats.Where(s => s.Id == StatId.AddClassSkills && s.Layer == (ushort)characterClass).Sum(s => s.Value) * 40;
        score += item.Stats.Where(s => s.Id == StatId.AddSkillTab).Sum(s => s.Value) * 15;
        score += item.Stats.Where(s => s.Id == StatId.SingleSkill).Sum(s => s.Value) * 6;
        score += Stat(StatId.FasterCastRate) * (caster ? 1.5 : 0.2);
        score += Points(StatId.MaxLife) * 1.0 + Points(StatId.MaxMana) * (caster ? 0.8 : 0.3);
        score += (Stat(StatId.FireResist) + Stat(StatId.ColdResist) + Stat(StatId.LightningResist)) * 0.8 + Stat(StatId.PoisonResist) * 0.4;
        score += (Stat(StatId.Strength) + Stat(StatId.Dexterity) + Stat(StatId.Vitality)) * 1.5 + Stat(StatId.Energy) * (caster ? 1.0 : 0.3);
        score += Stat(StatId.FasterRunWalk) * 0.5 + Stat(StatId.FasterHitRecovery) * 0.4 + Stat(StatId.MagicFind) * 0.3;
        score += (Stat(StatId.LifeSteal) + Stat(StatId.ManaSteal)) * (caster ? 0.2 : 2);
        score += Stat(StatId.Defense) * (caster ? 0.15 : 0.3) + Stat(StatId.EnhancedDefense) * 0.05;

        // A runeword was made to be worn (not all its stats are read: Leaf, made, was not taken for an upgrade).
        if (item.IsRuneword)
            score += 100;

        // A belt's rows hold potions: worth more than its defense (a Sash 2, a Belt 3, a Plated Belt 4).
        if (SlotOf(item) == Slot.Belt)
            score += new Belt { Equipped = item.Class }.Rows * 10;

        if (item.Info is { } info)
        {
            var damage = info.IsTwoHanded ? (info.TwoHandedMinDamage + info.TwoHandedMaxDamage) / 2.0 : (info.MinDamage + info.MaxDamage) / 2.0;
            damage *= 1 + Stat(StatId.EnhancedDamage) / 100;
            score += damage * (caster ? 0.2 : 2);
            score += (info.MinDefense + info.MaxDefense) / 2.0 * (caster ? 0.1 : 0.25);
        }

        return score;
    }

    /// <summary>True when the item wears out and has no durability left (a broken item does nothing worn).</summary>
    public static bool IsBroken(Item item) =>
        (item.GetStat(StatId.MaxDurability) ?? 0) > 0 && (item.GetStat(StatId.Durability) ?? 0) == 0;

    /// <summary>True for items picked up and kept whatever they are worth: gold, potions, the Identify and Town Portal scrolls.</summary>
    public static bool IsSupply(Item item) =>
        item.Class is ItemId.Gold or ItemId.ScrollOfIdentify or ItemId.ScrollOfTownPortal || item.IsPotion
        // Chipped and standard gems: with 3 healing and 3 mana potions, a (full) rejuvenation in the Horadric Cube.
        || item.IsChippedGem || item.IsStandardGem;

    /// <summary>The tome a scroll goes into (Identify, Town Portal), or null for anything else.</summary>
    public static ItemId? TomeOf(Item item) => item.Class switch
    {
        ItemId.ScrollOfIdentify => ItemId.TomeOfIdentify,
        ItemId.ScrollOfTownPortal => ItemId.TomeOfTownPortal,
        _ => null,
    };

    /// <summary>
    /// True for a scroll whose tome is carried (<paramref name="full"/>: and holds its 20): a picked-up scroll goes into
    /// a tome with room by itself, so a loose one only takes a cell (ten of them filled a quarter of the inventory).
    /// </summary>
    public static bool IsLooseScroll(Item item, IEnumerable<Item> carried, bool full) =>
        TomeOf(item) is { } tome && carried.Any(t => t.Class == tome && (!full || (t.GetStat(StatId.Quantity) ?? 0) >= 20));

    /// <summary>True for items the bot never sells: tomes, quest items, keys, antidotes and thawing potions.</summary>
    public static bool IsKept(Item item) =>
        item.Class is ItemId.TomeOfIdentify or ItemId.TomeOfTownPortal or ItemId.Key or ItemId.HoradricCube || item.IsQuestItem
        || item.IsAntidotePotion || item.IsThawingPotion || item.IsChippedGem || item.IsStandardGem || IsTreasure(item) || IsRune(item)
        // (A Leaf base: the one bought was sold for 589 at the next town visit, and another bought. A runeword: Leaf,
        // made, was sold nine seconds later for 5,000 at Charsi, and the Countess runs began again.)
        || LeafQuest.IsBase(item) || item.IsRuneword;

    /// <summary>
    /// A unique or set item: never sold or dropped; worn, given to the mercenary, or kept in the stash until it is of use
    /// (see <see cref="StashPanel"/>).
    /// </summary>
    public static bool IsTreasure(Item item) => item.Quality is ItemQuality.Unique or ItemQuality.Set;

    /// <summary>A rune: always picked up and kept (runewords: Tir and Ral for a Sorceress's Leaf).</summary>
    public static bool IsRune(Item item) => item.Class is >= ItemId.ElRune and <= ItemId.ZodRune;

    /// <summary>
    /// True when the item on the ground is worth picking up: supplies; magic, rare, set and unique items while gold is
    /// below <see cref="SellingBelowGold"/> (to sell, or to wear); and a plain item only when it would be worn.
    /// </summary>
    public bool IsWorthPickingUp(Item item, MainPlayer player, IReadOnlyList<Item> equipped, int totalGold,
        Monster? mercenary = null, IReadOnlyList<Item>? mercenaryWears = null)
    {
        // (Keys always: locked chests hold the better loot.)
        if (IsSupply(item) || item.IsQuestItem || IsTreasure(item) || IsRune(item) || item.Class == ItemId.Key)
            return true;
        // What the mercenary would wear instead of its own (a better polearm, helm or armour for an Act 2 guard), when it
        // is no use to the player.
        var forMercenary = mercenary is not null && IsMercenaryUpgrade(item, mercenary, mercenaryWears ?? []);
        // Unidentified, its magic unknown (no score, so never an upgrade): one she could wear is taken to be identified
        // (with 100,000 gold she took no magic item at all, and her empty gloves, belt and boots stayed empty).
        if (!item.IsIdentified && SlotOf(item) != Slot.None && CanWear(player, item))
            return true;
        if (item.Quality is ItemQuality.Magic or ItemQuality.Rare or ItemQuality.Set or ItemQuality.Unique)
            return totalGold < SellingBelowGold || IsUpgrade(item, player, equipped) || forMercenary
                   || (mercenary is not null && !item.IsIdentified && MercenarySlotOf(item, mercenary.Class) != Slot.None);
        return IsUpgrade(item, player, equipped) || forMercenary;
    }

    // ---- The mercenary ----

    // The weapons each hireling uses (itemtypes.txt codes): the Act 1 rogue bows, the Act 2 guard polearms and spears,
    // the Act 3 iron wolf swords (and a shield), the Act 5 barbarian swords. All wear helms and body armour.
    private static readonly Dictionary<MonsterId, string[]> MercenaryWeapons = new()
    {
        [MonsterId.Rogue2] = ["bow"],
        [MonsterId.Guard] = ["pole", "spea"],
        [MonsterId.IronWolf] = ["swor"],
        [MonsterId.Act5Hireling1Hand] = ["swor"],
        [MonsterId.Act5Hireling2Hand] = ["swor"],
    };

    /// <summary>The mercenary's slot for the item (head, torso, weapon, the iron wolf's shield), or none when it cannot use it.</summary>
    public Slot MercenarySlotOf(Item item, MonsterId mercenary)
    {
        if (item.TypeCode is not { } type || data.ClassOf(type).Length > 0)
            return Slot.None; // class items (a Wolf Head, a wand...) are the players'
        if (data.IsItemType(type, "helm") || data.IsItemType(type, "circ"))
            return Slot.Head;
        if (data.IsItemType(type, "tors"))
            return Slot.Torso;
        if (MercenaryWeapons.TryGetValue(mercenary, out var weapons) && weapons.Any(w => data.IsItemType(type, w)))
            return Slot.Weapon;
        return mercenary == MonsterId.IronWolf && data.IsItemType(type, "shie") ? Slot.Shield : Slot.None;
    }

    /// <summary>
    /// True when the mercenary meets the item's level, strength and dexterity (its own stats; a stat the game does not
    /// show for it counts as met, the game then says no).
    /// </summary>
    public static bool MercenaryCanWear(Monster mercenary, Item item) =>
        item.Info is { } info
        && (mercenary.GetStat(StatId.Level) ?? int.MaxValue) >= info.RequiredLevel
        && (mercenary.GetStat(StatId.Strength) ?? int.MaxValue) >= info.RequiredStrength
        && (mercenary.GetStat(StatId.Dexterity) ?? int.MaxValue) >= info.RequiredDexterity;

    /// <summary>How good the item is for a mercenary: a fighter's weighing (damage, defence, life, resistances, leech).</summary>
    public double? MercenaryScore(Item item) => Score(item, CharacterClass.Barbarian);

    /// <summary>
    /// True when the mercenary can use and wear the item (identified) and it scores better than what it wears in that
    /// slot (anything beats an empty one).
    /// </summary>
    public bool IsMercenaryUpgrade(Item item, Monster mercenary, IReadOnlyList<Item> mercenaryWears)
    {
        var slot = MercenarySlotOf(item, mercenary.Class);
        if (slot == Slot.None || !MercenaryCanWear(mercenary, item) || MercenaryScore(item) is not { } score)
            return false;
        var worn = mercenaryWears.Where(w => MercenarySlotOf(w, mercenary.Class) == slot).Select(w => MercenaryScore(w) ?? 0).ToList();
        return worn.Count == 0 || score > worn.Max() + 1;
    }

    /// <summary>True when the item (identified) can be worn and scores better than what is worn in its slot (the worse ring for a ring).</summary>
    public bool IsUpgrade(Item item, MainPlayer player, IReadOnlyList<Item> equipped)
    {
        var slot = SlotOf(item);
        if (slot == Slot.None || !CanWear(player, item) || Score(item, player.Class) is not { } score)
            return false;
        if (slot == Slot.Shield && equipped.Any(e => SlotOf(e) == Slot.Weapon && e.Info?.IsTwoHanded == true))
            return false;
        var worn = equipped.Where(e => SlotOf(e) == slot).Select(e => Score(e, player.Class) ?? 0).ToList();
        // Anything wearable beats an empty slot (a belt adds potion rows even with no magic on it).
        if (worn.Count == 0 || (slot == Slot.Ring && worn.Count < 2))
            return true;
        return score > worn.Min() + 1;
    }

    /// <summary>The worn item an upgrade replaces: the one in its slot (the worse ring), or null for an empty slot.</summary>
    public Item? Replaces(Item upgrade, MainPlayer player, IReadOnlyList<Item> equipped)
    {
        var slot = SlotOf(upgrade);
        var worn = equipped.Where(e => SlotOf(e) == slot).ToList();
        if (slot == Slot.Ring && worn.Count < 2)
            return null;
        return worn.MinBy(e => Score(e, player.Class) ?? 0);
    }

    /// <summary>
    /// True when a carried item is to be sold: not worn, not kept, not a supply, and not an upgrade (unidentified magic
    /// items wait for identifying).
    /// </summary>
    public bool IsToSell(Item item, MainPlayer player, IReadOnlyList<Item> equipped) =>
        item.Location == ItemLocation.Inventory && !IsKept(item) && !IsSupply(item) && item.Class != ItemId.Gold
        && (item.IsIdentified || item.Quality is not (ItemQuality.Magic or ItemQuality.Rare or ItemQuality.Set or ItemQuality.Unique))
        && !IsUpgrade(item, player, equipped)
        && !IsGoodCharm(item, player);

    /// <summary>True for a charm: its bonuses count while it is carried in the inventory.</summary>
    public bool IsCharm(Item item) => item.TypeCode is { } type && data.IsItemType(type, "char");

    /// <summary>
    /// True for an identified charm worth carrying for the class (life, resistances, skills... scoring 5 or more), kept
    /// instead of sold.
    /// </summary>
    public bool IsGoodCharm(Item item, MainPlayer player) => IsCharm(item) && Score(item, player.Class) >= 5;
}
