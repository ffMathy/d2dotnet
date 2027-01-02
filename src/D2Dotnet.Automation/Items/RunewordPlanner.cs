using D2Dotnet.Automation.Session;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Items;

// Stage 39 of the architecture's migration (.claude/rules/roles-and-registration.md, IRunewordPlanner): the SampleBot's Runewords (Runewords.cs) but its
// MakeAll and Make (RunewordCrafter's now), moved verbatim with its comments. Its Plan record is RunewordPlan and its
// CountessPlan CountessRunewordPlan, the same members and ToString. The socket counts' file (BotStores.Sockets, through
// statics) is an injected KnownSockets, so Sockets and RememberSockets are instance members; Fingerprint, Planned
// and IsPlanned stay static (pure). The bases a rune did not go into (_refused) stay here, added to by the crafter
// (Refuse). The player is read at a safe point (then the town services' seam, the bot's Player; since stage 69 the
// read given to it), the times are the
// TimeProvider's (the system's in the bot, as DateTime.UtcNow was) and LogMakeable's line goes through [LoggerMessage]
// in the same words. Departure from the plan's sketch (BestFor(base, RunewordContext)): the old questions, which read
// what the character owns and wears themselves, as before.

/// <summary>A runeword plan: the runeword, the base, what it adds, and for whom.</summary>
/// <param name="Runeword">The runeword.</param>
/// <param name="Base">The base it goes in (a real one, or one made up by <see cref="RunewordPlanner.Planned"/>).</param>
/// <param name="Gain">What it adds to their set, or to the mercenary's score.</param>
/// <param name="ForMercenary">True when it is for the mercenary.</param>
public sealed record RunewordPlan(RunewordInfo Runeword, Item Base, double Gain, bool ForMercenary)
{
    /// <summary>How the base gets its sockets.</summary>
    public SocketRoute Route { get; init; }

    /// <summary>
    /// What the character owns for the other hand, when the runeword is worth making only with it: a shield's weapon, or a weapon's
    /// shield, the two together in place of a two-handed weapon. <see cref="Gain"/> is the pair's.
    /// </summary>
    public Item? Partner { get; init; }

    /// <summary>The shield not owned yet that the gain counts beside it (one their runes make): a weapon for one hand is worth the other hand too.</summary>
    public Item? Beside { get; init; }

    /// <summary>True when the character has the runeword already, in a weapon that takes both hands, and this one leaves a hand free for a shield.</summary>
    public bool FreesHand { get; init; }

    /// <summary>The chance that it gets the ones the runeword needs (1 but in the cube).</summary>
    public double Chance { get; init; } = 1;

    /// <inheritdoc />
    public override string ToString() =>
        $"{Runeword.Name} ({string.Join(" ", Runeword.Runes.Select(r => r.ToString().Replace("Rune", "", StringComparison.Ordinal)))}) in a {Base.Class}"
        + $" for {(ForMercenary ? "the mercenary" : "them")}, {Gain:+0;-0}"
        + (Partner is { } partner ? $" together with the {partner.Info?.Name ?? partner.Class.ToString()} the character has" : "")
        + (Beside is { } beside ? $" beside a {beside.Info?.Name ?? beside.Class.ToString()} to come" : "")
        + (FreesHand ? ", to free a hand: the one the character has takes both" : "")
        + Route switch
        {
            SocketRoute.Larzuk => $", with Larzuk's {Runeword.Runes.Count} sockets",
            SocketRoute.Cube => $", with {Runeword.Runes.Count} sockets from the cube (chance {Chance:P0})",
            _ => "",
        };
}

/// <summary>A runeword the Countess can finish: the plan as if made, the runes it still needs, and about how many runs they take.</summary>
/// <param name="Plan">The plan as if the runes were owned.</param>
/// <param name="Missing">The runes still needed.</param>
/// <param name="Runs">About how many Countess runs they take.</param>
public sealed record CountessRunewordPlan(RunewordPlan Plan, IReadOnlyList<ItemId> Missing, double Runs)
{
    // A run, the new game after it included: 1:45 to 4:12 from one start to the next in runs 2696 and 2697.
    internal const double MinutesARun = 3;

    /// <summary>What it adds for an hour of Countess runs.</summary>
    public double GainPerHour => GainPerHourAt(MinutesARun);

    // The same when a run takes this character that long.
    internal double GainPerHourAt(double minutesARun) => Plan.Gain / (Runs * minutesARun / 60);
}

