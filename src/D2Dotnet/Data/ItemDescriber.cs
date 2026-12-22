using System.Collections.Immutable;
using D2Dotnet.Game;

namespace D2Dotnet.Data;

/// <summary>
/// An item in the game's own words, whole: its name and colour, its defense, damage, block and durability, what it asks
/// for, what sits in its sockets and everything it gives a line at a time ("+20% Faster Cast Rate"), from the game's
/// tables (<see cref="StatDescriber"/>, <see cref="ItemNames"/>) in the language of <see cref="GameDatabase.Localization"/>.
/// </summary>
public sealed class ItemDescriber
{
    // Told as facts of the item, not as something it gives.
    private static readonly ImmutableArray<StatId> Facts =
    [
        StatId.Durability, StatId.MaxDurability, StatId.Quantity, StatId.NumSockets, StatId.AttackRate, StatId.VelocityPercent, StatId.LevelRequire,
    ];

    private const int BluntToUndead = 50;

    private readonly GameDatabase _data;
    private readonly StatDescriber _words;

    /// <summary>Descriptions from <paramref name="data"/>'s tables and strings.</summary>
    public ItemDescriber(GameDatabase data)
    {
        ArgumentNullException.ThrowIfNull(data);
        (_data, Names, _words) = (data, new ItemNames(data), new StatDescriber(data));
    }

    /// <summary>What items are called.</summary>
    public ItemNames Names { get; }

    /// <summary>The item told whole.</summary>
    /// <param name="item">The item.</param>
    /// <param name="reader">Who it is told to: its requirements are held against them and its per-level stats worked out at their level.</param>
    /// <param name="socketed">What sits in its sockets (<see cref="Item.SocketedIn"/>), in their order; a runeword's runes are known without.</param>
    public ItemDescription Describe(Item item, ItemReader? reader = null, IReadOnlyList<Item>? socketed = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        reader ??= new ItemReader();
        socketed ??= [];
        var known = item.IsIdentified || item.Quality is ItemQuality.Normal or ItemQuality.Superior or ItemQuality.LowQuality;
        var runeword = Names.Runeword(item);
        var fillings = socketed.Count > 0 || runeword is null
            ? socketed.Select(s => new ItemSocket(s.Class, Names.Name(s))).ToList()
            : runeword.Runes.Select(r => new ItemSocket(r, Names.Of(r))).ToList();
        var piece = known && item.Quality == ItemQuality.Set ? _data.SetItems.Find(item.FileIndex) : null;
        return new ItemDescription
        {
            Name = Names.Name(item),
            Base = Names.Base(item),
            Tone = ItemNames.ToneOf(item),
            Set = piece is null ? "" : StatDescriber.Plain(_data.Localization.Translate(piece.Set) ?? piece.Set),
            IsIdentified = known,
            Hint = HintOf(item),
            WeaponClass = WeaponClassOf(item),
            State = StateOf(item, Math.Max(item.GetStat(StatId.NumSockets) ?? 0, fillings.Count)),
            IsEthereal = item.IsEthereal,
            SetPieces = piece is null ? [] : [.. _data.SetItems.Where(p => p.Set == piece.Set).Select(p => new ItemSetPiece(Names.OfPiece(p), reader.WearsPiece?.Invoke(p) ?? false))],
            Facts = FactsOf(item, reader, known),
            Requirements = RequirementsOf(item, reader, fillings, known),
            Modifiers = known ? ModifiersOf(item, reader, runeword, piece, fillings, socketed) : [],
            SetBonuses = piece is null ? [] : BonusesOf(item, piece, reader),
            Sockets = Math.Max(item.GetStat(StatId.NumSockets) ?? 0, fillings.Count),
            Socketed = fillings,
        };
    }

