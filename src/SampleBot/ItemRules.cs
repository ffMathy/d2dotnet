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

    /// <summary>The Strength a clear upgrade kept out by Strength alone asked for (the most so far, this run).</summary>
    public int StrengthWanted { get; private set; }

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
    /// True for a base a runeword of the runes owned would make into a clear upgrade (set by the bot: see
    /// <see cref="Runewords"/>): picked up and kept, never sold.
    /// </summary>
    public Func<Item, bool>? IsRunewordBase { get; set; }

    private bool IsBase(Item item) =>
        item.Quality is ItemQuality.Normal or ItemQuality.Superior && !item.IsRuneword && IsRunewordBase?.Invoke(item) == true;

    /// <summary>The difficulty played (its resistance penalty makes resistances worth more).</summary>
    public Difficulty Difficulty { get; set; } = Difficulty.Normal;

    /// <summary>
    /// What the class wants from gear: the skills of its build (a level of its main attacks worth most), its spell
    /// element and skill pages, whether it casts. (The old weighing counted a +3 to any one skill, Ice Bolt too, and
    /// resistances past the cap as much as below it: three lightning rings looked better than a fire one.)
    /// </summary>
    public GearNeeds NeedsOf(CharacterClass characterClass)
    {
        var caster = characterClass is CharacterClass.Sorceress or CharacterClass.Necromancer or CharacterClass.Warlock;
        var skills = new Dictionary<SkillId, double>();
        if (CharacterBuild.ByClass.TryGetValue(characterClass, out var build))
        {
            var attacks = ClassCombat.AttackSkillsOf(characterClass);
            foreach (var (skill, level) in build.Skills)
            {
                // Its main attacks (maxed, cast all the time) most; a mastery or a maxed skill less; a one-point utility little.
                var weight = attacks.Contains(skill) && level >= 20 ? 12 : level >= 20 ? 6 : attacks.Contains(skill) ? 3 : 1;
                skills[skill] = Math.Max(skills.GetValueOrDefault(skill), weight);
            }
        }

        // The skill pages of the build's maxed skills (skilldesc.txt SkillPage), as the game numbers them: class × 3 + page − 1.
        var tabs = new Dictionary<int, double>();
        foreach (var (skill, weight) in skills.Where(s => s.Value >= 6))
        {
            if (data.Skills.Find(skill) is { } info && data.SkillDescriptions.Find(info.Description) is { Page: > 0 } description)
            {
                var tab = (int)characterClass * 3 + description.Page - 1;
                tabs[tab] = tabs.GetValueOrDefault(tab) + weight;
            }
        }

        return new GearNeeds
        {
            Class = characterClass,
            Caster = caster,
            Skills = skills,
            SkillTabs = tabs,
            SpellElement = characterClass == CharacterClass.Sorceress ? Element.Fire : null,
            // (Her fire page: +3 to Fire Skills on Leaf counted for Teleport and Charged Bolt too.)
            ElementSkills = characterClass == CharacterClass.Sorceress ? tabs.GetValueOrDefault((int)characterClass * 3) : 0,
            Difficulty = Difficulty,
            LifePerVitality = characterClass is CharacterClass.Barbarian or CharacterClass.Paladin or CharacterClass.Druid ? 3 : 2,
            ManaPerEnergy = characterClass is CharacterClass.Sorceress or CharacterClass.Necromancer or CharacterClass.Druid ? 2 : 1.5,
        };
    }

    private readonly Dictionary<(CharacterClass, Difficulty), GearNeeds> _needs = [];

    private GearNeeds Needs(CharacterClass characterClass) =>
        _needs.TryGetValue((characterClass, Difficulty), out var needs) ? needs : _needs[(characterClass, Difficulty)] = NeedsOf(characterClass);

    /// <summary>
    /// How good the item is for the class on its own (null while it is not identified, when its magic is unknown):
    /// <see cref="GearValue"/>, with a belt's potion rows and a runeword on top. Comparing with what is worn goes
    /// through <see cref="Gain"/>, which counts resistances over the whole set.
    /// </summary>
    public double? Score(Item item, CharacterClass characterClass)
    {
        if (!item.IsIdentified && item.Quality is ItemQuality.Magic or ItemQuality.Rare or ItemQuality.Set or ItemQuality.Unique)
            return null;
        // Broken (no durability left: the stat is gone): worth nothing worn, so anything for the slot replaces it.
        if (IsBroken(item))
            return 0;
        return GearValue.Alone(item, Needs(characterClass)) + Extra(item);
    }

    // What GearValue does not see: a belt's rows of potions, and a runeword (not all its stats are read).
    private double Extra(Item item)
    {
        var extra = 0.0;
        // (Leaf, made, was not taken for an upgrade while its stats went unread; they are read now: a little only.)
        if (item.IsRuneword)
            extra += 20;
        // A belt's rows hold potions: worth more than its defense (a Sash 2, a Belt 3, a Plated Belt 4).
        if (SlotOf(item) == Slot.Belt)
            extra += new Belt { Equipped = item.Class }.Rows * 10;
        return extra;
    }

    /// <summary>
    /// What wearing the item adds to what is worn (negative: worse): the set's value with it, in place of what it
    /// replaces (the worse ring; a two-handed weapon takes the shield off too), minus the set's value now. Null while
    /// the item is not identified.
    /// </summary>
    public double? Gain(Item item, MainPlayer player, IReadOnlyList<Item> equipped)
    {
        if (Score(item, player.Class) is null)
            return null;
        return GainOf([item], player, equipped);
    }

    /// <summary>
    /// The value of a worn set: <see cref="GearValue"/> over the items and the bonuses of the set items worn together
    /// (an item's own bonuses for the number of its set worn, the set's, and its full bonus), plus belts' rows and
    /// runewords. (Sigon's Guard, Wrap and Gage together give more than each alone.)
    /// </summary>
    public double ValueOf(IReadOnlyCollection<Item> worn, CharacterClass characterClass)
    {
        var items = worn.Where(e => !IsBroken(e)).ToList();
        var value = items.Sum(Extra);
        if (SetBonus(items) is { } bonus)
            items.Add(bonus);
        return GearValue.Of(items, Needs(characterClass)) + value;
    }

    /// <summary>The bonuses of the set items among the items, as one made-up item (null for none).</summary>
    public Item? SetBonus(IEnumerable<Item> items)
    {
        var properties = data.SetBonuses(items.Where(i => i.Quality == ItemQuality.Set && i.IsIdentified).Select(i => i.FileIndex));
        return properties.Count == 0 ? null : new Item { Id = new UnitId(0xFFFF_FFFE), IsIdentified = true, Stats = new StatList(data.StatsOf(properties)) };
    }

    /// <summary>
    /// What wearing the items together adds to what is worn (each in place of what is in its slot; a two-handed weapon
    /// takes the shield off; a shield cannot go with a two-handed weapon: null). Set bonuses count.
    /// </summary>
    public double? GainOf(IReadOnlyList<Item> incoming, MainPlayer player, IReadOnlyList<Item> equipped)
    {
        var after = equipped.ToList();
        foreach (var item in incoming)
        {
            var slot = SlotOf(item);
            if (slot == Slot.None)
                return null;
            if (slot == Slot.Weapon && item.Info?.IsTwoHanded == true)
                after.RemoveAll(e => SlotOf(e) == Slot.Shield);
            if (slot == Slot.Shield && after.Any(e => SlotOf(e) == Slot.Weapon && e.Info?.IsTwoHanded == true))
                return null;
            if (Replaces(item, player, after) is { } replaced)
                after.Remove(replaced);
            after.Add(item);
        }

        return ValueOf(after, player.Class) - ValueOf(equipped, player.Class);
    }

    /// <summary>
    /// Set items that are worth wearing together though not one by one (their bonuses together): the best group of
    /// the set items she owns and can wear (carried or stashed), for each set with two or more of its items at hand,
    /// whose gain together beats each one's alone by <paramref name="margin"/>. Empty for none.
    /// </summary>
    public IReadOnlyList<Item> SetGroup(MainPlayer player, IReadOnlyList<Item> equipped, IEnumerable<Item> owned, double margin = 8)
    {
        var candidates = owned.Where(i => i.Quality == ItemQuality.Set && i.IsIdentified && !equipped.Any(e => e.Id == i.Id)
                                          && SlotOf(i) != Slot.None && CanWear(player, i) && data.SetItems.Find(i.FileIndex) is not null).ToList();
        IReadOnlyList<Item> best = [];
        var bestGain = 0.0;
        foreach (var set in candidates.GroupBy(i => data.SetItems.Find(i.FileIndex)!.Set))
        {
            var worn = equipped.Count(e => e.Quality == ItemQuality.Set && data.SetItems.Find(e.FileIndex)?.Set == set.Key);
            var pieces = set.DistinctBy(i => i.FileIndex).Take(8).ToList();
            if (pieces.Count + worn < 2)
                continue;
            // Every group of the pieces (a set has at most six): one per slot, two rings at most.
            for (var mask = 1; mask < 1 << pieces.Count; mask++)
            {
                var group = pieces.Where((_, i) => (mask & (1 << i)) != 0).ToList();
                if (group.GroupBy(SlotOf).Any(g => g.Count() > (g.Key == Slot.Ring ? 2 : 1)))
                    continue;
                if (GainOf(group, player, equipped) is not { } gain)
                    continue;
                var alone = group.Max(i => GainOf([i], player, equipped) ?? double.MinValue);
                if (gain > bestGain && gain > alone + margin && gain > margin)
                    (best, bestGain) = (group, gain);
            }
        }

        return best;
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
        || item.IsAntidotePotion || item.IsThawingPotion || RuneUpgrades.IsGem(item.Class) || IsTreasure(item) || IsRune(item)
        // (A runeword: Leaf, made, was sold nine seconds later for 5,000 at Charsi. Bases for one are kept by the
        // runeword plans: IsRunewordBase.)
        || item.IsRuneword;

    /// <summary>
    /// A unique or set item: never sold or dropped; worn, given to the mercenary, or kept in the stash until it is of use
    /// (see <see cref="StashPanel"/>).
    /// </summary>
    public static bool IsTreasure(Item item) => item.Quality is ItemQuality.Unique or ItemQuality.Set;

    /// <summary>A rune: always picked up and kept (runewords: Tir and Ral for a Sorceress's Leaf).</summary>
    public static bool IsRune(Item item) => RunewordCatalog.IsRune(item); // (stage 12: the library's)

    /// <summary>
    /// True when the item on the ground is worth picking up: supplies; magic, rare, set and unique items while gold is
    /// below <see cref="SellingBelowGold"/> (to sell, or to wear); and a plain item only when it would be worn.
    /// </summary>
    /// <summary>The gold (carried and stashed) from which gold on the ground is left lying.</summary>
    public const int GoldEnough = 100_000;

    public bool IsWorthPickingUp(Item item, MainPlayer player, IReadOnlyList<Item> equipped, int totalGold,
        Monster? mercenary = null, IReadOnlyList<Item>? mercenaryWears = null)
    {
        // Gold only while she has less than 100,000 in all (each pile picked up is a detour; past that it buys nothing she
        // lacks).
        if (item.Class == ItemId.Gold)
            return totalGold < GoldEnough;
        // (Keys always: locked chests hold the better loot.)
        if (IsSupply(item) || item.IsQuestItem || IsTreasure(item) || IsRune(item) || item.Class == ItemId.Key)
            return true;
        // A base for a runeword her runes make (a 2-socket body armour for Stealth while she has Tal and Eth).
        if (IsBase(item))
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
    public double? MercenaryScore(Item item) =>
        Score(item, CharacterClass.Barbarian) is { } score
            // An aura he carries (Insight's Meditation: mana back for her, fast): a lot, by its level.
            ? score + item.Stats.Where(s => s.Id == StatId.Aura).Sum(s => s.Value) * 15
            : null;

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

    /// <summary>
    /// True when the item (identified) can be worn and the worn set is clearly better with it (<see cref="Gain"/> above
    /// <paramref name="margin"/>; an empty slot gains from anything wearable).
    /// </summary>
    public bool IsUpgrade(Item item, MainPlayer player, IReadOnlyList<Item> equipped, double margin = 1)
    {
        var slot = SlotOf(item);
        // Kept out by Strength alone, within 40 of hers (eight levels' points) and clearly better (8): Strength is raised
        // for it from then on ("enough Strength for the gear").
        if (slot != Slot.None && !CanWear(player, item) && item.Info is { } needs && IsForClass(item, player.Class)
            && player.Level >= needs.RequiredLevel && (player.BaseStats.GetValue(StatId.Dexterity) ?? 0) >= needs.RequiredDexterity
            && needs.RequiredStrength > StrengthWanted && needs.RequiredStrength - (player.BaseStats.GetValue(StatId.Strength) ?? 0) <= 40
            && Gain(item, player, equipped) is >= 8)
        {
            StrengthWanted = needs.RequiredStrength;
            Bot.Log($"Strength wanted: {needs.RequiredStrength} for a {item.Quality} {item.Class} (she has {player.BaseStats.GetValue(StatId.Strength) ?? 0}).");
        }

        if (slot == Slot.None || !CanWear(player, item) || Gain(item, player, equipped) is not { } gain)
            return false;
        if (slot == Slot.Shield && equipped.Any(e => SlotOf(e) == Slot.Weapon && e.Info?.IsTwoHanded == true))
            return false;
        var worn = equipped.Where(e => SlotOf(e) == slot).ToList();
        // Anything wearable beats an empty slot (a belt adds potion rows even with no magic on it).
        if (worn.Count == 0 || (slot == Slot.Ring && worn.Count < 2))
            return true;
        return gain > margin;
    }

    /// <summary>
    /// The worn item an upgrade replaces: the one in its slot (of two rings, the one whose loss costs the set least), or
    /// null for an empty slot.
    /// </summary>
    public Item? Replaces(Item upgrade, MainPlayer player, IReadOnlyList<Item> equipped)
    {
        var slot = SlotOf(upgrade);
        var worn = equipped.Where(e => SlotOf(e) == slot).ToList();
        if (worn.Count == 0 || (slot == Slot.Ring && worn.Count < 2))
            return null;
        if (worn.Count == 1)
            return worn[0];
        var needs = Needs(player.Class);
        var rest = equipped.Where(e => !IsBroken(e)).ToList();
        return worn.MaxBy(e => IsBroken(e) ? double.MaxValue : GearValue.Gain(upgrade, rest, needs, e));
    }

    /// <summary>
    /// True when a carried item is to be sold: not worn, not kept, not a supply, and not an upgrade (unidentified magic
    /// items wait for identifying).
    /// </summary>
    public bool IsToSell(Item item, MainPlayer player, IReadOnlyList<Item> equipped) =>
        item.Location == ItemLocation.Inventory && !IsKept(item) && !IsSupply(item) && item.Class != ItemId.Gold
        // Keys open the locked chests (every stack was sold at each visit: a key is neither kept nor a supply, and in
        // Act 3 none is sold at Ormus, so she went on without, the locked chests passed by). Extra stacks: clutter.
        && item.Class != ItemId.Key
        && (item.IsIdentified || item.Quality is not (ItemQuality.Magic or ItemQuality.Rare or ItemQuality.Set or ItemQuality.Unique))
        && !IsUpgrade(item, player, equipped)
        && !IsGoodCharm(item, player)
        && !IsBase(item);

    /// <summary>True for a charm: its bonuses count while it is carried in the inventory.</summary>
    public bool IsCharm(Item item) => item.TypeCode is { } type && data.IsItemType(type, "char");

    /// <summary>
    /// True for an identified charm worth carrying for the class (life, resistances, skills... scoring 5 or more), kept
    /// instead of sold.
    /// </summary>
    public bool IsGoodCharm(Item item, MainPlayer player) => IsCharm(item) && Score(item, player.Class) >= 5;
}