/// <summary>
/// The runewords their runes can make, and what each would be worth: every runeword of the game data (runes.txt) whose
/// runes the character owns (carried, stashed, in the cube), made up as an item (its base, its own properties, and the runes'
/// socket bonuses from gems.txt, at the middle of their ranges) and weighed like any gear: what their worn set, or the
/// mercenary's, gains with it. A normal or superior item with as many empty sockets as a runeword has runes is a base
/// for it: picked up, kept and bought when the runeword would be a clear upgrade, and the runes put in, in their order.
/// </summary>
public sealed partial class RunewordPlanner : IGameLifecycleHandler, ICountessTargets
{
    /// <summary>What a runeword must add (to their set, or the mercenary's score) to be made: about this much life's worth.</summary>
    public const double WorthMaking = 8;

    private const uint PlannedId = 0xFFFF0000u;

    private readonly GameReader _reader;
    private readonly GameDatabase _data;
    private readonly GearEvaluator _gear;
    private readonly KnownSockets _knownSockets;
    private readonly Func<MainPlayer> _player;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    // Bases a rune did not go into (a Poleaxe for Malice: the click picked the Poleaxe up instead, every town visit). By
    // unit id, the game's: game-scoped, forgotten with each new game (a unit id of the old game is another item in the
    // new one, whose runeword was then never planned; behaviour commit of stage 39).
    private readonly HashSet<UnitId> _refused = [];

    private DateTime _loggedAt = DateTime.MinValue;
    private IReadOnlyList<RunewordPlan> _wanted = [];
    private string _wantedKey = "";
    private DateTime _wantedAt = DateTime.MinValue;

    /// <summary>The runeword plans over what <paramref name="reader"/> reads.</summary>
    /// <param name="reader">What the character owns and wears, and the mercenary.</param>
    /// <param name="data">The runewords, the item kinds, the treasure classes.</param>
    /// <param name="gear">What a made runeword is worth to them and to the mercenary.</param>
    /// <param name="knownSockets">
    /// Socket counts read at purchase or on the ground (a carried item's socket count does not always read), by the
    /// item's fingerprint (its unit id changes with every game).
    /// </param>
    /// <param name="player">
    /// Them, read anew (the bot's Player, which beats the heartbeat; a read-only probe's plain read). Was the
    /// ILegacyTownServices seam's Player until stage 69 (step 14).
    /// </param>
    /// <param name="time">The time (how long ago the runewords were weighed and logged).</param>
    /// <param name="logger">The log lines.</param>
    public RunewordPlanner(GameReader reader, GameDatabase data, GearEvaluator gear, KnownSockets knownSockets,
        Func<MainPlayer> player, TimeProvider time, ILogger<RunewordPlanner>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(gear);
        ArgumentNullException.ThrowIfNull(knownSockets);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(time);
        (_reader, _data, _gear, _knownSockets, _player, _time) = (reader, data, gear, knownSockets, player, time);
        _hirelings = new Hirelings(data);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The class of the mercenary their build's plan has here, so none is made for one who only stands in and whose place's next cannot use it; null: not asked.</summary>
    public Func<MonsterId?>? PlannedMercenary { get; init; }

    /// <summary>Whether the mercenary is dead and stays so for now, so that no boss is run for the runes of a runeword of theirs (<see cref="CountessTarget"/>); null: never.</summary>
    // (Six Countess runs in Hell for an Insight, for one who had died four times within minutes at 38,880 gold a life, and Hell's Forge waiting; run4591 13:00:20-13:11, 31 December 2026.)
    public Func<bool>? MercenaryStaysDead { get; init; }

    // (A Rogue stands in until Act 2 is reached, and a bow made for them stays with nobody: their Insight would have taken the one Sol the Act 2 guard's
    // polearm needs, run4075 08:51:42, 25 December 2026.)
    private bool StaysOfUse(Item item) => PlannedMercenary?.Invoke() is not { } planned || _gear.MercenarySlotOf(item, planned) != GearSlot.None;

    /// <summary>The best outfit of all the character has, which a runeword is weighed against; null: what the character wears.</summary>
    public OutfitPlanner? Outfits { get; init; }

    private DateTime UtcNow => _time.GetUtcNow().UtcDateTime;

    /// <summary>
    /// What tells an item apart across games: its kind, quality, ethereal flag and its stats (but the socket count, which
    /// may not read, and durability, which wears).
    /// </summary>
    public static string Fingerprint(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return $"{item.Class}|{item.Quality}|{(item.IsEthereal ? "eth" : "")}|"
               + string.Join(",", item.Stats.Concat(item.BaseStats)
                   .Where(s => s.Id is not (StatId.NumSockets or StatId.Durability or StatId.MaxDurability or StatId.Quantity))
                   .Select(s => $"{(int)s.Id}.{s.Layer}={s.Value}").Distinct().Order(StringComparer.Ordinal));
    }

    /// <summary>The runes the character owns and can use: carried, stashed or in the cube (not those in sockets), by kind.</summary>
    // (Stage 12: RunewordCatalog.OwnedRunes.)
    public Dictionary<ItemId, int> OwnedRunes(IReadOnlyList<Item>? items = null) => RunewordCatalog.OwnedRunes(items ?? _reader.ReadInventory().Items);

    /// <summary>The enabled runewords whose runes the character owns, every one as many times as the runes allow at least once.</summary>
    public IReadOnlyList<RunewordInfo> Makeable(IReadOnlyDictionary<ItemId, int> owned) => _data.RunewordCatalog.Makeable(owned);

    /// <summary>How many sockets the item has (null when it does not read).</summary>
    public int? Sockets(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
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
        return _knownSockets.TryGet(Fingerprint(item), out var known) ? known : null;
    }

    /// <summary>Remembers an item's socket count (from a shop or the ground, where it reads) for when it is carried.</summary>
    public void RememberSockets(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.GetStat(StatId.NumSockets) is not { } sockets)
            return;
        var key = Fingerprint(item);
        if (_knownSockets.TryGet(key, out var known) && known == sockets)
            return;
        _knownSockets.Set(key, sockets);
    }

