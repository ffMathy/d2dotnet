using System.Collections.Frozen;
using D2Dotnet.Game;
using System.Collections.Concurrent;
using D2Dotnet.Files;

namespace D2Dotnet.Data;

/// <summary>
/// The game's data, read from its files: the excel tables (raw and strongly typed) and the string tables. Every table
/// is loaded the first time it is used, once; the instance is safe to use from several threads.
/// </summary>
/// <remarks>
/// <para>
/// Typed tables keep the <em>game rows</em> of their excel file in file order: rows whose first cell (the key column for
/// monstats.txt and superuniques.txt) is empty or is the <c>Expansion</c> divider are left out, so a record's index is
/// the id the game uses. Their numbers are read strictly (see <see cref="ExcelTable.ParseInt32"/>) and a missing key
/// column or file is an error; columns that 1.x and D2R name differently (<c>*ID</c>/<c>Id</c>) are found either way.
/// </para>
/// <para>
/// Exceptions thrown while a table loads (<see cref="FileNotFoundException"/> for a missing file,
/// <see cref="InvalidDataException"/> for a missing column or a malformed number) are thrown again on every later use.
/// </para>
/// </remarks>
public sealed partial class GameDatabase
{
    /// <summary>Where the excel tables are, relative to the game's data root.</summary>
    public const string ExcelDirectory = "data/global/excel/";

    private const LazyThreadSafetyMode Once = LazyThreadSafetyMode.ExecutionAndPublication;

    private readonly ConcurrentDictionary<string, Lazy<ExcelTable?>> _tables = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lazy<GameTable<AreaId, LevelInfo>> _levels;
    private readonly Lazy<GameTable<MonsterId, MonsterInfo>> _monsters;
    private readonly Lazy<GameTable<int, SuperUniqueInfo>> _superUniques;
    private readonly Lazy<GameTable<ObjectId, ObjectInfo>> _objects;
    private readonly Lazy<GameTable<int, WarpInfo>> _warps;
    private readonly Lazy<GameTable<ItemId, ItemInfo>> _items;
    private readonly Lazy<IReadOnlyDictionary<string, ItemInfo>> _itemsByCode;
    private readonly Lazy<GameTable<string, ItemTypeInfo>> _itemTypes;
    private readonly Lazy<GameTable<SkillId, SkillInfo>> _skills;
    private readonly Lazy<GameTable<string, SkillDescriptionInfo>> _skillDescriptions;
    private readonly Lazy<Localization> _localization;
    private readonly Lazy<IReadOnlyDictionary<string, PropertyInfo>> _properties;
    private readonly Lazy<IReadOnlyDictionary<string, StatId>> _statIds;
    private readonly Lazy<IReadOnlyList<RunewordInfo>> _runewords;
    private readonly Lazy<IReadOnlyDictionary<ItemId, GemInfo>> _gems;
    private readonly Lazy<GameTable<int, SetItemInfo>> _setItems;
    private readonly Lazy<GameTable<int, UniqueItemInfo>> _uniqueItems;
    private readonly Lazy<GameTable<string, SetInfo>> _sets;
    private readonly Lazy<IReadOnlyDictionary<ItemId, PotionInfo>> _potions;
    private readonly Lazy<IReadOnlyDictionary<CharacterClass, PotionShares>> _potionShares;
    private readonly Lazy<IReadOnlyDictionary<CharacterClass, int>> _attackRatingBonus;
    private readonly Lazy<IReadOnlyDictionary<CharacterClass, int>> _manaRecovery;

    /// <summary>A database over the game files of <paramref name="files"/>.</summary>
    /// <param name="files">The game files.</param>
    /// <param name="language">The language of <see cref="Localization"/> (see <see cref="Localization.ResolveLanguage"/>).</param>
    /// <exception cref="ArgumentException"><paramref name="language"/> is blank.</exception>
    public GameDatabase(IGameFileProvider files, string language = Localization.DefaultLanguage)
    {
        Files = files ?? throw new ArgumentNullException(nameof(files));
        Language = Localization.ResolveLanguage(language);
        _levels = new(LoadLevels, Once);
        _monsters = new(LoadMonsters, Once);
        _superUniques = new(LoadSuperUniques, Once);
        _objects = new(LoadObjects, Once);
        _warps = new(LoadWarps, Once);
        _items = new(LoadItems, Once);
        _itemsByCode = new(() => new GameTable<string, ItemInfo>(Items, i => i.Code, StringComparer.Ordinal).ByKey, Once);
        _itemTypes = new(LoadItemTypes, Once);
        _skills = new(LoadSkills, Once);
        _skillDescriptions = new(LoadSkillDescriptions, Once);
        _localization = new(() => Localization.Create(Files, Language, this), Once);
        _properties = new(LoadProperties, Once);
        _statIds = new(LoadStatIds, Once);
        _runewords = new(LoadRunewords, Once);
        _gems = new(LoadGems, Once);
        _setItems = new(LoadSetItems, Once);
        _uniqueItems = new(LoadUniqueItems, Once);
        _sets = new(LoadSets, Once);
        _potions = new(LoadPotions, Once);
        _potionShares = new(LoadPotionShares, Once);
        _attackRatingBonus = new(LoadAttackRatingBonus, Once);
        _manaRecovery = new(LoadManaRecovery, Once);
    }

    /// <summary>The game files the tables are read from.</summary>
    public IGameFileProvider Files { get; }

    /// <summary>The D2R language field of <see cref="Localization"/>.</summary>
    public string Language { get; }

    /// <summary>properties.txt by code.</summary>
    public IReadOnlyDictionary<string, PropertyInfo> Properties => _properties.Value;

    /// <summary>itemstatcost.txt: each stat's name and id.</summary>
    public IReadOnlyDictionary<string, StatId> StatIds => _statIds.Value;

    /// <summary>runes.txt: the runewords.</summary>
    public IReadOnlyList<RunewordInfo> Runewords => _runewords.Value;

    /// <summary>gems.txt: what each gem and rune gives in a socket.</summary>
    public IReadOnlyDictionary<ItemId, GemInfo> Gems => _gems.Value;

    /// <summary>misc.txt: what each healing, mana and rejuvenation potion gives.</summary>
    public IReadOnlyDictionary<ItemId, PotionInfo> Potions => _potions.Value;

    /// <summary>charstats.txt: each class's share of what a potion gives.</summary>
    public IReadOnlyDictionary<CharacterClass, PotionShares> PotionShares => _potionShares.Value;

    /// <summary>charstats.txt's <c>ToHitFactor</c>: what each class adds to the attack rating its Dexterity gives (20 for a Barbarian).</summary>
    public IReadOnlyDictionary<CharacterClass, int> AttackRatingBonus => _attackRatingBonus.Value;

    /// <summary>charstats.txt's <c>ManaRegen</c>: the seconds in which each class's mana comes back from none to full, before what their gear adds.</summary>
    public IReadOnlyDictionary<CharacterClass, int> ManaRecovery => _manaRecovery.Value;

    /// <summary>setitems.txt by index (an item's <see cref="Game.Item.FileIndex"/>).</summary>
    public GameTable<int, SetItemInfo> SetItems => _setItems.Value;

    /// <summary>sets.txt by name.</summary>
    public GameTable<string, SetInfo> Sets => _sets.Value;