    private List<ItemFact> FactsOf(Item item, ItemReader reader, bool known)
    {
        var facts = new List<ItemFact>();
        int Now(StatId stat) => item.GetStat(stat) ?? 0;
        // (The game keeps the most above the least when only the least is raised.)
        int Most(StatId least, StatId most) => Math.Max(Now(least) + 1, Now(most));
        bool Raised(StatId stat) => item.BaseStats.GetValue(stat) is { } own && own != Now(stat);
        void Tell(string key, string fallback, StatId raisedBy, params object[] values) => facts.Add(new ItemFact(_words.Text(key, fallback, values), Raised(raisedBy)));
        if (!known)
            facts.Add(new ItemFact(_words.Text("ItemStats1b", "Unidentified"), Bad: true));
        if (HasDefense(item))
            Tell("ItemStats1h", "Defense: %d", StatId.Defense, Now(StatId.Defense));
        // (A bonus to damage on armour or a ring has no damage of its own to raise: it is told as a bonus.)
        if (item.BaseStats.GetValue(StatId.MaxDamage) is > 0)
            Tell("ItemStats1l", "One-Hand Damage: %d to %d", Raised(StatId.MinDamage) ? StatId.MinDamage : StatId.MaxDamage, Now(StatId.MinDamage), Most(StatId.MinDamage, StatId.MaxDamage));
        if (item.BaseStats.GetValue(StatId.TwoHandedMaxDamage) is > 0)
            Tell("ItemStats1m", "Two-Hand Damage: %d to %d", StatId.TwoHandedMaxDamage, Now(StatId.TwoHandedMinDamage), Most(StatId.TwoHandedMinDamage, StatId.TwoHandedMaxDamage));
        if (item.BaseStats.GetValue(StatId.ThrowMaxDamage) is > 0)
            Tell("strItemStatThrowDamageRange", "Throw Damage: %d to %d", StatId.ThrowMaxDamage, Now(StatId.ThrowMinDamage), Most(StatId.ThrowMinDamage, StatId.ThrowMaxDamage));
        // (The game adds what the class blocks of itself, and stops at 75.)
        if (item.BaseStats.GetValue(StatId.ChanceToBlock) is > 0)
            Tell("ItemStats1r", "Chance to Block: %d%%", StatId.ChanceToBlock, Math.Min(75, Now(StatId.ChanceToBlock) + BlockOf(reader.Class)));
        if (item is { TypeCode: { } type, Info: { MaxDamage: > 0 } info })
        {
            if (reader.Class == CharacterClass.Paladin && _data.IsItemType(type, "shld"))
                facts.Add(new ItemFact(_words.Text("ItemStats1o", "Smite Damage: %d to %d", info.MinDamage, info.MaxDamage)));
            if (reader.Class == CharacterClass.Assassin && _data.IsItemType(type, "boot"))
                facts.Add(new ItemFact(_words.Text("ModStre10k", "Kick Damage: %d to %d", info.MinDamage, info.MaxDamage)));
        }

        if (item.IsBroken)
            facts.Add(new ItemFact($"Broken, {_words.Text("ItemStats1d", "Durability: %i of %i", 0, Now(StatId.MaxDurability))}", Bad: true));
        else if (Now(StatId.MaxDurability) > 0 && !item.Stats.Contains(StatId.Indestructible))
            Tell("ItemStats1d", "Durability: %i of %i", StatId.MaxDurability, Now(StatId.Durability), Now(StatId.MaxDurability));
        if (Now(StatId.Quantity) is > 0 and var quantity)
            facts.Add(new ItemFact(item.Info is { MaxStack: > 0 and var stack }
                ? _words.Text("ItemStats1i", "Quantity: %d of %d", quantity, Math.Max(quantity, stack + Now(StatId.ExtraStack))) : $"Quantity: {quantity}"));
        // (A base's own: a heavy armour slows, a quick weapon swings faster; the stored speed counts down.)
        if (Now(StatId.AttackRate) is not 0 and var rate)
            facts.Add(new ItemFact($"Weapon Speed: {rate:+0;-0}"));
        if (Now(StatId.VelocityPercent) is not 0 and var slower)
            facts.Add(new ItemFact($"Run/Walk Speed: {slower:+0;-0}%"));
        return facts;
    }