    /// <summary>A base made up to weigh a runeword in (see <see cref="Planned"/>), not one in the game.</summary>
    public static bool IsPlanned(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Id.Value >= PlannedId;
    }

    /// <summary>A base of the kind made up to weigh a runeword in: normal, with the runeword's sockets and the kind's best defense.</summary>
    public static Item Planned(ItemInfo kind, int sockets)
    {
        ArgumentNullException.ThrowIfNull(kind);
        return new()
        {
            Id = new UnitId(PlannedId + (uint)kind.Id), Class = kind.Id, Info = kind, Quality = ItemQuality.Normal, IsIdentified = true,
            Stats = new StatList([new Stat(StatId.NumSockets, sockets), new Stat(StatId.Defense, kind.MaxDefense)]),
        };
    }

    /// <summary>True when the item can take the runeword: a normal or superior item (not a runeword, not magic) of its types, with as many sockets as it has runes.</summary>
    // (Stage 12: RunewordCatalog.Fits, the socket count from Sockets, which remembers counts across games.)
    public bool Fits(RunewordInfo runeword, Item item) => _data.RunewordCatalog.Fits(runeword, item, _sockets ??= Sockets);

    // (Asked for every runeword and base: made once.)
    private Func<Item, int?>? _sockets;

    /// <summary>
    /// The item the runeword makes in the base: the base's own stats (defense, damage), the runeword's properties and
    /// the runes' bonuses for its kind (weapon, shield, else helm and armour), each at the middle of its range.
    /// </summary>
    // (Stage 12: RunewordCatalog.Simulate, the gems' column by the base's slot.)
    public Item Made(RunewordInfo runeword, Item @base)
    {
        var slot = _gear.SlotOf(@base);
        return _data.RunewordCatalog.Simulate(runeword, @base, slot == GearSlot.Weapon ? GemSlot.Weapon : slot == GearSlot.Shield ? GemSlot.Shield : GemSlot.Helm);
    }

    /// <summary>The best runeword for a base with the runes owned (for them, or the mercenary), or null when none is worth making.</summary>
    public RunewordPlan? BestFor(Item @base, IReadOnlyDictionary<ItemId, int>? owned = null)
    {
        var (runes, worn) = Look();
        owned ??= runes;
        return BestFor(@base, owned, worn) is { } plan && !PassesOver(plan, owned, worn) ? plan : null;
    }

    /// <summary>The best runeword plan for each of the bases that has one, the runes and what is worn read once for them all.</summary>
    public List<RunewordPlan> BestFor(IEnumerable<Item> bases)
    {
        var (owned, worn) = Look();
        var makeable = Makeable(owned);
        return bases.Select(b => BestFor(b, owned, worn, makeable)).OfType<RunewordPlan>().Where(p => !PassesOver(p, owned, worn)).ToList();
    }

    /// <summary>A base a rune did not go into: left alone from now on, this game (no runeword is planned in it).</summary>
    public void Refuse(UnitId @base) => _refused.Add(@base);

    /// <summary>The bases refused forgotten (a new game: its unit ids are other items).</summary>
    public void ForgetGame()
    {
        _refused.Clear();
        _seen.Clear();
        _passedOver.Clear();
        _routes = null;
        _look = null;
        _target = null;
    }

    // ---- The game scope (stage 39's behaviour commit) ----

    /// <inheritdoc />
    /// <remarks>First of all (0), with the portal: what belongs to the old game is forgotten before anything else.</remarks>
    public int Order => 0;

    /// <inheritdoc />
    public ValueTask BeforeLeavingAsync(GameLifecycleContext context, CancellationToken cancellationToken = default) => default;

    /// <inheritdoc />
    public ValueTask AfterEnteringAsync(GameLifecycleContext context, CancellationToken cancellationToken = default)
    {
        ForgetGame();
        return default;
    }