    /// <summary>
    /// The bonuses of set items worn together, beyond each one's own properties: each item's for the number of its set's
    /// items worn, and each set's for that number (and its full bonus when all of its items are worn). Items of no set
    /// give none; an item counts once.
    /// </summary>
    /// <param name="worn">The worn set items' <see cref="SetItemInfo.Index"/>es.</param>
    public IReadOnlyList<ItemProperty> SetBonuses(IEnumerable<int> worn)
    {
        var bonuses = new List<ItemProperty>();
        var items = worn.Distinct().Select(i => SetItems.Find(i)).OfType<SetItemInfo>().ToList();
        foreach (var set in items.GroupBy(i => i.Set))
        {
            var count = set.Count();
            foreach (var item in set)
                bonuses.AddRange(item.Bonuses.Where(b => b.Worn <= count).Select(b => b.Property));
            if (Sets.Find(set.Key) is not { } info)
                continue;
            bonuses.AddRange(info.Partial.Where(b => b.Worn <= count).Select(b => b.Property));
            if (count >= SetItems.Count(i => i.Set == set.Key))
                bonuses.AddRange(info.Full);
        }

        return bonuses;
    }

    /// <summary>uniqueitems.txt by index (an item's <see cref="Game.Item.FileIndex"/>).</summary>
    public GameTable<int, UniqueItemInfo> UniqueItems => _uniqueItems.Value;

    /// <summary>
    /// The stats properties give, each at the point <paramref name="roll"/> of its range (0 its lowest, 1 its highest).
    /// A skill named by its name is found by it; a property that sets no stat (a chance to cast, charges) gives none.
    /// </summary>
    public IReadOnlyList<Game.Stat> StatsOf(IEnumerable<ItemProperty> properties, double roll = 0.5)
    {
        var stats = new List<Game.Stat>();
        foreach (var property in properties)
        {
            if (!Properties.TryGetValue(property.Code, out var info))
                continue;
            var value = (int)Math.Round(property.Min + (property.Max - property.Min) * roll);
            var parameter = ParameterOf(property.Parameter);
            foreach (var (function, statName, val) in info.Effects)
            {
                if (function == 7)
                {
                    // Enhanced damage: the item's own stat.
                    stats.Add(new Game.Stat(StatId.EnhancedDamage, value));
                    continue;
                }

                if (function is 5 or 6)
                {
                    // A Sol's minimum damage, an Amn's or a jewel's maximum: named by no stat of the table either.
                    stats.Add(new Game.Stat(function == 5 ? StatId.MinDamage : StatId.MaxDamage, value));
                    continue;
                }

                if (statName.Length == 0 || !StatIds.TryGetValue(statName, out var stat))
                    continue;
                switch (function)
                {
                    case 10 or 22:
                        // A skill tab, a skill (a single skill, an aura, a skill of another class): the parameter is its layer.
                        if (parameter is { } layer)
                            stats.Add(new Game.Stat(stat, value, (ushort)layer));
                        break;
                    case 21:
                        // A parameter from properties.txt's val column (the element of "+ to Fire Skills").
                        stats.Add(new Game.Stat(stat, value, (ushort)(parameter ?? val)));
                        break;
                    case 17:
                        // Per character level: the parameter is the value in eighths of a point.
                        stats.Add(new Game.Stat(stat, parameter ?? value));
                        break;
                    case 11 or 12 or 19 or 24 or 36:
                        // Chances to cast, random skills, charges: no lasting stat.
                        break;
                    default:
                        stats.Add(new Game.Stat(stat, value));
                        break;
                }
            }
        }

        return stats;
    }

    // A property's parameter: a number, or a skill's name.
    private int? ParameterOf(string parameter)
    {
        if (parameter.Length == 0)
            return null;
        if (int.TryParse(parameter, out var number))
            return number;
        return Skills.FirstOrDefault(s => string.Equals(s.Name, parameter, StringComparison.OrdinalIgnoreCase)) is { } skill ? (int)skill.Id : null;
    }

    /// <summary>levels.txt by <see cref="AreaId"/>.</summary>
    public GameTable<AreaId, LevelInfo> Levels => _levels.Value;

    /// <summary>monstats.txt by <see cref="MonsterId"/>.</summary>
    public GameTable<MonsterId, MonsterInfo> Monsters => _monsters.Value;

    /// <summary>superuniques.txt by <see cref="SuperUniqueInfo.Index"/>.</summary>
    public GameTable<int, SuperUniqueInfo> SuperUniques => _superUniques.Value;

    /// <summary>lvlwarp.txt by its <c>Id</c> (a warp unit's class).</summary>
    public GameTable<int, WarpInfo> Warps => _warps.Value;

    /// <summary>objects.txt by <see cref="ObjectId"/>.</summary>
    public GameTable<ObjectId, ObjectInfo> Objects => _objects.Value;

    /// <summary>weapons.txt, armor.txt and misc.txt (in that order) by <see cref="ItemId"/>.</summary>
    public GameTable<ItemId, ItemInfo> Items => _items.Value;

    /// <summary>itemtypes.txt by <see cref="ItemTypeInfo.Code"/> (see <see cref="ItemTypeCode"/>); the unused rows without a code are only in the list.</summary>
    public GameTable<string, ItemTypeInfo> ItemTypes => _itemTypes.Value;

    /// <summary>skills.txt by <see cref="SkillId"/>.</summary>
    public GameTable<SkillId, SkillInfo> Skills => _skills.Value;

    /// <summary>
    /// missiles.txt by missile class (a missile unit's class): its <c>*ID</c> or <c>Id</c> column when it has one, else
    /// the row's place. Empty when the game has no such file.
    /// </summary>
    public IReadOnlyDictionary<int, MissileInfo> Missiles => _missiles ??= LoadMissiles();

    private IReadOnlyDictionary<int, MissileInfo>? _missiles;

    private IReadOnlyDictionary<int, MissileInfo> LoadMissiles()
    {
        var table = GetTable("missiles");
        if (table is null)
            return new Dictionary<int, MissileInfo>();
        var id = table.FindColumn("*ID", "Id", "*Id");
        var name = table.FindColumn("Missile");
        var velocity = table.FindColumn("Vel");
        var element = table.FindColumn("EType");
        var range = table.FindColumn("Range");
        var missiles = new Dictionary<int, MissileInfo>();
        for (var row = 0; row < table.RowCount; row++)
        {
            if (name < 0 || table.IsEmpty(row, name))
                continue;
            var key = id >= 0 && table.TryGetInt64(row, id, out var value) ? (int)value : row;
            missiles.TryAdd(key, new MissileInfo(
                table.GetString(row, name),
                velocity >= 0 ? table.GetInt32(row, velocity) : 0,
                element >= 0 ? table.GetString(row, element) : "") { Frames = range >= 0 ? table.GetInt32(row, range) : 0 });
        }

        return missiles;
    }

    /// <summary>What each skill does when it lands (element, missiles, pierce, area), from skills.txt and missiles.txt.</summary>
    public SkillTraits SkillTraits => _skillTraits ??= new SkillTraits(this);

    private SkillTraits? _skillTraits;

    /// <summary>How long what a skill puts on its caster lasts.</summary>
    public SkillLengths SkillLengths => _skillLengths ??= new SkillLengths(this);

    private SkillLengths? _skillLengths;

    /// <summary>What a skill puts on its caster while it lasts, in stats.</summary>
    public SkillGifts SkillGifts => _skillGifts ??= new SkillGifts(this);

    private SkillGifts? _skillGifts;

    /// <summary>The missiles that make the ground dangerous and who makes them, from missiles.txt, skills.txt and monstats.txt.</summary>
    public MissileHazards MissileHazards => _missileHazards ??= new MissileHazards(this);

    private MissileHazards? _missileHazards;

    /// <summary>The runewords of runes.txt as bases and runes take them (see <see cref="Data.RunewordCatalog"/>).</summary>
    public RunewordCatalog RunewordCatalog => _runewordCatalog ??= new RunewordCatalog(this);

    private RunewordCatalog? _runewordCatalog;

    /// <summary>How many sockets an item can have, and how it gets them (see <see cref="Data.SocketRules"/>).</summary>
    public SocketRules SocketRules => _socketRules ??= new SocketRules(this);

