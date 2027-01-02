using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Diagnostics.Recording;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Learned;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Files;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Automation.Tests.Quests;

// (Stage 54: out of QuestShapesTests, for the act quests' tests too. Stage 55: the act quests' fake and the wearable
// evaluator out of Act1QuestsTests, for Act 2's, with what Act 2 borrows besides. Stage 56: what Act 3 borrows besides.
// Stage 69, step 15: the ILegacyQuestSteps and ILegacyEquipment seams are retired; the fake of them became fakes of the
// roles the real QuestServices takes (the travel, the walk, the grid, the explore, the fights, the objects, the presets,
// the pick-up, what the character carries, the NPCs, the area waits, the waypoint, the cube and the quest weapons' clicks), the
// game's reads a GameReader over the fake game, their read through a heartbeat, and the trail a real ProofTrail whose
// moments are noted as before ("Proof ..."). Services makes the real QuestServices over them. Step 16: the ILegacyActQuests
// seam is retired too; the act quests' fake, FakeActBot, is this one, with fakes of the ActQuestRoles' roles.)

internal sealed class ListLogger : ILogger
{
    public List<string> Lines { get; } = [];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Lines.Add(formatter(state, exception));
}

/// <summary>
/// The SampleBot's steps over a <see cref="FakeGameState"/>: each read is the state's last snapshot; each step is kept
/// in <see cref="Calls"/> and answered in the state as the game would (a container clicked drops its item, a pick-up
/// carries what lies within reach, a portal takes them, the cube makes its output).
/// </summary>
internal sealed partial class FakeQuestBot : IGameReadSource, ITraveler, IWalker, IPlayerGrid, ILevelExplorer, INearbyFight, IBossFight, IObjectUse,
    ILevelPresets, IQuestLoot, ICarriedItems, INpcTalk, IAreaTransitionWaiter, IWaypointActivation, ITransmuter, IWeaponSwap, IScreenshots,
    IActMap, IWalkableGround, IWaypointRegistry, INewGames, ICinematics, INpcMenu, INpcDialogOpener, IGameInput, IQuestLogProof, IRewardAnvil, IMonsterFight,
    ITownPortalHere, IQuestPanels, ICursorClearer, IManaTopUp, IHurtCheck
{
    /// <summary>Where the character stands at first.</summary>
    public static readonly Point Start = new(1000, 1000);

    // The ground about them (a test that looks along it sets one that reaches that far).
    public MapGrid Ground { get; set; } =
        new(new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, new ushort[200 * 200]) });

    private double _seconds;
    private uint _nextItem = 100;

    public FakeQuestBot(AreaId area)
    {
        Reader = new GameReader(new GameProcess(new NoMemory()), new GameDatabase(new NoFiles()), default(GameOffsets)) { Source = this };
        Heart = FakeGame.Heart(() => Character);
        var events = new AutomationEventBus();
        Trail = new ProofTrail(this, events, new AreaArrivalGuard(events));
        // (The moments the trail is asked to picture, noted as the seam's Proof was.)
        events.Subscribe<KeyMoment>(e => Calls.Add($"Proof {e.Moment}"));
        Put("MainPlayer", new MainPlayer
        {
            Class = CharacterClass.Sorceress,
            IsMainPlayer = true,
            Name = "Ayla",
            Area = area,
            Position = Start,
            Stats = new StatList([new Stat(StatId.Level, 30)]),
            BaseStats = new StatList([new Stat(StatId.Level, 30)]),
        });
        Put("Inventory", new Inventory());
    }

    public FakeGameState Game { get; } = new();

    /// <summary>The game's reads, from <see cref="Game"/>.</summary>
    public GameReader Reader { get; }

    /// <summary>Them, read through a heartbeat with no guards.</summary>
    public HeartbeatPlayer Heart { get; }

    /// <summary>The trail, its moments noted in <see cref="Calls"/>.</summary>
    public ProofTrail Trail { get; }

    public FakeClock Clock { get; } = new();

    public List<string> Calls { get; } = [];

    public Dictionary<ObjectId, Point> Presets { get; } = [];

    public Dictionary<MonsterId, Point> MonsterPresets { get; } = [];

    public Dictionary<ObjectId, ItemId> Drops { get; } = [];

    public Dictionary<ObjectId, AreaId> PortalsTo { get; } = [];

    public Action<int>? OnFight { get; set; }

    /// <summary>What happens as a boss is fought, by its name.</summary>
    public Action<string>? OnFightBoss { get; set; }

    public Action<ObjectId>? OnUse { get; set; }

    public Action? OnGoTo { get; set; }

    public Action? OnExplore { get; set; }

    public Action<MonsterId>? OnTalk { get; set; }

    public bool TransmuteFails { get; set; }

    /// <summary>What the field is played for.</summary>
    public FieldMode Field { get; } = new();

    /// <summary>The profile the character plays with.</summary>
    public CharacterProfile Profile { get; set; } = Profiles.FireSorceress;

    /// <summary>Bosses no fight kills.</summary>
    public HashSet<UnitId> Undying { get; } = [];

    /// <summary>Those whose fight ends with them out of sight, no body left.</summary>
    public HashSet<UnitId> Vanishing { get; } = [];

    /// <summary>The highest fire resistance their fire hurts a monster through; null: not asked.</summary>
    public int? FireHurtsUpTo { get; set; }

    /// <summary>Those none of their attacks hurts.</summary>
    public HashSet<UnitId> Unhurt { get; } = [];

    bool IHurtCheck.CanHurt(MainPlayer player, Monster target)
    {
        if (Unhurt.Contains(target.Id))
            return false;
        // (No rule for it set: everything is hurt, as the seal bosses are asked whether they can be.)
        if (FireHurtsUpTo is null)
            return true;
        var kind = Database.Monsters.Find(target.Class)!;
        return kind.ResistancesIn(On).Of(StatId.FireResist) + (target.Mods.Contains(9) ? 50 : 0) <= FireHurtsUpTo;
    }

    // (Each act's areas are numbered from its town on.)
    public AreaId Town => TownNpcs.All.Last(t => t.Town <= Character.Area).Town;

    private MainPlayer Character => Game.Snapshot.Player!;

    private List<Item> Items => Game.Snapshot.Inventory.Items.ToList();

    /// <summary>The real quests' services over this fake's roles (with the quest weapons unless <paramref name="equipment"/> is false).</summary>
    public QuestServices Services(ILogger? logger = null, bool equipment = true) =>
        new(Reader, Heart, this, this, this, this, this, this, this, this, this, this, this, this, this, this, Trail, Clock,
            new ActQuestRoles(Database, this, () => Profile,
                new MonsterQueries(Reader, Database, this, new Lazy<IHurtCheck>(() => this)),
                this, this, this, this, this, this, this, Inputs, this, this, this, this, this, this, this) { PortalAtOnce = _ => Task.FromResult(OpenPortalHere("OpenPortalAtOnce")), Past = Past, SecondsToKill = (_, m) => KillTakes(m), PortalTo = () => PortalTo, BehindABoss = area => Calls.Add($"BehindABoss {area}"), Drink = (kind, _) => { Calls.Add($"Drink {kind}"); return Task.FromResult(OnDrink?.Invoke() == true); }, Mercenary = Mercenary, BringBackMercenary = () => BringBack, SocketBases = SocketBases, ImbueBases = ImbueBases, Field = Field, Bus = Bus ?? RecordingBus.Over(this), Rewards = new WaitingRewards(Reader), LeadOff = Lead, Engagement = Danger, SizeOf = item => Sizes.TryGetValue(item, out var size) ? size : null, CannotKillIn = area => Beyond.GetValueOrDefault(area, []), CannotKillBoss = (area, _) => BossBeyond == area, KilledHere = (area, kind) => Killed.Contains((area, kind)), SuperUniqueKilled = SuperUniquesKilled.Contains },
            equipment ? new EquipmentService(Heart, this) : null, logger);

    /// <summary>The save the game holds ready; null: none.</summary>
    public CharacterSave? Save { get; set; }

    /// <summary>The run past what stands about; null: every way is fought for.</summary>
    public D2Dotnet.Automation.Navigation.RunPast? Past { get; set; }

    /// <summary>The level their town portal stands in; null: none stands.</summary>
    public AreaId? PortalTo { get; set; }

    /// <summary>Why the character would go to town for their dead mercenary; null: they live.</summary>
    public string? BringBack { get; set; }

    /// <summary>The items' cells, wide and high, where a test needs them known.</summary>
    public Dictionary<ItemId, (int Width, int Height)> Sizes { get; } = [];

    /// <summary>What leads monsters off a spot; null: nothing does.</summary>
    public LeadOff? Lead { get; set; }

    /// <summary>What a moment among monsters would cost; null: not known.</summary>
    public Engagement? Danger { get; set; }

    /// <summary>What is known of their mercenary.</summary>
    public D2Dotnet.Automation.Town.MercenaryState Mercenary { get; } = new();

    /// <summary>The kinds their fights killed in an area this game.</summary>
    public HashSet<(AreaId, MonsterId)> Killed { get; } = [];

    /// <summary>The kinds an area always holds that the character cannot kill.</summary>
    public Dictionary<AreaId, MonsterId[]> Beyond { get; } = [];

    /// <summary>The lair of a super unique the character cannot kill (null: none).</summary>
    public AreaId? BossBeyond { get; set; }

    /// <summary>The super uniques their fights killed this game.</summary>
    public HashSet<int> SuperUniquesKilled { get; } = [];

    public T Read<T>(string read) => (T)(read switch
    {
        "Save" => Save,
        "MainPlayer" => Game.Snapshot.Player,
        "Inventory" => Game.Snapshot.Inventory,
        "Objects" => Game.Snapshot.Objects,
        "Monsters" => Game.Snapshot.Monsters,
        "Corpses" => Game.Last.GetValueOrDefault("Corpses") ?? new List<Monster>(),
        "MonsterUnits" => Game.Last.GetValueOrDefault("MonsterUnits") ?? new List<(int Class, uint Mode, Point Position)>(),
        "Quests" => (object)Game.Snapshot.Quests,
        "Menus" => default(OpenMenus),
        "IsInGame" => InGame,
        "Widgets" => AtCharacterSelection
            ? new Dictionary<string, Widget> { ["CharacterSelectPanel"] = new("CharacterSelectPanel", IsActive: true, IsVisible: true) } : new Dictionary<string, Widget>(),
        "Missiles" => Game.Last.GetValueOrDefault("Missiles") ?? Array.Empty<Missile>(),
        _ => throw new InvalidOperationException($"A read of {read}, which this fake does not hold."),
    })!;

    public void Put(string read, object? value) => Game.Apply(new RecordedRead(_seconds += 0.1, 1, read, value));

    public void Show(params GameObject[] objects) => Put("Objects", Game.Snapshot.Objects.Concat(objects).ToList());

    public void Carry(ItemId item, UnitId? id = null) => SetItems([.. Items, new Item { Id = id ?? new UnitId(_nextItem++), Class = item, Location = ItemLocation.Inventory }]);

    public void Wear(UnitId id, ItemId item) => SetItems([.. Items, new Item { Id = id, Class = item, Location = ItemLocation.Equipped }]);

    public void DropOnGround(ItemId item, Point at) =>
        SetItems([.. Items, new Item { Id = new UnitId(_nextItem++), Class = item, Location = ItemLocation.Ground, Position = at }]);

    public void StandAt(Point at) => Put("MainPlayer", Character with { Position = at });

    public ItemId? Worn() => Items.FirstOrDefault(i => i.Location == ItemLocation.Equipped)?.Class;

    public MainPlayer Player() => Character;

    public MainPlayer? ReadPlayer() => Game.Snapshot.Player;

    /// <summary>How long the character needs to kill a monster, in seconds.</summary>
    public Func<Monster, double> KillTakes { get; set; } = _ => 0;

    public IReadOnlyList<Item> ReadItems() => Game.Snapshot.Inventory.Items;

    public IReadOnlyList<GameObject> ReadObjects() => Game.Snapshot.Objects;

    public IReadOnlyList<Monster> ReadMonsters() => Game.Snapshot.Monsters;

    public QuestStatus QuestState(QuestId quest) => Game.Snapshot.Quests.GetValueOrDefault(quest);

    public void TravelTo(AreaId area)
    {
        Calls.Add($"TravelTo {area}");
        OnTravel?.Invoke(area);
        Put("MainPlayer", Character with { Area = area });
    }

    /// <summary>Walks that end where they began (held at a ledge, a pillar).</summary>
    public bool WalksGoNowhere { get; set; }

    /// <summary>What happens at the end of each walk.</summary>
    public Action? OnWalk { get; set; }

    /// <summary>What the last walk was to end on.</summary>
    public Func<bool>? WalkUntil { get; private set; }

    public void WalkTo(Point target, int arriveWithin, Func<bool>? until = null)
    {
        Calls.Add($"WalkTo ({target.X}, {target.Y}) within {arriveWithin}");
        WalkUntil = until;
        if (!WalksGoNowhere)
            Put("MainPlayer", Character with { Position = target });
        OnWalk?.Invoke();
    }

    public void GoTo(Point target, int arriveWithin, Func<bool>? until = null)
    {
        Calls.Add($"GoTo ({target.X}, {target.Y}) within {arriveWithin}");
        Put("MainPlayer", Character with { Position = target });
        OnGoTo?.Invoke();
    }

    public void ExploreLevel(Func<bool>? until = null)
    {
        Calls.Add("ExploreLevel");
        OnExplore?.Invoke();
    }

    public void FightNearby(int range)
    {
        Calls.Add($"FightNearby {range}");
        OnFight?.Invoke(range);
    }

    public bool FightBoss(Func<Monster, bool> isBoss, string name)
    {
        Calls.Add($"FightBoss {name}");
        OnFightBoss?.Invoke(name);
        if (!ReadMonsters().Any(isBoss) || ReadMonsters().Any(m => isBoss(m) && Undying.Contains(m.Id)))
            return false;
        Put("Corpses", Game.Snapshot.Corpses.Concat(ReadMonsters().Where(m => isBoss(m) && !Vanishing.Contains(m.Id)).Select(m => m with { Mode = 12 })).ToList()); // (12: lying dead)
        Put("Monsters", ReadMonsters().Where(m => !isBoss(m)).ToList());
        return true;
    }

    public bool UseObject(ObjectId objectClass, Func<bool>? until = null)
    {
        Calls.Add($"UseObject {objectClass}");
        if (Drops.TryGetValue(objectClass, out var drop))
            DropOnGround(drop, Character.Position);
        if (PortalsTo.TryGetValue(objectClass, out var to))
            Put("MainPlayer", Character with { Area = to });
        Put("Objects", ReadObjects().Select(o => o.Class == objectClass ? o with { Mode = 2 } : o).ToList());
        OnUse?.Invoke(objectClass);
        return until?.Invoke() ?? true;
    }

    public void PickUpNearby(int range)
    {
        Calls.Add($"PickUpNearby {range}");
        SetItems(Items.Select(i => i.Location == ItemLocation.Ground && i.Position.DistanceTo(Character.Position) <= range
            ? i with { Location = ItemLocation.Inventory } : i).ToList());
        OnPickedUp?.Invoke();
    }

    /// <summary>What happens once what lay about is picked up: a trip to town to sell it.</summary>
    public Action? OnPickedUp { get; set; }

    public bool HasItem(ItemId item) =>
        Items.Any(i => i.Class == item && i.Location is ItemLocation.Inventory or ItemLocation.Cursor or ItemLocation.Equipped);

    public void KeepQuestItem(ItemId item) => Calls.Add($"KeepQuestItem {item}");

    public bool TalkTo(MonsterId npc, int speech)
    {
        Calls.Add($"TalkTo {npc} {speech}");
        OnTalk?.Invoke(npc);
        return true;
    }

    public bool WaitForArea(AreaId area, int seconds)
    {
        Calls.Add($"WaitForArea {area} {seconds}");
        return Character.Area == area;
    }

    public void ActivateWaypointHere() => Calls.Add("ActivateWaypointHere");

    public void Transmute(IReadOnlyList<ItemId> inputs, ItemId output)
    {
        Calls.Add($"Transmute {string.Join(", ", inputs)} into {output}");
        if (TransmuteFails)
            return;
        SetItems(Items.Where(i => !inputs.Contains(i.Class)).ToList());
        Carry(output);
    }

    public UnitId? WearInHand(ItemId item)
    {
        Calls.Add($"WearInHand {item}");
        var items = Items;
        if (items.Any(i => i.Class == item && i.Location == ItemLocation.Equipped))
            return null;
        var old = items.FirstOrDefault(i => i.Location == ItemLocation.Equipped);
        SetItems(items.Select(i => i.Class == item ? i with { Location = ItemLocation.Equipped }
            : i == old ? i with { Location = ItemLocation.Inventory } : i).ToList());
        return old?.Id;
    }

    public bool WearOldWeapon(ItemId instead, UnitId? old)
    {
        Calls.Add($"WearOldWeapon {instead} {old}");
        var items = Items;
        // (As the clicks do: whichever quest's weapon is in hand.)
        instead = items.Find(i => i.Location == ItemLocation.Equipped && i.Class is ItemId.KhalimsWill or ItemId.HellforgeHammer)?.Class ?? instead;
        if (WeaponClicksFail || !items.Any(i => i.Class == instead && i.Location == ItemLocation.Equipped))
            return !WeaponClicksFail;
        var weapon = items.FirstOrDefault(i => i.Id == old && i.Location == ItemLocation.Inventory)
            ?? items.FirstOrDefault(i => i.Location == ItemLocation.Inventory && i.Class != instead);
        if (weapon is null)
            return false;
        SetItems(items.Select(i => i == weapon ? i with { Location = ItemLocation.Equipped }
            : i.Class == instead && i.Location == ItemLocation.Equipped ? i with { Location = ItemLocation.Inventory } : i).ToList());
        return true;
    }

    private void SetItems(List<Item> items) => Put("Inventory", Game.Snapshot.Inventory with { Items = items });

    // ---- The roles the QuestServices take, each step noted as the seam's fake noted it ----

    bool ITraveler.HasRouteToTown(AreaId from) => throw new NotSupportedException("The quests ask no way home on foot.");

    Task ITraveler.TravelToAsync(AreaId area, bool fight, CancellationToken cancellationToken)
    {
        TravelTo(area);
        return Task.CompletedTask;
    }

    Task ITraveler.GoToAsync(Point target, int arriveWithin, Func<bool>? until, CancellationToken cancellationToken)
    {
        GoTo(target, arriveWithin, until);
        return Task.CompletedTask;
    }

    Task IWalker.WalkToAsync(MapGrid grid, Point target, int arriveWithin, bool fight, Func<bool>? until, string? what, CancellationToken cancellationToken)
    {
        if (fight)
            WalkTo(target, arriveWithin, until);
        else
            WalkWithoutFighting(target, arriveWithin, until);
        return Task.CompletedTask;
    }

    // (One open level: the walk's fake ignores the grid; the real QuestServices only hands it on.)
    MapGrid IPlayerGrid.GridHere() => Ground;

    string IPlayerGrid.StallFlags(Point from, Point to) => "";

    MapGrid? IPlayerGrid.KnownGrid => null;

    Task ILevelExplorer.ExploreAsync(Func<bool>? until, CancellationToken cancellationToken)
    {
        ExploreLevel(until);
        return Task.CompletedTask;
    }

    Task INearbyFight.FightNearbyAsync(int range, Func<Monster, bool>? worth, CancellationToken cancellationToken)
    {
        if (worth is not null)
            FightNearby(range, worth);
        else
            FightNearby(range);
        return Task.CompletedTask;
    }

    Task<bool> IBossFight.FightAsync(Func<Monster, bool> isBoss, string name, CancellationToken cancellationToken) => Task.FromResult(FightBoss(isBoss, name));

    Task<bool> IObjectUse.UseObjectAsync(ObjectId objectClass, Func<bool>? until, UnitId? only, CancellationToken cancellationToken) =>
        Task.FromResult(only is { } unit ? UseObjectUnit(objectClass, unit, until) : UseObject(objectClass, until));

    Point? ILevelPresets.PresetPosition(AreaId area, ObjectId objectClass) => Presets.TryGetValue(objectClass, out var at) ? at : null;

    Point? ILevelPresets.PresetMonster(AreaId area, MonsterId monster) => MonsterPresets.TryGetValue(monster, out var at) ? at : null;

    Task IQuestLoot.PickUpNearbyAsync(int range, CancellationToken cancellationToken)
    {
        PickUpNearby(range);
        return Task.CompletedTask;
    }

    int ICarriedItems.KeysCarried() => throw new NotSupportedException("The quests count no keys.");

    int ICarriedItems.TownPortals() => throw new NotSupportedException("The quests count no town portals.");

    double ICarriedItems.LowestDurability() => throw new NotSupportedException("The quests ask no durability.");

    Task<bool> INpcTalk.TalkToAsync(MonsterId npc, int speech, CancellationToken cancellationToken) => Task.FromResult(TalkTo(npc, speech));

    Task IAreaTransitionWaiter.WaitWhileInAsync(AreaId start, int seconds, double? stillFor, CancellationToken cancellationToken) =>
        throw new NotSupportedException("The quests wait for an area, not out of one.");

    Task<bool> IAreaTransitionWaiter.WaitForAreaAsync(AreaId area, int seconds, CancellationToken cancellationToken) => Task.FromResult(WaitForArea(area, seconds));

    Task IAreaTransitionWaiter.WaitWhileLoadingAsync(CancellationToken cancellationToken) =>
        throw new NotSupportedException("The quests wait for no loading screen.");

    Task IWaypointActivation.ActivateWaypointHereAsync(CancellationToken cancellationToken)
    {
        ActivateWaypointHere();
        return Task.CompletedTask;
    }

    Task ITransmuter.TransmuteAsync(IReadOnlyList<ItemId> inputs, ItemId output, bool makeRoom, CancellationToken cancellationToken)
    {
        Transmute(inputs, output);
        return Task.CompletedTask;
    }

    bool IWeaponSwap.HasQuestWeaponInHand => Worn() is ItemId.KhalimsWill or ItemId.HellforgeHammer;

    Task<UnitId?> IWeaponSwap.WearInHandAsync(ItemId item, CancellationToken cancellationToken) => Task.FromResult(Wielded(WearInHand(item)));

    Task<bool> IWeaponSwap.WearOldWeaponAsync(ItemId instead, UnitId? old, CancellationToken cancellationToken) => Task.FromResult(WearOldWeapon(instead, old));

    // ---- IScreenshots (the ProofTrail's pictures: only a failure's asked, none taken) ----

    string IScreenshots.Folder => "";

    string? IScreenshots.Screenshot(string reason)
    {
        // (No trail runs: a failure is pictured here, noted as the seam's Failure was.)
        Calls.Add($"Failure {reason}");
        return null;
    }

    // (A picture in the screenshots' own folder is one asked for on the flow: ScreenshotLater.)
    string? IScreenshots.Save(string folder, string prefix, string reason, bool log) => folder == "" ? ((IScreenshots)this).Screenshot(reason) : null;

    void IScreenshots.KeepWithinBudget()
    {
    }

    void IScreenshots.Flush()
    {
    }

    // ---- What the acts' quests ask beyond the shared steps (the ActQuestRoles) ----

    /// <summary>The game's data the act quests ask (none of a game's files, so empty, unless set before <see cref="Services"/>).</summary>
    public GameDatabase Database { get; set; } = new(new NoFiles());

    public List<(int ClassId, Point Position)> Npcs { get; } = [];

    public HashSet<ActId> ActsBeen { get; } = [];

    public Dictionary<ActId, AreaId[]> Waypoints { get; } = [];

    public HashSet<AreaId> Have { get; } = [];

    public AreaId? FailWaypoint { get; set; }

    /// <summary>What a journey brings with it.</summary>
    public Action<AreaId>? OnTravel { get; set; }

    public bool AnvilWorks { get; set; }

    /// <summary>What the last anvil was asked to take.</summary>
    public Func<Item, bool>? AnvilFits { get; private set; }

    /// <summary>Who tells the base Larzuk's sockets are for, set before the services are made.</summary>
    public ISocketBases? SocketBases { get; set; }

    public Action? OnNewGame { get; set; }

    public Action? OnWalkWithoutFighting { get; set; }

    public Action<MonsterId, int>? OnChoose { get; set; }

    public Action<int>? OnKey { get; set; }

    public void SetQuest(QuestId quest, QuestStatus status) =>
        Put("Quests", new Dictionary<QuestId, QuestStatus>(Game.Snapshot.Quests) { [quest] = status });

    public void SetStats(int energy, int statPoints) => Put("MainPlayer", Character with
    {
        Stats = new StatList([new Stat(StatId.Level, 30), new Stat(StatId.StatPoints, statPoints), new Stat(StatId.Energy, energy)]),
        BaseStats = new StatList([new Stat(StatId.Level, 30), new Stat(StatId.Energy, energy)]),
    });

    public void MoveTo(AreaId to) => Put("MainPlayer", Character with { Area = to });

    public void CarryItem(Item item) => SetItems([.. Items, item]);

    public void ReadTheScroll() =>
        SetItems([.. Items.Select(i => i.Class == ItemId.ScrollOfInifuss ? i with { Class = ItemId.KeyToTheCairnStones } : i)]);

    public IReadOnlyList<(int ClassId, Point Position)> NpcPresets(AreaId area) => Npcs;

    public void WalkWithoutFighting(Point target, int arriveWithin, Func<bool>? until = null)
    {
        Calls.Add($"WalkWithoutFighting ({target.X}, {target.Y}) within {arriveWithin}");
        OnWalkWithoutFighting?.Invoke();
    }

    public bool UseObjectUnit(ObjectId objectClass, UnitId only, Func<bool>? until = null)
    {
        Calls.Add($"UseObjectUnit {objectClass} {only}");
        return until?.Invoke() ?? true;
    }

    public Task NewGameAsync(Difficulty? difficulty = null, CancellationToken cancellationToken = default)
    {
        NewGame();
        return Task.CompletedTask;
    }

    public void NewGame()
    {
        Calls.Add("NewGame");
        OnNewGame?.Invoke();
    }

    public bool HasBeenInAct(ActId act, ActId current) => ActsBeen.Contains(act);

    public Task<bool> WaitThroughCinematicAsync(AreaId area, int seconds = 300, Func<bool>? done = null, CancellationToken cancellationToken = default) => Task.FromResult(WaitThroughCinematic(area, seconds));

    public bool WaitThroughCinematic(AreaId area, int seconds)
    {
        Calls.Add($"WaitThroughCinematic {area} {seconds}");
        return ReadPlayer()?.Area == area;
    }

    public Task SkipArrivalAsync(CancellationToken cancellationToken = default)
    {
        SkipArrival();
        return Task.CompletedTask;
    }

    public void SkipArrival() => Calls.Add("SkipArrival");

    // (Stage 64: the seam's check is awaited, TravelEast's waiting through the closing cinematic.)
    public async Task<bool> ChooseOptionUntilAsync(MonsterId npc, Func<CancellationToken, Task<bool>> done, double settle, int option, CancellationToken cancellationToken)
    {
        Calls.Add($"ChooseOption {npc} {option} settle {settle}");
        OnChoose?.Invoke(npc, option);
        return await done(cancellationToken);
    }

    public bool ChooseOption(MonsterId npc, Func<bool> done, double settle, int option)
    {
        Calls.Add($"ChooseOption {npc} {option} settle {settle}");
        OnChoose?.Invoke(npc, option);
        return done();
    }

    public Task<bool> ChooseOptionByKeysAsync(MonsterId npc, Func<bool> done, double settle, int option, CancellationToken cancellationToken = default) => Task.FromResult(ChooseOptionByKeys(npc, done, settle, option));

    public bool ChooseOptionByKeys(MonsterId npc, Func<bool> done, double settle, int option)
    {
        Calls.Add($"ChooseOptionByKeys {npc} {option} settle {settle}");
        // The menu waits: a second on, the confirmation's Enter goes.
        for (var i = 0; i < 4; i++)
        {
            if (done())
                return true;
            Clock.Sleep(TimeSpan.FromMilliseconds(600), "ChooseOptionByKeys");
        }

        return done();
    }

    public void PressKey(int virtualKey)
    {
        Calls.Add($"PressKey {virtualKey}");
        OnKey?.Invoke(virtualKey);
    }

    Task<bool> INpcDialogOpener.OpenDialogAsync(MonsterId npc, CancellationToken cancellationToken) =>
        throw new NotSupportedException("The quests talk to an NPC; they leave no dialog open.");

    public Task CloseDialogAsync(CancellationToken cancellationToken = default)
    {
        CloseDialog();
        return Task.CompletedTask;
    }

    public void CloseDialog() => Calls.Add("CloseDialog");

    public Task TakeAsync(string moment, CancellationToken cancellationToken = default)
    {
        Calls.Add($"ProofQuestLog {moment}");
        return Task.CompletedTask;
    }

    public IReadOnlyList<AreaId> WaypointsOf(ActId act) => Waypoints.GetValueOrDefault(act, []);

    public bool Has(MainPlayer player, AreaId area) => Have.Contains(area);

    IReadOnlySet<AreaId> IWaypointRegistry.Known(MainPlayer player) => Have;

    void IWaypointRegistry.Remember(AreaId area) => throw new NotSupportedException("The quests record no waypoint themselves.");

    bool IWaypointRegistry.Forget(AreaId area) => throw new NotSupportedException("The quests forget no waypoint.");

    public Task<bool> ActivateWaypointAsync(bool force, CancellationToken cancellationToken = default) => Task.FromResult(ActivateWaypoint(force));

    public bool ActivateWaypoint(bool force)
    {
        Calls.Add("ActivateWaypoint");
        if (ReadPlayer()?.Area is not { } here || here == FailWaypoint)
            return false;
        Have.Add(here);
        return true;
    }

    public Task<bool> AnvilAsync(QuestId quest, MonsterId giver, string what, Func<Item, bool> fits, CancellationToken cancellationToken = default) => Task.FromResult(Anvil(quest, giver, what, fits));

    public bool Anvil(QuestId quest, MonsterId giver, string what, Func<Item, bool> fits)
    {
        Calls.Add($"Anvil {quest} {giver} {what}");
        AnvilFits = fits;
        if (!AnvilWorks)
            return false;
        SetQuest(quest, QuestStatus.RewardGranted);
        return true;
    }

    // ---- Act 2 (stage 55) ----

    /// <summary>The act whose map the character is in (Act 2 unless set).</summary>
    public ActId Act { get; set; } = ActId.Act2;

    /// <summary>The levels whose map places an object, and which.</summary>
    public Dictionary<AreaId, ObjectId> Placed { get; } = [];

    /// <summary>What the orifice's panel takes when its button is pressed (the staff put in, the quest log moved on).</summary>
    public Action? OnImbueAccept { get; set; }

    public bool ImbueOpen { get; set; }

    public Item? OnCursor { get; private set; }

    /// <summary>Where their town portal takes them back to from town (none when the character has no portal).</summary>
    public AreaId? PortalBackTo { get; set; }

    GeneratedAct IActMap.Act => new() { Act = Act, Difficulty = On };

    GeneratedAct? IActMap.KnownAct => null;

    public void SetItemsTo(List<Item> items) => SetItems(items);

    public bool LevelPlaces(AreaId area, ObjectId objectClass) => Placed.TryGetValue(area, out var placed) && placed == objectClass;

    public Task FightAsync(UnitId monster, int seconds, CancellationToken cancellationToken = default)
    {
        Fight(monster, seconds);
        return Task.CompletedTask;
    }

    public void Fight(UnitId monster, int seconds)
    {
        Calls.Add($"Fight {monster} {seconds}");
        Put("Corpses", Game.Snapshot.Corpses.Concat(ReadMonsters().Where(m => m.Id == monster && !Vanishing.Contains(m.Id)).Select(m => m with { Mode = 12 })).ToList()); // (12: lying dead)
        Put("Monsters", ReadMonsters().Where(m => m.Id != monster).ToList());
    }

    public Task<bool> OpenPortalHereAsync(CancellationToken cancellationToken = default) => Task.FromResult(OpenPortalHere());

    /// <summary>What the game does as a portal opens.</summary>
    public Action? OnOpenPortal { get; set; }

    public bool OpenPortalHere(string call = "OpenPortalHere")
    {
        Calls.Add(call);
        OnOpenPortal?.Invoke();
        return true;
    }

    public Task<bool> ReturnThroughPortalAsync(AreaId area, CancellationToken cancellationToken = default) => Task.FromResult(ReturnThroughPortal(area));

    public bool ReturnThroughPortal(AreaId area)
    {
        Calls.Add($"ReturnThroughPortal {area}");
        if (PortalBackTo != area)
            return false;
        MoveTo(area);
        return true;
    }

    public Task OpenInventoryAsync(CancellationToken cancellationToken = default)
    {
        OpenInventory();
        return Task.CompletedTask;
    }

    public void OpenInventory() => Calls.Add("OpenInventory");

    public void ClosePanels()
    {
        Calls.Add("ClosePanels");
        ImbueOpen = false;
    }

    public Task ClearCursorAsync(CancellationToken cancellationToken = default)
    {
        ClearCursor();
        return Task.CompletedTask;
    }

    public void ClearCursor() => Calls.Add("ClearCursor");

    public bool ImbuePanelOpen() => ImbueOpen;

    public Task ImbuePickUpAsync(Item item, string why, CancellationToken cancellationToken = default)
    {
        ImbuePickUp(item, why);
        return Task.CompletedTask;
    }

    public void ImbuePickUp(Item item, string why)
    {
        Calls.Add($"ImbuePickUp {item.Class} {why}");
        OnCursor = item;
        SetItems(Items.Select(i => i.Id == item.Id ? i with { Location = ItemLocation.Cursor } : i).ToList());
    }

    public Task ImbueDropAsync(string why, CancellationToken cancellationToken = default)
    {
        ImbueDrop(why);
        return Task.CompletedTask;
    }

    public void ImbueDrop(string why)
    {
        Calls.Add($"ImbueDrop {why}");
        // (Into the orifice's slot: no longer theirs.)
        if (OnCursor is { } held)
            SetItems(Items.Where(i => i.Id != held.Id).ToList());
    }

    public Task ImbueAcceptAsync(string why, CancellationToken cancellationToken = default)
    {
        ImbueAccept(why);
        return Task.CompletedTask;
    }

    public void ImbueAccept(string why)
    {
        Calls.Add($"ImbueAccept {why}");
        OnImbueAccept?.Invoke();
    }

    // ---- Act 3 (stage 56) ----

    /// <summary>What a mana top-up does (the potions drunk, their mana up).</summary>
    /// <summary>What a potion drunk ahead of a fight does; false or null: none in the belt.</summary>
    public Func<bool>? OnDrink { get; set; }

    public Action<int>? OnTopUpMana { get; set; }

    /// <summary>What a right click on an item of the inventory does (the Potion of Life drunk: gone).</summary>
    public Action<Item>? OnRightClick { get; set; }

    public Task<bool> TopUpManaAsync(int percent, CancellationToken cancellationToken = default) => Task.FromResult(TopUpMana(percent));

    public bool TopUpMana(int percent)
    {
        Calls.Add($"TopUpMana {percent}");
        OnTopUpMana?.Invoke(percent);
        return true;
    }

    public void RightClickInInventory(Item item)
    {
        Calls.Add($"RightClickInInventory {item.Class}");
        OnRightClick?.Invoke(item);
    }

    private static NotSupportedException NoClicks() => new("The quests press keys only; their clicks are the roles'.");

    private sealed class NoFiles : IGameFileProvider
    {
        public bool Exists(string path) => false;

        public byte[]? ReadFile(string path) => null;

        public IEnumerable<string> EnumerateFiles(string directory) => [];
    }

    private sealed class NoMemory : IProcessMemory
    {
        public uint ProcessId => 0;

        public nuint ModuleBaseAddress => 0;

        public uint ModuleSize => 0;

        public bool TryRead(nuint address, Span<byte> buffer) => throw new InvalidOperationException($"A read of the process at {address:X}.");

        public void Dispose()
        {
        }
    }
}

/// <summary>Every item but potions has a slot and can be worn.</summary>
internal sealed class Wearable : IItemEvaluator
{
    public GearSlot SlotOf(Item item) => GearSlot.Torso;

    public bool CanWear(MainPlayer player, Item item) => true;

    public double? Score(Item item, CharacterClass characterClass) => 1;

    public double? Gain(Item item, MainPlayer player, IReadOnlyList<Item> equipped) => 0;

    public bool IsUpgrade(Item item, MainPlayer player, IReadOnlyList<Item> equipped, double margin = 1) => false;

    public bool IsWorthPickingUp(Item item, MainPlayer player, IReadOnlyList<Item> equipped, int totalGold, Monster? mercenary = null,
        IReadOnlyList<Item>? mercenaryWears = null) => throw new InvalidOperationException("No pick-up asked of the quests' gear rules.");
}