    // The game's kinds of weapon, the narrower before the wider (a staff is also blunt), with their strings.
    private static readonly ImmutableArray<(string Type, string Key, string Fallback)> WeaponClasses =
    [
        ("staf", "WeaponDescStaff", "Staff Class"), ("wand", "WeaponDescStaff", "Staff Class"), ("blun", "WeaponDescMace", "Mace Class"), ("axe", "WeaponDescAxe", "Axe Class"),
        ("taxe", "WeaponDescAxe", "Axe Class"), ("swor", "WeaponDescSword", "Sword Class"), ("knif", "WeaponDescDagger", "Dagger Class"), ("tkni", "WeaponDescDagger", "Dagger Class"),
        ("jave", "WeaponDescJavelin", "Javelin Class"), ("spea", "WeaponDescSpear", "Spear Class"), ("pole", "WeaponDescPoleArm", "Polearm Class"), ("bow", "WeaponDescBow", "Bow Class"),
        ("xbow", "WeaponDescCrossBow", "Crossbow Class"), ("h2h", "WeaponDescH2H", "Claw Class"), ("orb", "WeaponDescOrb", "Orb Class"),
    ];

    // "Staff Class - %s" in the game, with how fast it swings: that is the swinger's too, and told as the weapon's own speed instead.
    private string WeaponClassOf(Item item)
    {
        var kind = item.TypeCode is { } type ? WeaponClasses.FirstOrDefault(c => _data.IsItemType(type, c.Type)) : default;
        return kind.Type is null ? "" : _words.Text(kind.Key, kind.Fallback).Split(" - ")[0].TrimEnd(' ', '-');
    }

    private string HintOf(Item item) => item.TypeCode is not { } type ? ""
        : _data.IsItemType(type, "char") ? _words.Text("Charmdes", "Keep in Inventory to Gain Bonus")
        : _data.IsItemType(type, "sock") ? _words.Text("ExInsertSockets", "Can be Inserted into Socketed Items") : "";

    private string StateOf(Item item, int sockets) => (item.IsEthereal, sockets) switch
    {
        (true, > 0) => _words.Text("strItemModEtherealSocketed", "Ethereal (Cannot be Repaired), Socketed (%i)", sockets),
        (true, _) => _words.Text("strethereal", "Ethereal (Cannot be Repaired)"),
        (_, > 0) => _words.Text("Socketable", "Socketed (%i)", sockets),
        _ => "",
    };

    // Defense of its own (armour), or given it by magic (a staff, a ring).
    private static bool HasDefense(Item item) =>
        item.BaseStats.GetValue(StatId.Defense) is > 0 || (item.Info is null or { Kind: ItemKind.Armor } && item.GetStat(StatId.Defense) is > 0);

    private int BlockOf(CharacterClass? characterClass)
    {
        if (characterClass is not { } of || _data.GetTable("charstats") is not { } table || !table.HasColumn("BlockFactor"))
            return 0;
        var row = Enumerable.Range(0, table.RowCount).FirstOrDefault(r => string.Equals(table.GetString(r, 0), of.ToString(), StringComparison.OrdinalIgnoreCase), -1);
        return row < 0 ? 0 : table.GetInt32(row, "BlockFactor");
    }

    private List<ItemRequirement> RequirementsOf(Item item, ItemReader reader, IReadOnlyList<ItemSocket> fillings, bool known)
    {
        var asks = new List<ItemRequirement>();
        if (item.Info is not { } info)
            return asks;
        if (_data.ClassOf(info.Type) is { Length: > 0 } only && StatDescriber.ClassOf(only) is { } itsClass)
            asks.Add(new ItemRequirement(_words.OnlyOf(itsClass), reader.Class is null || reader.Class == itsClass));

        var ofItself = !known ? 0 : item.Quality switch
        {
            ItemQuality.Unique => _data.UniqueItems.Find(item.FileIndex)?.RequiredLevel ?? 0,
            ItemQuality.Set => _data.SetItems.Find(item.FileIndex)?.RequiredLevel ?? 0,
            _ => Names.AffixLevel(item, reader.Class) ?? 0,
        };
        var level = fillings.Select(f => _data.Items.Find(f.Item)?.RequiredLevel ?? 0).Concat([info.RequiredLevel, item.GetStat(StatId.LevelRequire) ?? 0, ofItself, OfSkills(item)]).Max();
        // (An affix that is not known can ask for more than the base: said so, not passed for the whole.)
        var sure = known && (item.Quality is not (ItemQuality.Magic or ItemQuality.Rare or ItemQuality.Crafted) || Names.AffixLevel(item, reader.Class) is not null);
        void Ask(string key, string fallback, int wanted, int? character, string more = "")
        {
            if (wanted > 0)
                asks.Add(new ItemRequirement(_words.Text(key, fallback, wanted) + more, character is null || character >= wanted));
        }

        var percent = 100 + (item.GetStat(StatId.Requirements) ?? 0);
        int Asked(int own) => own <= 0 ? 0 : own * percent / 100 - (item.IsEthereal ? 10 : 0);
        Ask("ItemStats1f", "Required Dexterity: %d", Asked(info.RequiredDexterity), reader.Dexterity);
        Ask("ItemStats1e", "Required Strength: %d", Asked(info.RequiredStrength), reader.Strength);
        Ask("ItemStats1p", "Required Level: %d", level > 1 ? level : 0, reader.Level, sure ? "" : " or more");
        return asks;
    }