    private SocketRules? _socketRules;

    /// <summary>What each town's vendors sell of plain gear (see <see cref="Data.ShopSupply"/>).</summary>
    public ShopSupply ShopSupply => _shopSupply ??= new ShopSupply(this);

    private ShopSupply? _shopSupply;

    /// <summary>What each item is called, and what its affixes ask (see <see cref="Data.ItemNames"/>).</summary>
    public ItemNames ItemNames => _itemNames ??= new ItemNames(this);

    /// <summary>What a vendor asks for their goods, worked out from the tables (<see cref="Data.ShopPrices"/>).</summary>
    public ShopPrices ShopPrices => _shopPrices ??= new ShopPrices(this);

    private ItemNames? _itemNames;
    private ShopPrices? _shopPrices;

    /// <summary>The prefixes and suffixes of rare and crafted items (see <see cref="Data.AffixTables"/>).</summary>
    public AffixTables AffixTables => _affixTables ??= new AffixTables(this);

    private AffixTables? _affixTables;

    /// <summary>The Horadric Cube's crafting recipes (see <see cref="Data.CraftRecipes"/>).</summary>
    public CraftRecipes CraftRecipes => _craftRecipes ??= new CraftRecipes(this);

    private CraftRecipes? _craftRecipes;

    /// <summary>The chances of treasureclassex.txt's drops (see <see cref="Data.TreasureClassOdds"/>).</summary>
    public TreasureClassOdds TreasureClassOdds => _treasureClassOdds ??= new TreasureClassOdds(this);

    private TreasureClassOdds? _treasureClassOdds;

    /// <summary>skilldesc.txt by <see cref="SkillDescriptionInfo.Name"/> (what <see cref="SkillInfo.Description"/> names).</summary>
    public GameTable<string, SkillDescriptionInfo> SkillDescriptions => _skillDescriptions.Value;

    /// <summary>The string tables in <see cref="Language"/>, with lookups by id.</summary>
    public Localization Localization => _localization.Value;

    /// <summary>The base item with this <see cref="ItemInfo.Code"/>, or null (the first one when codes repeat).</summary>
    public ItemInfo? FindItem(string code) => _itemsByCode.Value.GetValueOrDefault(code);

    /// <summary>
    /// An excel table by name, such as <c>Levels</c> or <c>LvlPrest</c> (case-insensitive, <c>.txt</c> optional), read
    /// from <see cref="ExcelDirectory"/>; null when the game has no such file. Parsed once and cached.
    /// </summary>
    public ExcelTable? GetTable(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var file = name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
        return _tables.GetOrAdd(file, f => new Lazy<ExcelTable?>(() =>
        {
            var path = ExcelPath(f);
            var bytes = Files.ReadFile(path);
            return bytes == null ? null : ExcelTable.Parse(bytes, f.ToLowerInvariant() + ".txt");
        }, Once)).Value;
    }

    /// <summary>An excel table by name, like <see cref="GetTable"/>, that must exist.</summary>
    /// <exception cref="FileNotFoundException">The game has no such file.</exception>
    public ExcelTable GetRequiredTable(string name)
    {
        var table = GetTable(name);
        if (table != null)
            return table;
        var path = ExcelPath(name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name);
        throw new FileNotFoundException($"Game file '{path}' not found.", path);
    }

    /// <summary>
    /// The experience a character has at the start of <paramref name="level"/> and at its end, where the next begins
    /// (experience.txt); null for a level the table does not have, or with no such table.
    /// </summary>
    /// <param name="level">The character's level, from 1 on.</param>
    public (long From, long To)? ExperienceOfLevel(int level)
    {
        // (Row "N" holds the experience at which level N + 1 begins, the same for every class.)
        if (level < 1 || GetTable("experience") is not { } table)
            return null;
        int name = table.GetRequiredColumnIndex("Level"), needed = table.GetRequiredColumnIndex("Amazon");
        long? from = null, to = null;
        for (var row = 0; row < table.RowCount; row++)
        {
            if (!int.TryParse(table.GetSpan(row, name), out var of))
                continue;
            if (of == level - 1)
                from = table.GetInt64(row, needed);
            else if (of == level)
                to = table.GetInt64(row, needed);
        }

        return from is { } start && to is { } end && end > start ? (start, end) : null;
    }

    private static string ExcelPath(string name) => ExcelDirectory + name.ToLowerInvariant() + ".txt";


    /// <summary>The game rows of a table: rows whose key cell is empty or is the <c>Expansion</c> divider are left out.</summary>
    private static IEnumerable<int> GameRows(ExcelTable table, int keyColumn = 0)
    {
        for (var row = 0; row < table.RowCount; row++)
        {
            var key = table.GetSpan(row, keyColumn);
            if (key.IsEmpty || key.SequenceEqual("Expansion"))
                continue;
            yield return row;
        }
    }

    private static int Optional(ExcelTable table, int row, int column, int missing = 0) =>
        column < 0 ? missing : table.ParseInt32(row, column);

    private static bool Flag(ExcelTable table, int row, int column) => column >= 0 && table.ParseInt32(row, column) != 0;

    private GameTable<AreaId, LevelInfo> LoadLevels()
    {
        var t = GetRequiredTable("levels");
        int id = t.GetRequiredColumnIndex("Id"), nameKey = t.GetRequiredColumnIndex("LevelName"), name = t.GetColumnIndex("Name");
        int act = t.GetColumnIndex("Act"), drlg = t.GetColumnIndex("DrlgType"), type = t.GetColumnIndex("LevelType"), wp = t.GetColumnIndex("Waypoint");
        // D2R names them MonLvlEx, MonLvlEx(N), MonLvlEx(H) (and MonLvl... for classic); 1.13 MonLvl1Ex to MonLvl3Ex.
        int Column(params string[] names) => names.Select(t.GetColumnIndex).FirstOrDefault(c => c >= 0, -1);
        int mon1 = Column("MonLvlEx", "MonLvl1Ex", "MonLvl", "MonLvl1");
        int mon2 = Column("MonLvlEx(N)", "MonLvl2Ex", "MonLvl(N)", "MonLvl2");
        int mon3 = Column("MonLvlEx(H)", "MonLvl3Ex", "MonLvl(H)", "MonLvl3");
        int Most(int r, string suffix) => Optional(t, r, t.GetColumnIndex("MonUMax" + suffix));
        double Packs(int r, string suffix) =>
            (Optional(t, r, t.GetColumnIndex("MonUMin" + suffix)) + Optional(t, r, t.GetColumnIndex("MonUMax" + suffix))) / 2.0;
        var records = GameRows(t).Select(r => new LevelInfo(
            (AreaId)t.ParseInt32(r, id), t.GetString(r, name), t.GetString(r, nameKey), (ActId)Optional(t, r, act),
            Optional(t, r, drlg), Optional(t, r, type), Optional(t, r, wp, 255))
        {
            MonsterLevels = (Optional(t, r, mon1), Optional(t, r, mon2), Optional(t, r, mon3)),
            LeaderPacks = (Packs(r, ""), Packs(r, "(N)"), Packs(r, "(H)")),
            MostLeaderPacks = (Most(r, ""), Most(r, "(N)"), Most(r, "(H)")),
            WallsStopTeleport = Optional(t, r, t.GetColumnIndex("Teleport"), 1) == 2,
        });
        return new GameTable<AreaId, LevelInfo>(records, l => l.Id);
    }