    // What a plan is weighed against: them, what the character wears, the mercenary and what they wear. Read once for a batch of
    // bases: Wanted weighs hundreds, and the game's inventory and monsters read again for each had them stand in town.
    // (Hands: what the character has beside it for one hand, asked only while a two-handed weapon keeps the other from a shield.)
    private sealed record Worn(MainPlayer Player, List<Item> Equipped, Monster? Mercenary, List<Item> Wears, List<Item> Hands)
    {
        // (Theirs and theirs: the runewords each has already, worn or lying ready: see RunewordPlanner.Made.cs.)
        public IReadOnlyList<MadeRuneword> Character { get; init; } = [];

        public IReadOnlyList<MadeRuneword> OfMercenary { get; init; } = [];

        // The runewords of the character's that lie ready and can be worn within a few levels.
        public IReadOnlyList<Item> Soon { get; init; } = [];

        // What gives their Strength and Dexterity: what the character wears, and their charms.
        public IReadOnlyList<Item> Gives { get; init; } = [];

        // The plain pieces carried or in the stash that can have sockets.
        public IReadOnlyList<Item> Bases { get; init; } = [];
    }

    // Their runes and what is worn, read again after a fifth of a second (as the outfits are): the wish list asks about every item
    // the character has, one after another, and each question read their whole inventory anew, some 7 ms of it with a full stash (run 2707).
    private (Dictionary<ItemId, int> Owned, Worn Worn) Look()
    {
        var now = UtcNow;
        if (_look is { } look && now - look.At < LookedFor)
            return (look.Owned, look.Worn);
        using var told = Timed("what the character wears and could");
        var inventory = _reader.ReadInventory();
        var (owned, worn) = (OwnedRunes(inventory.Items), WornOf(inventory));
        _look = (now, owned, worn);
        _gems = inventory.Items.Where(i => i.IsOwned && CubeRecipes.IsGem(i.Class)).GroupBy(i => i.Class).ToDictionary(g => g.Key, g => g.Count());
        return (owned, worn);
    }

    private static readonly TimeSpan LookedFor = TimeSpan.FromMilliseconds(200);

    // A part of the weighing that keeps the character standing, told in the log.
    private Lap Timed(string part) => new(this, part, System.Diagnostics.Stopwatch.GetTimestamp());

    private readonly struct Lap(RunewordPlanner planner, string part, long since) : IDisposable
    {
        public void Dispose()
        {
            var took = System.Diagnostics.Stopwatch.GetElapsedTime(since).TotalMilliseconds;
            if (took >= 200)
                Log(planner._logger, $"Slow: weighing {part} took {took:0} ms.");
        }
    }

    private (DateTime At, Dictionary<ItemId, int> Owned, Worn Worn)? _look;

    private Worn WornOf(Inventory inventory)
    {
        var player = _player();
        var (mercenary, wears) = MercenaryOf(player.Name, inventory.Items);
        var equipped = Outfits?.Best(player, inventory.Items).Pieces.ToList() ?? inventory.Items.Where(i => i.Location == ItemLocation.Equipped).ToList();
        IReadOnlyList<Item> gives = [.. equipped, .. inventory.Items.Where(i => i.Location == ItemLocation.Inventory && i.IsIdentified && i.TypeCode is { } type && _data.IsItemType(type, "char"))];
        var hands = _gear.HoldsTwoHanded(equipped)
            ? inventory.Items.Where(i => i.Location is ItemLocation.Inventory or ItemLocation.Stash && i.IsIdentified && !KeepPolicy.IsBroken(i)
                && _gear.SlotOf(i) is GearSlot.Weapon or GearSlot.Shield && i.Info?.IsTwoHanded != true && _gear.CanWear(player, i, gives)).ToList()
            : [];
        return new Worn(player, equipped, mercenary, wears, hands)
        {
            // (One worn within a few levels too: with Spirit made in a Long Sword, 9 Dexterity short, another Long Sword was wanted for a second and a trip to town made for it;
            // run4417 10:11:08, 29 December 2026.)
            Character = MadeFor(inventory.Items.Where(i => i.Location == ItemLocation.Equipped || (LiesReady(i) && (_gear.CanWear(player, i, gives) || WornSoon(player, i)))), _gear.SlotOf, i => _gear.TakesBoth(player, i)),
            Soon = [.. inventory.Items.Where(i => i.IsRuneword && !KeepPolicy.IsBroken(i) && LiesReady(i) && WornSoon(player, i))],
            Gives = gives,
            Bases = [.. inventory.Items.Where(i => LiesReady(i) && IsPlain(i) && i.Info is { MaxSockets: > 1 })],
            OfMercenary = mercenary is null ? [] : MadeFor(wears.Concat(inventory.Items.Where(i => LiesReady(i) && GearEvaluator.MercenaryCanWear(mercenary, i))),
                i => _gear.MercenarySlotOf(i, mercenary.Class), i => i.Info?.IsTwoHanded == true),
        };
    }