    // A staff's, wand's, orb's, claw's or helm's own skills ask for the level those skills do, whatever the item's quality.
    private int OfSkills(Item item) => item.Quality is ItemQuality.Unique or ItemQuality.Set || item.IsRuneword ? 0
        : item.Stats.Where(s => s.Id == StatId.SingleSkill).Max(s => (int?)_data.Skills.Find((SkillId)s.Layer)?.RequiredLevel) ?? 0;

    private List<string> ModifiersOf(Item item, ItemReader reader, RunewordInfo? runeword, SetItemInfo? piece, IReadOnlyList<ItemSocket> fillings, IReadOnlyList<Item> socketed)
    {
        if (_data.Gems.TryGetValue(item.Class, out var gem))
            return GemLines(gem);
        // What is known of where its stats come from, to tell what is folded into its defense and damage.
        var own = runeword?.Properties ?? piece?.Properties ?? (item.Quality == ItemQuality.Unique ? _data.UniqueItems.Find(item.FileIndex)?.Properties : null) ?? [];
        var sources = own.Concat(fillings.SelectMany(f => _data.Gems.TryGetValue(f.Item, out var filling) ? InPlace(filling, item) : [])).ToList();
        Dictionary<StatId, int> Sum(bool most) => sources.SelectMany(p => PropertyStats.Of(_data, p, most))
            .Concat(socketed.Where(s => !_data.Gems.ContainsKey(s.Class)).SelectMany(s => s.Stats))
            .GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.Sum(s => s.Value));

        // Every blunt weapon (a mace, a staff, a wand) does half as much again to the undead: the game's own rule, no stat of
        // the item. It adds it to what the item's magic gives, or tells it last.
        var given = item.Stats.Where(s => !Facts.Contains(s.Id)).Select(s => Given(item, s, reader)).ToList();
        var blunt = item.TypeCode is { } type && _data.IsItemType(type, "blun");
        var told = given.FindIndex(s => s.Id == StatId.UndeadDamagePercent);
        if (blunt && told >= 0)
            given[told] = given[told] with { Value = given[told].Value + BluntToUndead };