    private GameTable<MonsterId, MonsterInfo> LoadMonsters()
    {
        var t = GetRequiredTable("monstats");
        int code = t.GetRequiredColumnIndex("Id"), nameKey = t.GetColumnIndex("NameStr");
        int ai = t.GetColumnIndex("AI"), spawn = t.GetColumnIndex("spawn"), explodes = t.GetColumnIndex("deathDmg"), killable = t.GetColumnIndex("killable");
        var skills = Enumerable.Range(1, 8).Select(n => t.GetColumnIndex("Skill" + n)).Where(c => c >= 0).ToArray();
        var boss = t.FindColumn("boss");
        var elements = Enumerable.Range(1, 3).Select(n => t.GetColumnIndex($"El{n}Type")).Where(c => c >= 0).ToArray();
        // (Poison from its skills and their missiles too: skills.txt's and missiles.txt's EType pois and ELen, frames.)
        var poisonOf = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        static void PoisonRows(ExcelTable? table, string key, string[] missileColumns, Dictionary<string, int> into, Func<string, int>? missile)
        {
            if (table is null || table.FindColumn(key) is var k && k < 0 || table.FindColumn("EType") is var e && e < 0 || table.FindColumn("ELen") is var l && l < 0)
                return;
            var shots = missileColumns.Select(c => table.FindColumn(c)).Where(c => c >= 0).ToArray();
            for (var row = 0; row < table.RowCount; row++)
            {
                var own = table.GetString(row, e) == "pois" ? table.GetInt32(row, l) : 0;
                var fired = missile is null ? 0 : shots.Select(c => missile(table.GetString(row, c))).DefaultIfEmpty(0).Max();
                if (Math.Max(own, fired) > 0)
                    into[table.GetString(row, k)] = Math.Max(own, fired);
            }
        }
        var missilePoison = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        PoisonRows(GetTable("missiles"), "Missile", ["SubMissile1", "SubMissile2", "SubMissile3"], missilePoison, null);
        PoisonRows(GetTable("skills"), "skill", ["srvmissile", "srvmissilea", "srvmissileb", "srvmissilec", "cltmissile", "cltmissilea"], poisonOf,
            m => missilePoison.GetValueOrDefault(m));
        // (Its curses: a skill whose auratargetstate is a state states.txt marks a curse: an Oblivion Knight's Decrepify, a
        // Succubus witch's Amplify Damage and Weaken.)
        var cursing = CursingSkills();
        var chilling = ColdSkills();
        var stunning = StunningSkills();
        var regenerates = t.GetColumnIndex("DamageRegen");
        // (What a monster's blows fire: a Bone Mage's bolt, a frost archer's arrow, no skill but the blow itself with the element of El1Type. Baal's second
        // wave in Hell is eleven of them, taken for no cold casters: run4281 22:36:16, 27 December 2026.)
        var fires = new[] { "MissA1", "MissA2", "MissS1", "MissSQ" }.Select(n => t.GetColumnIndex(n)).Where(c => c >= 0).ToArray();
        var healing = HealingSkills();
        var blowing = CorpseBlasts();
        var body = t.GetColumnIndex("MonStatsEx");
        var widths = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (GetTable("monstats2") is { } bodies)
            for (var row = 0; row < bodies.RowCount; row++)
                widths.TryAdd(bodies.GetString(row, "Id"), bodies.GetInt32(row, "SizeX"));
        var aiParameters = Enumerable.Range(1, 8).Select(n => t.GetColumnIndex($"aip{n}")).ToArray();
        var records = GameRows(t, code).Select((r, i) =>
        {
            var spawned = t.GetString(r, spawn);
            int PoisonIn(string suffix) => Enumerable.Range(1, 3)
                    .Select(n => (Type: t.GetColumnIndex($"El{n}Type"), Dur: t.GetColumnIndex($"El{n}Dur{suffix}")))
                    .Where(c => c.Type >= 0 && c.Dur >= 0 && t.GetString(r, c.Type) == "pois").Select(c => t.GetInt32(r, c.Dur))
                    .Concat(skills.Select(c => poisonOf.GetValueOrDefault(t.GetString(r, c)))).DefaultIfEmpty(0).Max();
            return new MonsterInfo((MonsterId)i, t.GetString(r, code), t.GetString(r, nameKey))
            {
                Ai = t.GetString(r, ai),
                AiParameters = AiParameters.From([.. aiParameters.Select(c => c < 0 ? 0 : t.GetInt32(r, c))]),
                Spawn = spawned,
                IsSummoner = spawned.Length > 0 || skills.Any(c => SummoningSkills.Contains(t.GetString(r, c))),
                Width = body >= 0 && widths.GetValueOrDefault(t.GetString(r, body)) is > 0 and var wide ? wide : 2,
                IsBoss = boss >= 0 && t.GetInt32(r, boss) != 0,
                ExplodesOnDeath = t.GetInt32(r, explodes) != 0 || t.GetString(r, ai).Equals(RunsUpToBlowUp, StringComparison.OrdinalIgnoreCase),
                HealsPerSecond = regenerates < 0 ? 0 : t.GetInt32(r, regenerates) * 25 / 4096.0,
                Killable = killable < 0 || t.GetInt32(r, killable) != 0,
                DrainsMana = elements.Any(c => t.GetString(r, c) == "mana"),
                Curses = skills.Any(c => cursing.Contains(t.GetString(r, c))),
                HealsOthers = skills.Any(c => healing.Contains(t.GetString(r, c))),
                BlowsUpCorpses = skills.Select(c => blowing.GetValueOrDefault(t.GetString(r, c))).DefaultIfEmpty(0).Max(),
                Poisons = elements.Any(c => t.GetString(r, c) == "pois"),
                CastsCold = skills.Any(c => chilling.Contains(t.GetString(r, c)))
                    || fires.Any(c => t.GetString(r, c).Length > 0) && elements.Any(c => t.GetString(r, c) is "cold" or "frze"),
                Stuns = elements.Any(c => t.GetString(r, c) == "stun") || skills.Any(c => stunning.Contains(t.GetString(r, c))),
                PoisonFrames = new PoisonFrames(PoisonIn(""), PoisonIn("(N)"), PoisonIn("(H)")),
                Resistances = ReadResistances(t, r, ""),
                ResistancesNightmare = ReadResistances(t, r, "(N)"),
                ResistancesHell = ReadResistances(t, r, "(H)"),
            };
        }).ToList();
        var byCode = records.GroupBy(m => m.Code, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        // (A chain back to itself, in a mod's tables, ends at what was met already.)
        int Rank(MonsterInfo m, HashSet<string> met) =>
            !m.IsSummoner || !met.Add(m.Code) ? 0 : 1 + (byCode.TryGetValue(m.Spawn, out var made) ? Rank(made, met) : 0);
        return new GameTable<MonsterId, MonsterInfo>(records.Select(m => m with { MakerRank = Rank(m, new HashSet<string>(StringComparer.OrdinalIgnoreCase)) }), m => m.Id);
    }

    // The skills whose blow stuns: the element stun, or Smite's own way of striking (srvdofunc 150), which no element tells of.
    private HashSet<string> StunningSkills()
    {
        const int smites = 150;
        if (GetTable("skills") is not { } skills || skills.FindColumn("skill") is not (>= 0 and var skill))
            return new HashSet<string>(StringComparer.Ordinal);
        var (element, does) = (skills.FindColumn("EType"), skills.FindColumn("srvdofunc"));
        return Enumerable.Range(0, skills.RowCount)
            .Where(row => element >= 0 && skills.GetString(row, element) == "stun" || does >= 0 && skills.GetInt32(row, does) == smites)
            .Select(row => skills.GetString(row, skill)).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    // The skills that do cold damage: their own element, or that of a missile of theirs or of what it breaks into (MonBlizzard's own row and
    // its monblizcenter name none, the monbliz1 it rains does).
    private HashSet<string> ColdSkills()
    {
        static bool Cold(ExcelTable t, int row) => t.FindColumn("EType") is >= 0 and var e && t.GetString(row, e) == "cold";
        static int[] Named(ExcelTable t, params string[] columns) => [.. columns.Select(c => t.FindColumn(c)).Where(c => c >= 0)];
        var (missiles, skills) = (GetTable("missiles"), GetTable("skills"));
        var cold = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (missiles is not null && missiles.FindColumn("Missile") is >= 0 and var name)
        {
            var own = Enumerable.Range(0, missiles.RowCount).Where(r => Cold(missiles, r)).Select(r => missiles.GetString(r, name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var parts = Named(missiles, "SubMissile1", "SubMissile2", "SubMissile3", "HitSubMissile1", "HitSubMissile2");
            cold.UnionWith(own);
            cold.UnionWith(Enumerable.Range(0, missiles.RowCount).Where(r => parts.Any(c => own.Contains(missiles.GetString(r, c)))).Select(r => missiles.GetString(r, name)));
        }

        var found = new HashSet<string>(StringComparer.Ordinal);
        if (skills is null || skills.FindColumn("skill") is not (>= 0 and var skill))
            return found;
        var shots = Named(skills, "srvmissile", "srvmissilea", "srvmissileb", "srvmissilec");
        for (var row = 0; row < skills.RowCount; row++)
        {
            if (Cold(skills, row) || shots.Any(c => cold.Contains(skills.GetString(row, c))))
                found.Add(skills.GetString(row, skill));
        }

        return found;
    }

    // A row's resistances in one difficulty: the Res* columns with the difficulty's suffix ("", "(N)", "(H)").
    private static Resistances ReadResistances(ExcelTable t, int row, string suffix)
    {
        int Read(string name) => Optional(t, row, t.GetColumnIndex("Res" + name + suffix));
        return new Resistances(Read("Dm"), Read("Ma"), Read("Fi"), Read("Li"), Read("Co"), Read("Po"));
    }

    // Monster skills (skills.txt names) that make more monsters.
    // The skills that lay a curse: skills.txt's auratargetstate one of the states states.txt's curse column marks.
    // The skills that heal another monster: skills.txt's srvdofunc 96, the game's own function for it (the Zakarum priests' and the
    // Council's ZakarumHeal, Bestow).
    private const int HealOtherFunction = 96;

    // And missiles.txt's pSrvHitFunc 43, by the missile the skill makes (the Overseers' Healing Vortex: a Hell Whip at 1 % of its life healed itself to 19 % under
    // twenty-three bursts of Tornado; run4405 05:26:27-05:26:51, 29 December 2026).
    private const int HealingHit = 43;

    // monstats.txt's AI of the minions an Overseer whips into a frenzy: they run up and blow up, though their deathDmg column is empty.
    // (d2emu.com/db/monster/overseer, diablo2.diablowiki.net/Suicide_Minion.)
    private const string RunsUpToBlowUp = "SuicideMinion";

    private HashSet<string> HealingSkills()
    {
        var healing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (GetTable("skills") is not { } skills || skills.FindColumn("skill") is var name && name < 0 || skills.FindColumn("srvdofunc") is var func && func < 0)
            return healing;
        var missile = skills.FindColumn("srvmissile");
        HashSet<string> heals = GetTable("missiles") is { } missiles && missiles.FindColumn("Missile") is >= 0 and var made && missiles.FindColumn("pSrvHitFunc") is >= 0 and var hit
            ? new(Enumerable.Range(0, missiles.RowCount).Where(r => missiles.GetInt32(r, hit) == HealingHit).Select(r => missiles.GetString(r, made)), StringComparer.OrdinalIgnoreCase)
            : [];
        for (var row = 0; row < skills.RowCount; row++)
        {
            if (skills.GetInt32(row, func) == HealOtherFunction || missile >= 0 && heals.Contains(skills.GetString(row, missile)))
                healing.Add(skills.GetString(row, name));
        }

        return healing;
    }

    // The skills that blow a corpse up, and the most a blast does in percent of its life: skills.txt's srvdofunc 55 and Param2.
    private const int BlowUpCorpseFunction = 55;

    private Dictionary<string, int> CorpseBlasts()
    {
        var blasts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (GetTable("skills") is not { } skills || skills.FindColumn("skill") is var name && name < 0 || skills.FindColumn("srvdofunc") is var func && func < 0
            || skills.FindColumn("Param2") is var most && most < 0)
            return blasts;
        for (var row = 0; row < skills.RowCount; row++)
        {
            if (skills.GetInt32(row, func) == BlowUpCorpseFunction)
                blasts[skills.GetString(row, name)] = skills.GetInt32(row, most);
        }

        return blasts;
    }

    private HashSet<string> CursingSkills()
    {
        var cursing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (GetTable("states") is not { } states || GetTable("skills") is not { } skills || states.FindColumn("curse") is var curse && curse < 0
            || skills.FindColumn("auratargetstate") is var target && target < 0)
            return cursing;
        var curseStates = Enumerable.Range(0, states.RowCount).Where(r => states.GetInt32(r, curse) != 0).Select(r => states.GetString(r, "state")).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var row = 0; row < skills.RowCount; row++)
        {
            if (skills.GetString(row, target) is { Length: > 0 } state && curseStates.Contains(state))
                cursing.Add(skills.GetString(row, "skill"));
        }

        return cursing;
    }

    private static readonly FrozenSet<string> SummoningSkills = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Resurrect", "Resurrect2", "Nest", "MagottLay" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private GameTable<int, SuperUniqueInfo> LoadSuperUniques()
    {
        var t = GetRequiredTable("superuniques");
        int code = t.GetRequiredColumnIndex("Superunique"), nameKey = t.GetColumnIndex("Name"), monster = t.GetColumnIndex("Class");
        int mod1 = t.GetColumnIndex("Mod1"), mod2 = t.GetColumnIndex("Mod2"), mod3 = t.GetColumnIndex("Mod3");
        var records = GameRows(t, code).Select((r, i) => new SuperUniqueInfo(i, t.GetString(r, code), t.GetString(r, nameKey), t.GetString(r, monster))
        {
            Mods = (Optional(t, r, mod1), Optional(t, r, mod2), Optional(t, r, mod3)),
            Guards = Optional(t, r, t.GetColumnIndex("MaxGrp")),
        });
        return new GameTable<int, SuperUniqueInfo>(records, s => s.Index);
    }

    private GameTable<ObjectId, ObjectInfo> LoadObjects()
    {
        var t = GetRequiredTable("objects");
        int id = t.FindColumn("*ID", "Id"), nameKey = t.GetRequiredColumnIndex("Name");
        int sizeX = t.GetColumnIndex("SizeX"), sizeY = t.GetColumnIndex("SizeY"), collision = t.GetColumnIndex("HasCollision0"), used = t.GetColumnIndex("HasCollision1");
        int selectable = t.GetColumnIndex("Selectable0"), opening = t.GetColumnIndex("Selectable1"), open = t.GetColumnIndex("Selectable2"), operate = t.GetColumnIndex("OperateFn");
        int left = t.GetColumnIndex("Left"), top = t.GetColumnIndex("Top"), width = t.GetColumnIndex("Width"), height = t.GetColumnIndex("Height");
        int xOffset = t.GetColumnIndex("Xoffset"), yOffset = t.GetColumnIndex("Yoffset");
        var records = GameRows(t).Select((r, i) => new ObjectInfo(
            (ObjectId)(id < 0 ? i : t.ParseInt32(r, id)), t.GetString(r, nameKey), Optional(t, r, sizeX), Optional(t, r, sizeY),
            Flag(t, r, collision), Flag(t, r, selectable), Optional(t, r, operate))
        {
            Selection = new SelectionBox(Optional(t, r, left), Optional(t, r, top), Optional(t, r, width), Optional(t, r, height)),
            DrawOffset = (Optional(t, r, xOffset), Optional(t, r, yOffset)),
            UsedOnceOpen = Flag(t, r, selectable) && opening >= 0 && !Flag(t, r, opening) && Flag(t, r, open),
            GivesWayWhenUsed = used >= 0 && Flag(t, r, collision) && Flag(t, r, selectable) && !Flag(t, r, used),
        });
        return new GameTable<ObjectId, ObjectInfo>(records, o => o.Id);
    }

    private GameTable<int, WarpInfo> LoadWarps()
    {
        var t = GetRequiredTable("lvlwarp");
        int id = t.GetRequiredColumnIndex("Id"), name = t.GetColumnIndex("Name");
        int x = t.GetColumnIndex("SelectX"), y = t.GetColumnIndex("SelectY"), dx = t.GetColumnIndex("SelectDX"), dy = t.GetColumnIndex("SelectDY");
        var records = GameRows(t, id).Select(r => new WarpInfo(t.ParseInt32(r, id), name < 0 ? "" : t.GetString(r, name),
            new SelectionBox(Optional(t, r, x), Optional(t, r, y), Optional(t, r, dx), Optional(t, r, dy))));
        return new GameTable<int, WarpInfo>(records, w => w.Id);
    }

    private GameTable<ItemId, ItemInfo> LoadItems()
    {
        var records = new List<ItemInfo>();
        foreach (var (file, kind) in new[] { ("weapons", ItemKind.Weapon), ("armor", ItemKind.Armor), ("misc", ItemKind.Misc) })
        {
            var t = GetRequiredTable(file);
            int code = t.GetRequiredColumnIndex("code"), type = t.GetRequiredColumnIndex("type");
            int width = t.GetRequiredColumnIndex("invwidth"), height = t.GetRequiredColumnIndex("invheight");
            int name = t.GetColumnIndex("name"), nameKey = t.GetColumnIndex("namestr"), minac = t.GetColumnIndex("minac"), maxac = t.GetColumnIndex("maxac");
            // The tier codes come as a set: without normcode (misc.txt) the item has none.
            int norm = t.GetColumnIndex("normcode");
            int uber = norm < 0 ? -1 : t.GetColumnIndex("ubercode"), ultra = norm < 0 ? -1 : t.GetColumnIndex("ultracode");
            int levelReq = t.GetColumnIndex("levelreq"), strReq = t.GetColumnIndex("reqstr"), dexReq = t.GetColumnIndex("reqdex");
            int minDam = t.GetColumnIndex("mindam"), maxDam = t.GetColumnIndex("maxdam");
            int twoMinDam = t.GetColumnIndex("2handmindam"), twoMaxDam = t.GetColumnIndex("2handmaxdam"), twoHanded = t.GetColumnIndex("2handed");
            int quest = t.GetColumnIndex("quest"), sockets = t.GetColumnIndex("gemsockets"), maxStack = t.GetColumnIndex("maxstack"), cost = t.GetColumnIndex("cost");
            int level = t.GetColumnIndex("level"), magicLevel = t.GetColumnIndex("magic lvl");
            foreach (var r in GameRows(t))
            {
                records.Add(new ItemInfo(
                    (ItemId)records.Count, kind, t.GetString(r, name), t.GetString(r, nameKey), t.GetString(r, code),
                    t.GetString(r, norm), t.GetString(r, uber), t.GetString(r, ultra), t.GetString(r, type),
                    t.ParseInt32(r, width), t.ParseInt32(r, height), Optional(t, r, minac), Optional(t, r, maxac))
                {
                    Level = Optional(t, r, level),
                    MagicLevel = Optional(t, r, magicLevel),
                    RequiredLevel = Optional(t, r, levelReq),
                    RequiredStrength = Optional(t, r, strReq),
                    RequiredDexterity = Optional(t, r, dexReq),
                    MinDamage = Optional(t, r, minDam),
                    MaxDamage = Optional(t, r, maxDam),
                    TwoHandedMinDamage = Optional(t, r, twoMinDam),
                    TwoHandedMaxDamage = Optional(t, r, twoMaxDam),
                    IsTwoHanded = Flag(t, r, twoHanded),
                    IsQuest = Optional(t, r, quest) > 0,
                    MaxSockets = Optional(t, r, sockets),
                    MaxStack = Optional(t, r, maxStack),
                    Cost = Optional(t, r, cost),
                });
            }
        }

        return new GameTable<ItemId, ItemInfo>(records, i => i.Id);
    }

    private IReadOnlyDictionary<ItemId, PotionInfo> LoadPotions()
    {
        var t = GetRequiredTable("misc");
        int code = t.GetRequiredColumnIndex("code"), length = t.GetRequiredColumnIndex("len");
        int stat = t.GetRequiredColumnIndex("stat1"), amount = t.GetRequiredColumnIndex("calc1");
        var potions = new Dictionary<ItemId, PotionInfo>();
        foreach (var r in GameRows(t))
        {
            if (!_itemsByCode.Value.TryGetValue(t.GetString(r, code), out var item))
                continue;
            var seconds = Optional(t, r, length) / 25.0;
            // (The stats' names as misc.txt has them: "hpregen" and "manarecovery" over the length, "hitpoints" at once, a percent.)
            PotionInfo? potion = t.GetString(r, stat) switch
            {
                "hpregen" => new(item.Id, Game.PotionType.Healing, t.ParseInt32(r, amount), seconds, 0),
                "manarecovery" => new(item.Id, Game.PotionType.Mana, t.ParseInt32(r, amount), seconds, 0),
                "hitpoints" => new(item.Id, Game.PotionType.Rejuvenation, 0, 0, t.ParseInt32(r, amount)),
                _ => null,
            };
            if (potion is not null)
                potions[item.Id] = potion;
        }

        return potions.ToFrozenDictionary();
    }

    private IReadOnlyDictionary<CharacterClass, PotionShares> LoadPotionShares()
    {
        var t = GetRequiredTable("charstats");
        int name = t.GetRequiredColumnIndex("class"), life = t.GetRequiredColumnIndex("HealthPotionPercent"), mana = t.GetRequiredColumnIndex("ManaPotionPercent");
        var shares = new Dictionary<CharacterClass, PotionShares>();
        foreach (var r in GameRows(t))
        {
            if (Enum.TryParse<CharacterClass>(t.GetString(r, name), out var @class))
                shares[@class] = new PotionShares(t.ParseInt32(r, life), t.ParseInt32(r, mana));
        }

        return shares.ToFrozenDictionary();
    }

    private IReadOnlyDictionary<CharacterClass, int> LoadAttackRatingBonus() => ByClass("ToHitFactor");

    private IReadOnlyDictionary<CharacterClass, int> LoadManaRecovery() => ByClass("ManaRegen");

    // A number of charstats.txt by class.
    private IReadOnlyDictionary<CharacterClass, int> ByClass(string column)
    {
        var t = GetRequiredTable("charstats");
        int name = t.GetRequiredColumnIndex("class"), number = t.GetRequiredColumnIndex(column);
        var by = new Dictionary<CharacterClass, int>();
        foreach (var r in GameRows(t))
        {
            if (Enum.TryParse<CharacterClass>(t.GetString(r, name), out var @class))
                by[@class] = t.ParseInt32(r, number);
        }

        return by.ToFrozenDictionary();
    }

    private GameTable<string, ItemTypeInfo> LoadItemTypes()
    {
        var t = GetRequiredTable("itemtypes");
        int name = t.GetRequiredColumnIndex("ItemType"), code = t.GetRequiredColumnIndex("Code");
        int throwable = t.GetRequiredColumnIndex("Throwable"), beltable = t.GetRequiredColumnIndex("Beltable");
        int equiv1 = t.GetColumnIndex("Equiv1"), equiv2 = t.GetColumnIndex("Equiv2");
        var classColumn = t.GetColumnIndex("Class");
        var shoots = t.GetColumnIndex("Shoots");
        int low = t.FindColumn("MaxSockets1", "MaxSock1"), middle = t.FindColumn("MaxSockets2", "MaxSock25"), high = t.FindColumn("MaxSockets3", "MaxSock40");
        int lowUpTo = t.GetColumnIndex("MaxSocketsLevelThreshold1"), middleUpTo = t.GetColumnIndex("MaxSocketsLevelThreshold2");
        var records = GameRows(t, name).Select((r, i) => new ItemTypeInfo(
            i, t.GetString(r, name), t.GetString(r, code), t.GetString(r, equiv1), t.GetString(r, equiv2),
            Flag(t, r, throwable), Flag(t, r, beltable)) { Class = t.GetString(r, classColumn), Shoots = shoots < 0 ? "" : t.GetString(r, shoots),
                MaxSockets = new SocketsByLevel(Optional(t, r, low), lowUpTo < 0 ? 25 : Optional(t, r, lowUpTo), Optional(t, r, middle),
                    middleUpTo < 0 ? 40 : Optional(t, r, middleUpTo), Optional(t, r, high)),
            });
        return new GameTable<string, ItemTypeInfo>(records, it => it.Code.Length > 0 ? it.Code : null, StringComparer.Ordinal);
    }

    private GameTable<SkillId, SkillInfo> LoadSkills()
    {
        var t = GetRequiredTable("skills");
        int id = t.FindColumn("*Id", "Id");
        if (id < 0)
            t.GetRequiredColumnIndex("*Id"); // throws, naming the D2R column
        int name = t.GetRequiredColumnIndex("skill"), left = t.GetColumnIndex("leftskill"), right = t.GetColumnIndex("rightskill"); // rightskill is D2R only
        int charClass = t.GetColumnIndex("charclass"), desc = t.GetColumnIndex("skilldesc");
        int mana = t.GetColumnIndex("mana"), lvlMana = t.GetColumnIndex("lvlmana"), shift = t.GetColumnIndex("manashift"), minMana = t.GetColumnIndex("minmana");
        int reqLevel = t.GetColumnIndex("reqlevel");
        int[] reqSkill = [t.GetColumnIndex("reqskill1"), t.GetColumnIndex("reqskill2"), t.GetColumnIndex("reqskill3")];
        int[] weapons = [t.GetColumnIndex("itypea1"), t.GetColumnIndex("itypea2"), t.GetColumnIndex("itypea3")];
        int[] excluded = [t.GetColumnIndex("etypea1"), t.GetColumnIndex("etypea2")];
        var rows = GameRows(t, name).ToArray();
        var element = t.GetColumnIndex("EType");
        // reqskill columns name the skill column: resolve them once every row's id is known.
        var idsByName = new Dictionary<string, SkillId>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rows)
            idsByName.TryAdd(t.GetString(r, name), SkillIdOf(t, r, id));
        var records = rows.Select(r => new SkillInfo(
            SkillIdOf(t, r, id), t.GetString(r, name), t.GetString(r, charClass), t.GetString(r, desc),
            Flag(t, r, left), Flag(t, r, right))
        {
            Element = element < 0 ? "" : t.GetString(r, element),
            Mana = Optional(t, r, mana),
            ManaPerLevel = Optional(t, r, lvlMana),
            ManaShift = Optional(t, r, shift),
            MinimumMana = Optional(t, r, minMana),
            RequiredLevel = Optional(t, r, reqLevel),
            RequiredSkills = RequiredSkillsOf(t, r, reqSkill, idsByName),
            Weapons = CodesOf(t, r, weapons),
            ExcludedWeapons = CodesOf(t, r, excluded),
        });
        return new GameTable<SkillId, SkillInfo>(records, s => s.Id);
    }

    // The skills a row's reqskill columns name; the shared empty array when there are none, so records with no
    // requirement stay equal to records built without the property.
    private static IReadOnlyList<SkillId> RequiredSkillsOf(ExcelTable t, int row, int[] columns, Dictionary<string, SkillId> idsByName)
    {
        var ids = columns.Where(c => c >= 0).Select(c => t.GetString(row, c).Trim())
            .Where(n => n.Length > 0 && idsByName.ContainsKey(n)).Select(n => idsByName[n]).ToArray();
        return ids.Length == 0 ? Array.Empty<SkillId>() : ids;
    }

    // The item type codes a row's columns name (stage 47: a skill's itypea and etypea); the shared empty array when there
    // are none, so records without them stay equal to records built without the property.
    private static IReadOnlyList<string> CodesOf(ExcelTable t, int row, int[] columns)
    {
        var codes = columns.Where(c => c >= 0).Select(c => t.GetString(row, c).Trim()).Where(c => c.Length > 0).ToArray();
        return codes.Length == 0 ? Array.Empty<string>() : codes;
    }

    // The game keeps skill ids in 16 bits: a larger id is malformed for this column.
    private static SkillId SkillIdOf(ExcelTable t, int row, int column)
    {
        var value = t.ParseInt32(row, column);
        if (value is < short.MinValue or > short.MaxValue)
        {
            throw new InvalidDataException(
                $"{t.Name}: row {row}, column '{t.Columns[column]}' has '{t.GetString(row, column)}', which is not a 16-bit skill id.");
        }
        return (SkillId)value;
    }

    private IReadOnlyDictionary<string, PropertyInfo> LoadProperties()
    {
        var t = GetRequiredTable("properties");
        var code = t.GetRequiredColumnIndex("code");
        var columns = Enumerable.Range(1, 7).Select(i => (Func: t.GetColumnIndex($"func{i}"), Stat: t.GetColumnIndex($"stat{i}"), Val: t.GetColumnIndex($"val{i}")))
            .Where(c => c.Func >= 0).ToArray();
        var properties = new Dictionary<string, PropertyInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in GameRows(t, code))
        {
            var effects = columns.Where(c => !t.IsEmpty(r, c.Func))
                .Select(c => (t.ParseInt32(r, c.Func), c.Stat < 0 ? "" : t.GetString(r, c.Stat), Optional(t, r, c.Val))).ToArray();
            properties.TryAdd(t.GetString(r, code), new PropertyInfo(t.GetString(r, code), effects));
        }

        return properties;
    }

    private IReadOnlyDictionary<string, StatId> LoadStatIds()
    {
        var t = GetRequiredTable("itemstatcost");
        int name = t.GetRequiredColumnIndex("Stat"), id = t.FindColumn("*ID", "ID");
        var ids = new Dictionary<string, StatId>(StringComparer.OrdinalIgnoreCase);
        var row = 0;
        foreach (var r in GameRows(t, name))
            ids.TryAdd(t.GetString(r, name), (StatId)(id >= 0 ? t.ParseInt32(r, id) : row++));
        return ids;
    }

    // Properties from groups of columns named with a prefix and a number: "T1Code1", "T1Param1", "T1Min1", "T1Max1".
    private static IReadOnlyList<ItemProperty> PropertiesOf(ExcelTable t, int row, Func<int, string> name, int count)
    {
        var properties = new List<ItemProperty>();
        for (var i = 1; i <= count; i++)
        {
            int code = t.GetColumnIndex(name(i) + "Code"), param = t.GetColumnIndex(name(i) + "Param");
            int min = t.GetColumnIndex(name(i) + "Min"), max = t.GetColumnIndex(name(i) + "Max");
            if (code < 0 || t.IsEmpty(row, code))
                continue;
            properties.Add(new ItemProperty(t.GetString(row, code), param < 0 ? "" : t.GetString(row, param), Optional(t, row, min), Optional(t, row, max)));
        }

        return properties;
    }

    private IReadOnlyList<RunewordInfo> LoadRunewords()
    {
        var t = GetRequiredTable("runes");
        int key = t.GetRequiredColumnIndex("Name"), name = t.FindColumn("*Rune Name", "Rune Name"), complete = t.GetColumnIndex("complete");
        var types = Enumerable.Range(1, 6).Select(i => t.GetColumnIndex($"itype{i}")).Where(c => c >= 0).ToArray();
        var excluded = Enumerable.Range(1, 3).Select(i => t.GetColumnIndex($"etype{i}")).Where(c => c >= 0).ToArray();
        var runes = Enumerable.Range(1, 6).Select(i => t.GetColumnIndex($"Rune{i}")).Where(c => c >= 0).ToArray();
        var byCode = _itemsByCode.Value;
        return GameRows(t, key).Select(r => new RunewordInfo(
            t.GetString(r, key),
            name >= 0 ? t.GetString(r, name) : t.GetString(r, key),
            Flag(t, r, complete),
            types.Select(c => t.GetString(r, c)).Where(s => s.Length > 0).ToArray(),
            excluded.Select(c => t.GetString(r, c)).Where(s => s.Length > 0).ToArray(),
            runes.Select(c => t.GetString(r, c)).Where(s => s.Length > 0).Select(c => byCode.TryGetValue(c, out var item) ? item.Id : (ItemId)(-1)).ToArray(),
            RunewordProperties(t, r).ToArray())).ToArray();
    }

    // runes.txt's T1Code1..T1Code7 (one prefix with the number after "Code").
    private static IEnumerable<ItemProperty> RunewordProperties(ExcelTable t, int row)
    {
        for (var i = 1; i <= 7; i++)
        {
            int code = t.GetColumnIndex($"T1Code{i}"), param = t.GetColumnIndex($"T1Param{i}");
            int min = t.GetColumnIndex($"T1Min{i}"), max = t.GetColumnIndex($"T1Max{i}");
            if (code < 0 || t.IsEmpty(row, code))
                continue;
            yield return new ItemProperty(t.GetString(row, code), param < 0 ? "" : t.GetString(row, param), Optional(t, row, min), Optional(t, row, max));
        }
    }

    private IReadOnlyDictionary<ItemId, GemInfo> LoadGems()
    {
        var t = GetRequiredTable("gems");
        var code = t.GetRequiredColumnIndex("code");
        var byCode = _itemsByCode.Value;
        var gems = new Dictionary<ItemId, GemInfo>();
        foreach (var r in GameRows(t, code))
        {
            if (!byCode.TryGetValue(t.GetString(r, code), out var item))
                continue;
            gems.TryAdd(item.Id, new GemInfo(item.Id,
                PropertiesOf(t, r, i => $"weaponMod{i}", 3), PropertiesOf(t, r, i => $"helmMod{i}", 3), PropertiesOf(t, r, i => $"shieldMod{i}", 3)));
        }

        return gems;
    }

    private GameTable<int, SetItemInfo> LoadSetItems()
    {
        var t = GetRequiredTable("setitems");
        int index = t.GetRequiredColumnIndex("index"), id = t.FindColumn("*ID", "ID"), set = t.GetColumnIndex("set"), item = t.GetColumnIndex("item");
        var row = 0;
        var records = GameRows(t, index).Select(r => new SetItemInfo(id >= 0 ? t.ParseInt32(r, id) : row++, t.GetString(r, index),
            set < 0 ? "" : t.GetString(r, set), item < 0 ? "" : t.GetString(r, item))
        {
            RequiredLevel = t.GetInt32(r, "lvl req"),
            Properties = Group(t, r, Enumerable.Range(1, 9).Select(i => ($"prop{i}", $"par{i}", $"min{i}", $"max{i}"))),
            // aprop1 with two of the set worn, aprop2 with three...
            Bonuses = Enumerable.Range(1, 5).SelectMany(n => new[] { "a", "b" }.SelectMany(x =>
                Group(t, r, [($"aprop{n}{x}", $"apar{n}{x}", $"amin{n}{x}", $"amax{n}{x}")]).Select(p => (n + 1, p)))).ToArray(),
        }).ToArray();
        return new GameTable<int, SetItemInfo>(records, s => s.Index);
    }

    private GameTable<string, SetInfo> LoadSets()
    {
        var t = GetRequiredTable("sets");
        var name = t.GetRequiredColumnIndex("index");
        var records = GameRows(t, name).Select(r => new SetInfo(t.GetString(r, name),
            Enumerable.Range(2, 4).SelectMany(n => new[] { "a", "b" }.SelectMany(x =>
                Group(t, r, [($"PCode{n}{x}", $"PParam{n}{x}", $"PMin{n}{x}", $"PMax{n}{x}")]).Select(p => (n, p)))).ToArray(),
            Group(t, r, Enumerable.Range(1, 8).Select(i => ($"FCode{i}", $"FParam{i}", $"FMin{i}", $"FMax{i}"))))).ToArray();
        return new GameTable<string, SetInfo>(records, s => s.Name, StringComparer.Ordinal);
    }

    // Properties from named column groups (code, parameter, min, max), the empty ones left out.
    private static IReadOnlyList<ItemProperty> Group(ExcelTable t, int row, IEnumerable<(string Code, string Param, string Min, string Max)> columns)
    {
        var properties = new List<ItemProperty>();
        foreach (var (codeName, paramName, minName, maxName) in columns)
        {
            int code = t.GetColumnIndex(codeName), param = t.GetColumnIndex(paramName), min = t.GetColumnIndex(minName), max = t.GetColumnIndex(maxName);
            if (code < 0 || t.IsEmpty(row, code))
                continue;
            properties.Add(new ItemProperty(t.GetString(row, code), param < 0 ? "" : t.GetString(row, param), Optional(t, row, min), Optional(t, row, max)));
        }

        return properties;
    }

    private GameTable<int, UniqueItemInfo> LoadUniqueItems()
    {
        var t = GetRequiredTable("uniqueitems");
        int index = t.GetRequiredColumnIndex("index"), id = t.FindColumn("*ID", "ID"), code = t.GetColumnIndex("code");
        var row = 0;
        var records = GameRows(t, index).Select(r => new UniqueItemInfo(id >= 0 ? t.ParseInt32(r, id) : row++, t.GetString(r, index),
            code < 0 ? "" : t.GetString(r, code))
        {
            RequiredLevel = t.GetInt32(r, "lvl req"),
            Properties = Group(t, r, Enumerable.Range(1, 12).Select(i => ($"prop{i}", $"par{i}", $"min{i}", $"max{i}"))),
        }).ToArray();
        return new GameTable<int, UniqueItemInfo>(records, u => u.Index);
    }

    private GameTable<string, SkillDescriptionInfo> LoadSkillDescriptions()
    {
        var t = GetRequiredTable("skilldesc");
        int name = t.GetRequiredColumnIndex("skilldesc"), page = t.GetRequiredColumnIndex("SkillPage"), row = t.GetRequiredColumnIndex("SkillRow");
        int column = t.GetRequiredColumnIndex("SkillColumn"), listRow = t.GetRequiredColumnIndex("ListRow"), icon = t.GetRequiredColumnIndex("IconCel");
        var records = GameRows(t, name).Select((r, i) => new SkillDescriptionInfo(
            i, t.GetString(r, name), t.ParseInt32(r, page), t.ParseInt32(r, row), t.ParseInt32(r, column), t.ParseInt32(r, listRow), t.ParseInt32(r, icon)));
        return new GameTable<string, SkillDescriptionInfo>(records, d => d.Name, StringComparer.Ordinal);
    }
}