    // Their mercenary and what they wear; dead or out of sight, as they were last seen, or as the save tells of them. (Dead, their runewords were
    // planned for nobody: a base for their Insight was left lying on the way to the gold of their resurrection. Their body is gone
    // from the game's memory soon after, and what they wear with it.)
    // (The save: the bot started anew with them dead planned nothing for them, so no trip for the armour of their Smoke was made, and without
    // it they were not worth their price; run4341 12:09:29-12:09:57, 28 December 2026. What they wear is read then: the game keeps it, in town at least.)
    internal (Monster? Mercenary, List<Item> Wears) MercenaryOf(string? character, IEnumerable<Item> items)
    {
        var name = character ?? "";
        if (_reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary && m.GetStat(StatId.Life) > 0) is { } alive)
            _lastMercenary = (name, alive, items.Where(i => i.Location == ItemLocation.Mercenary).ToList());

        if (_lastMercenary is { } last && last.Of == name)
            return (last.Mercenary, last.Wears);
        if (items.Where(i => i.Location == ItemLocation.Mercenary).ToList() is not { Count: > 0 } wears || _reader.ReadSaveOf(name)?.Mercenary is not { } saved || _hirelings.Of(saved) is not { } them)
            return (null, []);
        return (new Monster { Class = them.Kind, Stats = new StatList([new Stat(StatId.Level, them.Level), new Stat(StatId.Strength, them.Strength), new Stat(StatId.Dexterity, them.Dexterity)]) }, wears);
    }

    private (string Of, Monster Mercenary, List<Item> Wears)? _lastMercenary;

    private readonly Hirelings _hirelings;

    private RunewordPlan? BestFor(Item @base, IReadOnlyDictionary<ItemId, int> owned, Worn worn, IReadOnlyList<RunewordInfo>? makeable = null)
    {
        // (A base that took no rune: left alone, else it is picked up, tried and dropped every town visit.)
        if (_refused.Contains(@base.Id))
            return null;
        return Sockets(@base) == 0 ? BestForPlain(@base, owned, worn) : BestSocketed(@base, @base, owned, worn, makeable);
    }

    // The best runeword in the base as it is once it has its sockets (the base itself, or one made up with them).
    private RunewordPlan? BestSocketed(Item @base, Item socketed, IReadOnlyDictionary<ItemId, int> owned, Worn worn, IReadOnlyList<RunewordInfo>? makeable = null)
    {
        var (player, equipped, mercenary, wears, hands) = worn;
        RunewordPlan? best = null;
        // (What the base alone decides, worked out once for all the runewords that fit it.)
        var mercenarySlot = mercenary is null ? GearSlot.None : _gear.MercenarySlotOf(socketed, mercenary.Class);
        bool? mercenaryUses = null;
        (PointsShort? Lacks, double Cost)? reach = null;
        foreach (var runeword in makeable ?? Makeable(owned))
        {
            if (!Fits(runeword, socketed))
                continue;
            // (A runeword asks for the highest level of its base and its runes: a Spirit's Amn is level 25.)
            var level = _data.RunewordCatalog.RequiredLevel(runeword, @base);
            // (Made up only when one of the two could use it: most kinds are for neither.)
            var forMercenary = mercenary is not null && (mercenary.GetStat(StatId.Level) ?? int.MaxValue) >= level
                && (mercenaryUses ??= mercenarySlot != GearSlot.None && GearEvaluator.MercenaryCanWear(mercenary, socketed) && StaysOfUse(socketed));
            // (One each has already is not made again: 2026-12-14, Hearth in a Crown on the mercenary's head, and the Countess
            // run for an Io for another in a Bone Visage, +50.)
            var again = forMercenary && MercenaryHas(runeword, mercenarySlot, worn);
            forMercenary = forMercenary && (!again || MayBeMadeAgain(runeword, socketed, worn));
            var (character, frees, anew) = player.Level >= level ? WantedByCharacter(runeword, socketed, worn) : default;
            if (!forMercenary && !character)
                continue;
            var least = anew ? WorthMakingAgain : WorthMaking;
            // (What the character lacks for it costs what the points would be worth to them elsewhere. 2026-12-14: Strength within 40 was all
            // that was asked, and the runes of their Spirit went into a Battle Sword the character had not the Dexterity for.)
            if (character && reach is null)
                reach = InReach(socketed, worn) is { } lacks ? (lacks, lacks.Total * _gear.PointWorth(player)) : (null, 0);
            character = character && reach?.Lacks is not null;
            var cost = character ? reach?.Cost ?? 0 : 0;
            if (!forMercenary && !character)
                continue;
            var made = Made(runeword, socketed);
            // (An upgrade as any item is: a shield is none while a two-handed staff is worn; Ancients' Pledge came first.)
            if (character && (cost > 0 ? _gear.Better(made, player, equipped, least) : _gear.IsUpgrade(made, player, equipped, margin: least))
                && _gear.Gain(made, player, equipped) is { } gain && gain - cost > (best?.Gain ?? least))
                best = new RunewordPlan(runeword, @base, gain - cost, ForMercenary: false) { FreesHand = frees };
            // (Or with what the character has for the other hand, the two in place of their staff.)
            else if (character && !anew && hands.Count > 0 && Paired(made, @base.Id, player, equipped, hands) is { } pair && pair.Gain > (best?.Gain ?? WorthMaking))
                best = new RunewordPlan(runeword, @base, pair.Gain, ForMercenary: false) { Partner = pair.Partner, FreesHand = frees };
            // (And with a shield of theirs or one their runes make, where it frees a hand: that hand is worth as much.)
            if (character && !anew && BesideOne(made, runeword, owned, worn) is { } besides && besides.Gain - cost > (best?.Gain ?? WorthMaking))
                best = new RunewordPlan(runeword, @base, besides.Gain - cost, ForMercenary: false) { Beside = besides.Shield, FreesHand = frees };
            if (forMercenary && mercenary is not null && _gear.IsMercenaryUpgrade(made, mercenary, wears))
            {
                var slot = _gear.MercenarySlotOf(made, mercenary.Class);
                var before = wears.Where(w => _gear.MercenarySlotOf(w, mercenary.Class) == slot).Select(w => _gear.MercenaryScore(w) ?? 0).DefaultIfEmpty(0).Max();
                var mercenaryGain = (_gear.MercenaryScore(made) ?? 0) - before;
                if (mercenaryGain > (best?.Gain ?? WorthMaking) && (!again || mercenaryGain >= WorthMakingAgain))
                    best = new RunewordPlan(runeword, @base, mercenaryGain, ForMercenary: true);
            }
        }

        return best;
    }

    // The best of what the character has for the other hand with the runeword made: a pair clearly better than their two-handed weapon.
    private (Item Partner, double Gain)? Paired(Item made, UnitId @base, MainPlayer player, List<Item> equipped, List<Item> hands)
    {
        var slot = _gear.SlotOf(made);
        if (slot is not (GearSlot.Weapon or GearSlot.Shield))
            return null;
        var pair = _gear.PairOfHands(player, equipped, hands.Where(h => h.Id != @base && _gear.SlotOf(h) != slot).Append(made), WorthMaking);
        return pair.Count == 2 && _gear.GainOf(pair, player, equipped) is { } gain ? (pair.First(i => i.Id != made.Id), gain) : null;
    }

    // The base kinds looked at: those the character or the mercenary is level enough for (BestFor then weighs each for both; an
    // Act 2 mercenary outlevels their polearms' needs or falls short of them on their own).
    private static int KindsLevel(Worn worn) => Math.Max(worn.Player.Level, worn.Mercenary?.GetStat(StatId.Level) ?? 0);

    /// <summary>
    /// The runewords worth hunting a base for: for every runeword their runes make, the best base kind of the game (any
    /// tier the character can use by level, one that can have as many sockets as the runeword has runes) and what the runeword in
    /// it would add, to their set or the mercenary's; the best first. Leaf comes out of this like any other, when a staff
    /// with it beats what the character holds. Worked out again when the runes owned change, else every 10 minutes.
    /// </summary>
    public IReadOnlyList<RunewordPlan> Wanted()
    {
        var (owned, worn) = Look();
        var key = WantedKey(owned, worn);
        if (key == _wantedKey && UtcNow - _wantedAt < WantedFor)
            return _wanted;
        using var told = Timed("what the runes make in each kind of base");
        var level = KindsLevel(worn);
        var kinds = _data.Items.Where(i => i.Type.Length > 0 && i.MaxSockets > 0 && i.RequiredLevel <= level && !i.IsQuest).ToList();
        // (Each base weighed once, for the runeword that is best in it. It was weighed for every runeword, against every other
        // one, each time: 5 s the first time, half a second after.)
        var makeable = Makeable(owned);
        // (Which runewords go in a type of item is asked once for all its kinds, and a kind neither of the two can use not weighed.)
        var takes = new Dictionary<(string Type, int Sockets), List<RunewordInfo>>();
        List<RunewordInfo> Takes(Item planned, int sockets) => takes.TryGetValue((planned.TypeCode ?? "", sockets), out var known) ? known
            : takes[(planned.TypeCode ?? "", sockets)] = [.. makeable.Where(r => r.Runes.Count == sockets && Fits(r, planned))];
        var wanted = makeable.Select(r => r.Runes.Count).Distinct()
            .SelectMany(sockets => kinds.Where(i => i.MaxSockets >= sockets).Select(i => Planned(i, sockets)).Where(b => Takes(b, sockets).Count > 0 && IsOfUse(b, worn))
                .Select(b => BestFor(b, owned, worn, Takes(b, sockets))))
            .OfType<RunewordPlan>().GroupBy(p => p.Runeword.Key)
            // (Of two bases as good, the one that takes the least room in the bag.)
            .Select(g => g.MaxBy(p => (Math.Round(p.Gain), -CellsOf(p.Base)))!);
        (_wanted, _wantedKey, _wantedAt) = ([.. wanted.OrderByDescending(p => p.Gain)], key, UtcNow);
        LogShieldsStrength(worn);
        return _wanted;
    }

    // What the character lacks for a base, no more than the points of two levels: null when the character cannot hold it by then.
    private PointsShort? InReach(Item @base, Worn worn) =>
        _gear.ShortOf(worn.Player, @base, worn.Gives) is { } lacks && lacks.Total <= GearEvaluator.PointsToCome(worn.Player, GearEvaluator.LevelsForABase) ? lacks : null;

    // Whether the character or the mercenary could hold it at all.
    private bool IsOfUse(Item @base, Worn worn) =>
        InReach(@base, worn) is not null || (worn.Mercenary is { } merc && GearEvaluator.MercenaryCanWear(merc, @base));

    // How long what is wanted is kept while the runes owned stay the same.
    private static readonly TimeSpan WantedFor = TimeSpan.FromMinutes(10);

    // (And while their level and their points stay what they were: they say what the character can hold.)
    private static string WantedKey(Dictionary<ItemId, int> owned, Worn worn) => $"{worn.Player.Level} {worn.Player.BaseStats.GetValue(StatId.Strength)} {worn.Player.BaseStats.GetValue(StatId.Dexterity)} " + string.Join(",", owned.OrderBy(r => r.Key).Select(r => $"{r.Key}{r.Value}"));

    /// <summary>
    /// The chance that one Countess run drops the rune, at the difficulty: them "Countess Rune" treasure class (three
    /// picks of "Runes 4", "Runes 8" or "Runes 12": up to Ral, Io or Ist), each "Runes n" a choice of its two runes or
    /// the class below, weighed as treasureclassex.txt has it. Most of them come from the bottom: in Nightmare an Io is
    /// one pick in about 40, an El one in 5.
    /// </summary>
    // (Stage 12: TreasureClassOdds.CountessChance.)
    public double CountessChance(ItemId rune, Difficulty difficulty) => _data.TreasureClassOdds.CountessChance(rune, difficulty);

    /// <summary>
    /// The most worth farming of the runewords their runes do not make yet but the Countess's easily would: every rune
    /// missing one the character drops often at this difficulty (about <paramref name="maxRuns"/> runs or fewer for them all, one
    /// over the chance per run each), the runeword in its best base kind clearly better (<paramref name="minGain"/>) than
    /// what the character or the mercenary wears, and worth the time: the gain an hour of runs at least <see cref="WorthAnHour"/>, the
    /// most an hour first. Null when there is none.
    /// </summary>
    public CountessRunewordPlan? CountessTarget(Difficulty difficulty, double minGain, double maxRuns = 30) =>
        AimedAt = TargetOf(difficulty, minGain, maxRuns);

    /// <summary>The runeword last chosen to hunt the runes of (<see cref="CountessTarget"/>), for the wish list; null when none was worth it.</summary>
    public CountessRunewordPlan? AimedAt { get; private set; }

    /// <summary>Whether <paramref name="rune"/> is one the runeword aimed at (<see cref="AimedAt"/>) still lacks: what the runs are made for.</summary>
    /// <param name="rune">The rune.</param>
    public bool IsHunted(ItemId rune) =>
        AimedAt is { } aimed && aimed.Missing.Contains(rune) && OwnedRunes().GetValueOrDefault(rune) < aimed.Plan.Runeword.Runes.Count(r => r == rune);

    private CountessRunewordPlan? TargetOf(Difficulty difficulty, double minGain, double maxRuns)
    {
        var (owned, worn) = Look();
        var level = KindsLevel(worn);
        // (The same answer while nothing it weighs changed: the runes the character owns, what the character and they wear and hold, their
        // levels. Weighing every runeword in every base took 521 ms, every 5 minutes, at the choice of the next activity,
        // standing them still; run3820 21:53:30, 21 December 2026.)
        var staysDead = MercenaryStaysDead?.Invoke() == true;
        var key = string.Join(",", WithGems(owned).OrderBy(o => o.Key).Select(o => $"{o.Key}{o.Value}")) + $"|{difficulty}|{minGain}|{maxRuns}|{worn.Player.Level}|{level}|{staysDead}|"
                  + string.Join(",", worn.Equipped.Concat(worn.Wears).Concat(worn.Hands).Concat(worn.Bases).Select(i => i.Id.Value).Order());
        if (_target is { } known && known.Key == key)
            return known.Target;
        var target = TargetFor(difficulty, minGain, maxRuns, owned, worn, level, staysDead);
        _target = (key, target);
        return target;
    }

    private (string Key, CountessRunewordPlan? Target)? _target;

    private CountessRunewordPlan? TargetFor(Difficulty difficulty, double minGain, double maxRuns, Dictionary<ItemId, int> owned, Worn worn, int level, bool staysDead)
    {
        CountessRunewordPlan? best = null;
        var kept = KeptRunes();
        // (One worn is hunted for again only with the better base for it at hand.)
        var waiting = worn.Bases.Select(b => RemadeIn(b, (owned, worn))).OfType<RunewordPlan>().ToList();
        foreach (var runeword in _data.Runewords.Where(r => r.Enabled && r.Runes.Count > 0))
        {
            // (Those the cube makes of the runes owned are not farmed: three Countess runs for a Thul with 39 Ort in the stash, three of
            // which make one; run4158 09:34:23, 26 December 2026.)
            var missing = ToFarm(runeword, owned, kept);
            if (missing.Count == 0)
                continue;
            var runs = missing.Sum(r => CountessChance(r, difficulty) is var c and > 0 ? 1 / c : double.PositiveInfinity);
            if (runs > maxRuns)
                continue;
            var atHand = waiting.Where(w => w.Runeword == runeword).MaxBy(w => w.Gain);
            var plan = atHand ?? InBestKind(runeword, owned, worn, level);
            if (plan is null || plan.Gain < minGain || (atHand is null && HasMade(plan, worn)) || (plan.ForMercenary ? staysDead : WaitsReady(plan, worn, minGain)))
                continue;
            var target = new CountessRunewordPlan(plan, missing, runs);
            if (target.GainPerHour < WorthAnHour)
                LogNotWorthTheRuns(target);
            else if (target.GainPerHour > (best?.GainPerHour ?? 0))
                best = target;
        }

        return best;
    }

    /// <summary>
    /// True when the item is a base worth keeping: a runeword the runes owned make in it would be a clear upgrade, or the one whose missing runes the
    /// Countess is run for.
    /// </summary>
    public bool IsWorthyBase(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!IsPlain(item) || Sockets(item) is not { } sockets)
            return false;
        var plan = WantedIn(item);
        if (item.Location == ItemLocation.Ground && (sockets > 0 || plan is not null))
            LogSeen(item, plan, "On the ground");
        return plan is not null;
    }

    /// <summary>
    /// Logs a base seen (once a game): its kind, quality and sockets, and the runeword planned in it, or that none is. The
    /// bases let go by otherwise show nowhere.
    /// </summary>
    /// <param name="base">The base, with its sockets.</param>
    /// <param name="plan">What is planned in it; null for nothing.</param>
    /// <param name="where">Where it was seen: "On the ground", "In Fara's shop".</param>
    public void LogSeen(Item @base, RunewordPlan? plan, string where)
    {
        ArgumentNullException.ThrowIfNull(@base);
        if (!_seen.Add(@base.Id))
            return;
        Log(_logger, $"{where}: a {(@base.IsEthereal ? "ethereal " : "")}{@base.Quality.ToString().ToLowerInvariant()} {@base.Info?.Name ?? @base.Class.ToString()} with "
                     + $"{Sockets(@base)} socket{(Sockets(@base) == 1 ? "" : "s")}: "
                     + (plan is null ? _passedOver.TryGetValue(@base.Id, out var why) ? $"left, {why}." : "left, no runeword their runes make in it is clearly better than what is worn." : $"wanted, for {plan}."));
    }

    // The bases logged this game.
    private readonly HashSet<UnitId> _seen = [];

    /// <summary>
    /// Logs the runewords the runes owned can make (at most every ten minutes): each with its runes and stats as made
    /// up, so what the bot thinks of them shows.
    /// </summary>
    public void LogMakeable()
    {
        if (UtcNow - _loggedAt < TimeSpan.FromMinutes(10))
            return;
        _loggedAt = UtcNow;
        var owned = OwnedRunes();
        var makeable = Makeable(owned);
        Log(_logger, $"Runes owned: {string.Join(", ", owned.OrderByDescending(r => r.Value).Select(r => $"{r.Value} {r.Key.ToString().Replace("Rune", "", StringComparison.Ordinal)}"))}. "
                     + $"Runewords they make: {(makeable.Count == 0 ? "none" : string.Join("; ", makeable.Select(Describe)))}.");
    }

    private string Describe(RunewordInfo runeword) =>
        $"{runeword.Name} ({string.Join(" ", runeword.Runes.Select(r => r.ToString().Replace("Rune", "", StringComparison.Ordinal)))}) in {string.Join("/", runeword.Types)}: "
        + StatWords.Of(_data.StatsOf(runeword.Properties));

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