        // (What raises the item itself comes first; the rest in the game's order.)
        return
        [
            .. ItemEnhancement.Lines(item, Sum(most: false), Sum(most: true), reader.Level, _words),
            .. _words.Lines(given, reader.Level),
            .. blunt && told < 0 ? _words.Lines([new Stat(StatId.UndeadDamagePercent, BluntToUndead)]) : [],
        ];
    }

    // What of a stat the item's magic gives, as the game stores it; 0 for what is told elsewhere.
    private static Stat Given(Item item, Stat stat, ItemReader reader)
    {
        var @base = item.BaseStats.GetValue(stat.Id) ?? 0;
        var armed = item.BaseStats.Any(s => ItemEnhancement.IsDamage(s.Id) && s.Value > 0);
        return stat with
        {
            Value = stat.Id switch
            {
                // (Of a staff or a ring; what it gives per level is in it too, and told apart.)
                StatId.Defense => HasDefense(item) ? 0 : Math.Max(0, stat.Value - ItemEnhancement.ByLevel(item, StatId.DefensePerLevel, reader.Level)),
                StatId.ChanceToBlock => stat.Value - @base,
                _ when armed && ItemEnhancement.IsDamage(stat.Id) => 0,
                // (A flat bonus to damage is put on all three damages: told once.)
                StatId.TwoHandedMinDamage or StatId.ThrowMinDamage when item.Stats.Contains(StatId.MinDamage) => 0,
                StatId.TwoHandedMaxDamage or StatId.ThrowMaxDamage when item.Stats.Contains(StatId.MaxDamage) => 0,
                _ => item.RawStats.TryGet(stat.Id, stat.Layer, out var raw) ? raw.Value : Stored(stat),
            },
        };
    }

    // A stat as the game stores it, worked back from the number the reader made of it (for one read before the stored one was kept).
    private static int Stored(Stat stat) => stat.Id switch
    {
        StatId.ColdLength or StatId.PoisonLength => stat.Value * 25,
        StatId.ReplenishDurability => -1,
        StatId.LifePerLevel or StatId.ManaPerLevel => stat.Value * 2048,
        StatId.DeadlyStrikePerLevel => (int)Math.Round(stat.Value * .8),
        StatId.AttackRatingUndeadPerLevel => stat.Value * 2,
        StatId.RegenStaminaPerLevel => stat.Value / 10,
        StatId.MagicFindPerLevel or StatId.ExtraGoldPerLevel or StatId.DamageDemonPerLevel or StatId.DamageUndeadPerLevel or StatId.DefensePerLevel
            or StatId.MaxDamagePerLevel or StatId.MaxDamagePercentPerLevel or StatId.StrengthPerLevel or StatId.DexterityPerLevel
            or StatId.VitalityPerLevel or StatId.ThornsPerLevel => stat.Value * 8,
        _ => stat.Value,
    };

    // What a gem or rune gives where the item is worn.
    private IReadOnlyList<ItemProperty> InPlace(GemInfo gem, Item item) =>
        item.Info?.Kind == ItemKind.Weapon ? gem.Weapon : item.TypeCode is { } type && _data.IsItemType(type, "shld") ? gem.Shield : gem.Helm;

    // A gem's or rune's lines, as its tooltip has them: what it gives in a weapon, a helm or armour, a shield.
    private List<string> GemLines(GemInfo gem)
    {
        string In(IReadOnlyList<ItemProperty> gives) => string.Join(", ", _words.Lines(gives.SelectMany(p => PropertyStats.Of(_data, p))));
        string Place(string key, string fallback) => _words.Text(key, fallback).TrimEnd(':');
        var (weapons, armour, shields) = (In(gem.Weapon), In(gem.Helm), In(gem.Shield));
        var (inHelms, inArmour, inShields) = (Place("GemXp1", "Helms"), Place("GemXp4", "Armor"), Place("GemXp2", "Shields"));
        var lines = new List<string> { $"{Place("GemXp3", "Weapons")}: {weapons}" };
        if (armour == shields)
            lines.Add($"{inHelms}, {inArmour}, {inShields}: {armour}");
        else
            lines.AddRange([$"{inHelms}, {inArmour}: {armour}", $"{inShields}: {shields}"]);
        return lines;
    }

    // "+20 to Life (2 Items)". One the item already gives (as many are worn) is among its stats.
    private List<ItemSetBonus> BonusesOf(Item item, SetItemInfo piece, ItemReader reader)
    {
        var worn = reader.WornOfSet?.Invoke(piece.Set) ?? 0;
        var own = piece.Properties.SelectMany(p => PropertyStats.Of(_data, p)).Select(s => (s.Id, s.Layer)).ToHashSet();
        return piece.Bonuses
            .Select(b => (b.Worn, Stats: PropertyStats.Of(_data, b.Property).ToList()))
            .Where(b => b.Stats.Count > 0 && !b.Stats.TrueForAll(s => !own.Contains((s.Id, s.Layer)) && item.Stats.Contains(s.Id, s.Layer)))
            .SelectMany(b => _words.Lines(b.Stats, reader.Level).Select(line => new ItemSetBonus($"{line} ({b.Worn} Items)", worn >= b.Worn)))
            .ToList();
    }
}
