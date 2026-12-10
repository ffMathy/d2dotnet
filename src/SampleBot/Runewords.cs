using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;

/// <summary>
/// The runewords her runes can make, and what each would be worth: every runeword of the game data (runes.txt) whose
/// runes she owns (carried, stashed, in the cube), made up as an item (its base, its own properties, and the runes'
/// socket bonuses from gems.txt, at the middle of their ranges) and weighed like any gear: what her worn set, or the
/// mercenary's, gains with it. A normal or superior item with as many empty sockets as a runeword has runes is a base
/// for it: picked up, kept and bought when the runeword would be a clear upgrade, and the runes put in, in their order.
/// </summary>
internal sealed class Runewords(Bot bot)
{
    // Bases a rune did not go into (a Poleaxe for Malice: the click picked the Poleaxe up instead, every town visit).
    private readonly HashSet<UnitId> _refused = [];

    /// <summary>What a runeword must add (to her set, or the mercenary's score) to be made: about this much life's worth.</summary>
    public const double WorthMaking = 8;

    // Socket counts read at purchase or on the ground (a carried item's socket count does not always read), by the
    // item's fingerprint (its unit id changes with every game), kept in a file so a restart keeps its bases.
    private static readonly string SocketsFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "D2Dotnet", "known-sockets.txt");

    private static readonly Dictionary<string, int> KnownSockets = LoadSockets();

    /// <summary>
    /// What tells an item apart across games: its kind, quality, ethereal flag and its stats (but the socket count, which
    /// may not read, and durability, which wears).
    /// </summary>
    public static string Fingerprint(Item item) =>
        $"{item.Class}|{item.Quality}|{(item.IsEthereal ? "eth" : "")}|"
        + string.Join(",", item.Stats.Concat(item.BaseStats)
            .Where(s => s.Id is not (StatId.NumSockets or StatId.Durability or StatId.MaxDurability or StatId.Quantity))
            .Select(s => $"{(int)s.Id}.{s.Layer}={s.Value}").Distinct().Order(StringComparer.Ordinal));

    private static Dictionary<string, int> LoadSockets()
    {
        var known = new Dictionary<string, int>();
        try
        {
            foreach (var line in File.Exists(SocketsFile) ? File.ReadAllLines(SocketsFile) : [])
            {
                var at = line.LastIndexOf('=');
                if (at > 0 && int.TryParse(line[(at + 1)..], out var sockets))
                    known[line[..at]] = sockets;
            }
        }
        catch (IOException)
        {
        }

        return known;
    }

    private static void SaveSockets()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SocketsFile)!);
            File.WriteAllLines(SocketsFile, KnownSockets.Select(k => $"{k.Key}={k.Value}"));
        }
        catch (IOException)
        {
        }
    }

    private DateTime _loggedAt = DateTime.MinValue;

    /// <summary>The runes she owns and can use: carried, stashed or in the cube (not those in sockets), by kind.</summary>
    public Dictionary<ItemId, int> OwnedRunes(IReadOnlyList<Item>? items = null) =>
        (items ?? bot.Reader.ReadInventory().Items)
        .Where(i => ItemRules.IsRune(i) && i.Location is ItemLocation.Inventory or ItemLocation.Stash or ItemLocation.StackedStash or ItemLocation.Cube)
        .GroupBy(i => i.Class).ToDictionary(g => g.Key, g => g.Count());

    /// <summary>The enabled runewords whose runes she owns, every one as many times as the runes allow at least once.</summary>
    public IReadOnlyList<RunewordInfo> Makeable(IReadOnlyDictionary<ItemId, int> owned) =>
        bot.Data.Runewords.Where(r => r.Enabled && r.Runes.Count > 0
                                      && r.Runes.GroupBy(x => x).All(g => owned.GetValueOrDefault(g.Key) >= g.Count())).ToList();

    /// <summary>How many sockets the item has (null when it does not read).</summary>
    public static int? Sockets(Item item)
    {
        if (item.GetStat(StatId.NumSockets) is { } sockets)
        {
            // Read now: kept for when it does not (only normal and superior items: bases; not a base only planned, made up
            // by Wanted or CountessTarget with the runeword's socket count, which rewrote the file for every kind each
            // time the count weighed changed: 438 of its 772 lines were such, and a look at the runewords took 20 s).
            if (item.Quality is ItemQuality.Normal or ItemQuality.Superior && !item.IsRuneword && !IsPlanned(item))
                RememberSockets(item);
            return sockets;
        }

        // No sockets at all when the item is not flagged socketed (item data flag 0x800): the remembered count is only
        // for a socketed item whose count does not read. (A normal item's fingerprint is its base damage alone, the
        // same for every one of its kind: a socketless Spetum and Poleaxe were taken for the 3-socket ones seen
        // before, Malice was tried in them every town visit, and the rune click picked the base up instead.)
        if (!item.IsSocketed)
            return 0;
        return KnownSockets.TryGetValue(Fingerprint(item), out var known) ? known : null;
    }

    /// <summary>Remembers an item's socket count (from a shop or the ground, where it reads) for when it is carried, across restarts.</summary>
    public static void RememberSockets(Item item)
    {
        if (item.GetStat(StatId.NumSockets) is not { } sockets)
            return;
        var key = Fingerprint(item);
        if (KnownSockets.TryGetValue(key, out var known) && known == sockets)
            return;
        KnownSockets[key] = sockets;
        SaveSockets();
    }

    /// <summary>A base made up to weigh a runeword in (see <see cref="Planned"/>), not one in the game.</summary>
    public static bool IsPlanned(Item item) => item.Id.Value >= PlannedId;

    private const uint PlannedId = 0xFFFF0000u;

    /// <summary>A base of the kind made up to weigh a runeword in: normal, with the runeword's sockets and the kind's best defense.</summary>
    public static Item Planned(ItemInfo kind, int sockets) => new()
    {
        Id = new UnitId(PlannedId + (uint)kind.Id), Class = kind.Id, Info = kind, Quality = ItemQuality.Normal, IsIdentified = true,
        Stats = new StatList([new Stat(StatId.NumSockets, sockets), new Stat(StatId.Defense, kind.MaxDefense)]),
    };

    /// <summary>True when the item can take the runeword: a normal or superior item (not a runeword, not magic) of its types, with as many sockets as it has runes.</summary>
    public bool Fits(RunewordInfo runeword, Item item) =>
        item.Quality is ItemQuality.Normal or ItemQuality.Superior && !item.IsRuneword && item.TypeCode is { } type
        && Sockets(item) == runeword.Runes.Count
        && runeword.Types.Any(t => bot.Data.IsItemType(type, t))
        && !runeword.ExcludedTypes.Any(t => bot.Data.IsItemType(type, t));

    /// <summary>
    /// The item the runeword makes in the base: the base's own stats (defense, damage), the runeword's properties and
    /// the runes' bonuses for its kind (weapon, shield, else helm and armour), each at the middle of its range.
    /// </summary>
    public Item Made(RunewordInfo runeword, Item @base)
    {
        var slot = bot.Items.SlotOf(@base);
        var bonuses = runeword.Runes.SelectMany(r => bot.Data.Gems.TryGetValue(r, out var gem)
            ? slot == Slot.Weapon ? gem.Weapon : slot == Slot.Shield ? gem.Shield : gem.Helm
            : []);
        var added = bot.Data.StatsOf(runeword.Properties.Concat(bonuses));
        var stats = @base.Stats.Where(s => s.Id != StatId.NumSockets).Concat(added)
            .GroupBy(s => (s.Id, s.Layer)).Select(g => new Stat(g.Key.Id, g.Sum(s => s.Value), g.Key.Layer)).ToList();
        // Enhanced defense on the base's defense (ac%: Stealth has none, Ancients' Pledge 50).
        if (stats.FirstOrDefault(s => s.Id == StatId.EnhancedDefense) is { Value: > 0 } more && stats.FirstOrDefault(s => s.Id == StatId.Defense) is { } defense)
            stats[stats.IndexOf(defense)] = defense with { Value = defense.Value * (100 + more.Value) / 100 };
        return @base with { IsRuneword = true, IsIdentified = true, Stats = new StatList(stats) };
    }

    /// <summary>A runeword plan: the runeword, the base, what it adds, and for whom.</summary>
    public sealed record Plan(RunewordInfo Runeword, Item Base, double Gain, bool ForMercenary)
    {
        public override string ToString() =>
            $"{Runeword.Name} ({string.Join(" ", Runeword.Runes.Select(r => r.ToString().Replace("Rune", "")))}) in a {Base.Class}"
            + $" for {(ForMercenary ? "the mercenary" : "her")}, {Gain:+0;-0}";
    }

    /// <summary>The best runeword for a base with the runes owned (for her, or the mercenary), or null when none is worth making.</summary>
    public Plan? BestFor(Item @base, IReadOnlyDictionary<ItemId, int>? owned = null) => BestFor(@base, owned ?? OwnedRunes(), ReadWorn());

    /// <summary>The best runeword plan for each of the bases that has one, the runes and what is worn read once for them all.</summary>
    public List<Plan> BestFor(IEnumerable<Item> bases)
    {
        var (owned, worn) = (OwnedRunes(), ReadWorn());
        return bases.Select(b => BestFor(b, owned, worn)).OfType<Plan>().ToList();
    }

    // What a plan is weighed against: her, what she wears, the mercenary and what he wears. Read once for a batch of
    // bases: Wanted weighs hundreds, and the game's inventory and monsters read again for each had her stand in town.
    private sealed record Worn(MainPlayer Player, List<Item> Equipped, Monster? Mercenary, List<Item> Wears);

    private Worn ReadWorn()
    {
        var inventory = bot.Reader.ReadInventory();
        return new Worn(bot.Player(), inventory.Items.Where(i => i.Location == ItemLocation.Equipped).ToList(),
            bot.Reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary && m.GetStat(StatId.Life) > 0),
            inventory.Items.Where(i => i.Location == ItemLocation.Mercenary).ToList());
    }

    private Plan? BestFor(Item @base, IReadOnlyDictionary<ItemId, int> owned, Worn worn)
    {
        // (A base that took no rune: left alone, else it is picked up, tried and dropped every town visit.)
        if (_refused.Contains(@base.Id))
            return null;
        var (player, equipped, mercenary, wears) = worn;
        Plan? best = null;
        foreach (var runeword in Makeable(owned).Where(r => Fits(r, @base)))
        {
            var made = Made(runeword, @base);
            // (An upgrade as any item is: a shield is none while a two-handed staff is worn; Ancients' Pledge came first.)
            if (bot.Items.IsUpgrade(made, player, equipped, margin: WorthMaking) && bot.Items.Gain(made, player, equipped) is { } gain
                && gain > (best?.Gain ?? WorthMaking))
                best = new Plan(runeword, @base, gain, ForMercenary: false);
            if (mercenary is not null && bot.Items.IsMercenaryUpgrade(made, mercenary, wears))
            {
                var slot = bot.Items.MercenarySlotOf(made, mercenary.Class);
                var his = wears.Where(w => bot.Items.MercenarySlotOf(w, mercenary.Class) == slot).Select(w => bot.Items.MercenaryScore(w) ?? 0).DefaultIfEmpty(0).Max();
                var mercenaryGain = (bot.Items.MercenaryScore(made) ?? 0) - his;
                if (mercenaryGain > (best?.Gain ?? WorthMaking))
                    best = new Plan(runeword, @base, mercenaryGain, ForMercenary: true);
            }
        }

        return best;
    }

    /// <summary>
    /// The runewords worth hunting a base for: for every runeword her runes make, the best base kind of the game (any
    /// tier she can use by level, one that can have as many sockets as the runeword has runes) and what the runeword in
    /// it would add, to her set or the mercenary's; the best first. Leaf comes out of this like any other, when a staff
    /// with it beats what she holds. Worked out again when the runes owned change, else every 10 minutes.
    /// </summary>
    // The base kinds looked at: those she or the mercenary is level enough for (BestFor then weighs each for both; an
    // Act 2 mercenary outlevels her polearms' needs or falls short of them on his own).
    private int KindsLevel() =>
        Math.Max(bot.Player().Level,
            bot.Reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary && m.GetStat(StatId.Life) > 0)?.GetStat(StatId.Level) ?? 0);

    public IReadOnlyList<Plan> Wanted()
    {
        var owned = OwnedRunes();
        var key = string.Join(",", owned.OrderBy(r => r.Key).Select(r => $"{r.Key}{r.Value}"));
        if (key == _wantedKey && DateTime.UtcNow - _wantedAt < TimeSpan.FromMinutes(10))
            return _wanted;
        var level = KindsLevel();
        var worn = ReadWorn();
        var kinds = bot.Data.Items.Where(i => i.Type.Length > 0 && i.MaxSockets > 0 && i.RequiredLevel <= level && !i.IsQuest).ToList();
        var wanted = new List<Plan>();
        foreach (var runeword in Makeable(owned))
        {
            var plans = kinds.Where(i => i.MaxSockets >= runeword.Runes.Count)
                .Select(i => Planned(i, runeword.Runes.Count))
                .Where(b => Fits(runeword, b)).Select(b => BestFor(b, owned, worn)).OfType<Plan>().Where(p => p.Runeword == runeword);
            if (plans.MaxBy(p => p.Gain) is { } best)
                wanted.Add(best);
        }

        (_wanted, _wantedKey, _wantedAt) = (wanted.OrderByDescending(p => p.Gain).ToList(), key, DateTime.UtcNow);
        return _wanted;
    }

    /// <summary>
    /// The chance that one Countess run drops the rune, at the difficulty: her "Countess Rune" treasure class (three
    /// picks of "Runes 4", "Runes 8" or "Runes 12": up to Ral, Io or Ist), each "Runes n" a choice of its two runes or
    /// the class below, weighed as treasureclassex.txt has it. Most of them come from the bottom: in Nightmare an Io is
    /// one pick in about 40, an El one in 5.
    /// </summary>
    public double CountessChance(ItemId rune, Difficulty difficulty)
    {
        if (!_countess.TryGetValue(difficulty, out var chances))
        {
            var rows = bot.Data.GetRequiredTable("treasureclassex").Rows
                .ToDictionary(r => r["Treasure Class"], r => r, StringComparer.OrdinalIgnoreCase);
            var top = difficulty switch { Difficulty.Normal => "Countess Rune", Difficulty.Nightmare => "Countess Rune (N)", _ => "Countess Rune (H)" };
            chances = [];
            var found = rows.TryGetValue(top, out var countess);
            var picks = found && int.TryParse(countess["Picks"], out var p) ? p : 3;
            void Spread(string name, double chance, int depth)
            {
                if (depth > 20 || !rows.TryGetValue(name, out var row))
                {
                    // An item code (r01...r33): a rune.
                    if (bot.Data.Items.FirstOrDefault(i => i.Code == name) is { } item)
                        chances[item.Id] = chances.GetValueOrDefault(item.Id) + chance;
                    return;
                }

                var entries = Enumerable.Range(1, 10).Select(n => (Item: row[$"Item{n}"], Weight: int.TryParse(row[$"Prob{n}"], out var w) ? w : 0))
                    .Where(e => e.Item.Length > 0 && e.Weight > 0).ToList();
                var total = (double)entries.Sum(e => e.Weight);
                foreach (var (entry, weight) in entries)
                    Spread(entry, chance * weight / total, depth + 1);
            }

            if (found)
                foreach (var (entry, weight) in Enumerable.Range(1, 10).Select(n => (countess[$"Item{n}"], int.TryParse(countess[$"Prob{n}"], out var w) ? w : 0))
                             .Where(e => e.Item1.Length > 0 && e.Item2 > 0))
                    Spread(entry, 1, 0);
            // A pick of each of the picks: the chance of at least one in a run.
            chances = chances.ToDictionary(c => c.Key, c => 1 - Math.Pow(1 - c.Value, picks));
            _countess[difficulty] = chances;
        }

        return chances.GetValueOrDefault(rune);
    }

    private readonly Dictionary<Difficulty, Dictionary<ItemId, double>> _countess = [];

    /// <summary>A runeword the Countess can finish: the plan as if made, the runes it still needs, and about how many runs they take.</summary>
    public sealed record CountessPlan(Plan Plan, IReadOnlyList<ItemId> Missing, double Runs);

    /// <summary>
    /// The most worth farming of the runewords her runes do not make yet but the Countess's easily would: every rune
    /// missing one she drops often at this difficulty (about <paramref name="maxRuns"/> runs or fewer for them all, one
    /// over the chance per run each), the runeword in its best base kind clearly better (<paramref name="minGain"/>) than
    /// what she or the mercenary wears. Null when there is none.
    /// </summary>
    public CountessPlan? CountessTarget(Difficulty difficulty, double minGain, double maxRuns = 30)
    {
        var owned = OwnedRunes();
        var level = KindsLevel();
        var worn = ReadWorn();
        CountessPlan? best = null;
        foreach (var runeword in bot.Data.Runewords.Where(r => r.Enabled && r.Runes.Count > 0))
        {
            var missing = runeword.Runes.GroupBy(r => r).SelectMany(g => Enumerable.Repeat(g.Key, Math.Max(0, g.Count() - owned.GetValueOrDefault(g.Key)))).ToList();
            if (missing.Count == 0)
                continue;
            var runs = missing.Sum(r => CountessChance(r, difficulty) is var c and > 0 ? 1 / c : double.PositiveInfinity);
            if (runs > maxRuns)
                continue;
            var withThem = new Dictionary<ItemId, int>(owned);
            foreach (var r in missing)
                withThem[r] = withThem.GetValueOrDefault(r) + 1;
            var plan = bot.Data.Items.Where(i => i.Type.Length > 0 && i.MaxSockets >= runeword.Runes.Count && i.RequiredLevel <= level && !i.IsQuest)
                .Select(i => Planned(i, runeword.Runes.Count))
                .Where(b => Fits(runeword, b)).Select(b => BestFor(b, withThem, worn)).OfType<Plan>().Where(p => p.Runeword == runeword).MaxBy(p => p.Gain);
            if (plan is not null && plan.Gain >= minGain && plan.Gain > (best?.Plan.Gain ?? 0))
                best = new CountessPlan(plan, missing, runs);
        }

        return best;
    }

    private IReadOnlyList<Plan> _wanted = [];
    private string _wantedKey = "";
    private DateTime _wantedAt = DateTime.MinValue;

    /// <summary>True when the item is a base worth keeping: a runeword the runes owned make in it would be a clear upgrade.</summary>
    public bool IsWorthyBase(Item item) =>
        item.Quality is ItemQuality.Normal or ItemQuality.Superior && !item.IsRuneword && Sockets(item) is > 0 && BestFor(item) is not null;

    /// <summary>
    /// Logs the runewords the runes owned can make (at most every ten minutes): each with its runes and stats as made
    /// up, so what the bot thinks of them shows.
    /// </summary>
    public void LogMakeable()
    {
        if (DateTime.UtcNow - _loggedAt < TimeSpan.FromMinutes(10))
            return;
        _loggedAt = DateTime.UtcNow;
        var owned = OwnedRunes();
        var makeable = Makeable(owned);
        Bot.Log($"Runes owned: {string.Join(", ", owned.OrderByDescending(r => r.Value).Select(r => $"{r.Value} {r.Key.ToString().Replace("Rune", "")}"))}. "
                + $"Runewords they make: {(makeable.Count == 0 ? "none" : string.Join("; ", makeable.Select(Describe)))}.");
    }

    private string Describe(RunewordInfo runeword) =>
        $"{runeword.Name} ({string.Join(" ", runeword.Runes.Select(r => r.ToString().Replace("Rune", "")))}) in {string.Join("/", runeword.Types)}: "
        + string.Join(", ", bot.Data.StatsOf(runeword.Properties).Select(s => s.Layer == 0 ? $"{s.Id}={s.Value}" : $"{s.Id}[{s.Layer}]={s.Value}"));

    /// <summary>
    /// In town: every carried base whose best runeword is worth making gets it: the runes taken from the stash, put in
    /// in order (a rune picked up and put on the base), then worn by the usual upgrade checks. True when one was made.
    /// </summary>
    public bool MakeAll()
    {
        var made = false;
        for (var round = 0; round < 4; round++)
        {
            var carried = bot.Reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();
            var plan = carried.Where(i => i.Quality is ItemQuality.Normal or ItemQuality.Superior && !i.IsRuneword && Sockets(i) is > 0)
                .Select(i => BestFor(i)).OfType<Plan>().MaxBy(p => p.Gain);
            if (plan is null)
                return made;
            Bot.Log($"Runeword: making {plan}.");
            if (!Make(plan))
                return made;
            made = true;
        }

        return made;
    }

    private bool Make(Plan plan)
    {
        // The runes into the inventory: those carried first, the rest from the stash.
        var items = bot.Reader.ReadInventory().Items;
        var carried = items.Where(i => i.Location == ItemLocation.Inventory && ItemRules.IsRune(i)).ToList();
        var fromStash = new List<Item>();
        foreach (var group in plan.Runeword.Runes.GroupBy(r => r))
        {
            var missing = group.Count() - carried.Count(i => i.Class == group.Key);
            fromStash.AddRange(items.Where(i => i.Location is ItemLocation.Stash or ItemLocation.StackedStash && i.Class == group.Key).Take(Math.Max(0, missing)));
        }

        if (fromStash.Count > 0 && !StashPanel.Take(bot, fromStash, $"for {plan.Runeword.Name}"))
        {
            bot.Failure($"Runeword: could not take the runes for {plan.Runeword.Name} from the stash.");
            return false;
        }

        var ui = bot.Ui;
        foreach (var rune in plan.Runeword.Runes)
        {
            var inventory = bot.Reader.ReadInventory().Items;
            if (inventory.FirstOrDefault(i => i.Location == ItemLocation.Inventory && i.Class == rune) is not { } stone
                || inventory.FirstOrDefault(i => i.Id == plan.Base.Id && i.Location == ItemLocation.Inventory) is not { } @base)
            {
                bot.Failure($"Runeword: no {rune} or base to socket for {plan.Runeword.Name}.");
                return false;
            }

            bot.ClosePanels();
            InventoryPanel.Open(bot);
            ui.ClickRightPanel(InventoryPanel.CentreOf(stone));
            Thread.Sleep(400);
            ui.ClickRightPanel(InventoryPanel.CentreOf(@base));
            Thread.Sleep(600);
            bot.ClearCursor();
            if (bot.Reader.ReadInventory().Items.Any(i => i.Id == stone.Id && i.Location == ItemLocation.Socket))
                Bot.Log($"Runeword: {rune} is in the {@base.Class}.");
            else
            {
                bot.Failure($"Runeword: {rune} did not go into the {@base.Class}: that base is left alone from now on.");
                _refused.Add(plan.Base.Id);
                bot.ClosePanels();
                return false;
            }
        }

        bot.ClosePanels();
        var done = bot.Reader.ReadInventory().Items.Any(i => i.Id == plan.Base.Id && i.IsRuneword);
        if (done)
            Bot.Log($"Runeword: {plan.Runeword.Name} is made.");
        else
            bot.Failure($"Runeword: the {plan.Base.Class} is no runeword after the runes of {plan.Runeword.Name}.");
        bot.Proof(done ? $"{plan.Runeword.Name} made" : $"{plan.Runeword.Name} not made");
        return done;
    }
}
