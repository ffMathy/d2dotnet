using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Quests;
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
// the pick-up, what she carries, the NPCs, the area waits, the waypoint, the cube and the quest weapons' clicks), the
// game's reads a GameReader over the fake game, her read through a heartbeat, and the trail a real ProofTrail whose
// moments are noted as before ("Proof ..."). Services makes the real QuestServices over them.)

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
/// carries what lies within reach, a portal takes her, the cube makes its output).
/// </summary>
internal class FakeQuestBot : IGameReadSource, ITraveler, IWalker, IPlayerGrid, ILevelExplorer, INearbyFight, IBossFight, IObjectUse,
    ILevelPresets, IQuestLoot, ICarriedItems, INpcTalk, IAreaTransitionWaiter, IWaypointActivation, ITransmuter, IWeaponSwap, IScreenshots
{
    /// <summary>Where she stands at first.</summary>
    public static readonly Point Start = new(1000, 1000);

    private readonly MapGrid _grid =
        new(new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, new ushort[200 * 200]) });

    private double _seconds;
    private uint _nextItem = 100;

    public FakeQuestBot(AreaId area)
    {
        Reader = new GameReader(new GameProcess(new NoMemory()), new GameDatabase(new NoFiles()), default(GameOffsets)) { Source = this };
        Heart = FakeGame.Heart(() => Her);
        var events = new AutomationEventBus();
        Trail = new ProofTrail(this, events, new AreaArrivalGuard(events));
        // (The moments the trail is asked to picture, noted as the seam's Proof was.)
        events.Subscribe<KeyMoment>(e => Calls.Add($"Proof {e.Moment}"));
        Put("MainPlayer", new MainPlayer
        {
            Class = CharacterClass.Sorceress,
            IsMainPlayer = true,
            Name = "Her",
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

    /// <summary>Her, read through a heartbeat with no guards.</summary>
    public HeartbeatPlayer Heart { get; }

    /// <summary>The trail, its moments noted in <see cref="Calls"/>.</summary>
    public ProofTrail Trail { get; }

    public FakeClock Clock { get; } = new();

    public InMemoryWieldStore Store { get; } = new();

    public List<string> Calls { get; } = [];

    public Dictionary<ObjectId, Point> Presets { get; } = [];

    public Dictionary<MonsterId, Point> MonsterPresets { get; } = [];

    public Dictionary<ObjectId, ItemId> Drops { get; } = [];

    public Dictionary<ObjectId, AreaId> PortalsTo { get; } = [];

    public Action<int>? OnFight { get; set; }

    public Action<ObjectId>? OnUse { get; set; }

    public Action? OnGoTo { get; set; }

    public Action? OnExplore { get; set; }

    public Action<MonsterId>? OnTalk { get; set; }

    public bool TransmuteFails { get; set; }

    // (Each act's areas are numbered from its town on.)
    public AreaId Town => TownNpcs.All.Last(t => t.Town <= Her.Area).Town;

    protected MainPlayer Her => Game.Snapshot.Player!;

    protected List<Item> Items => Game.Snapshot.Inventory.Items.ToList();

    /// <summary>The real quests' services over this fake's roles (with the quest weapons unless <paramref name="equipment"/> is false).</summary>
    public QuestServices Services(ILogger? logger = null, bool equipment = true) =>
        new(Reader, Heart, this, this, this, this, this, this, this, this, this, this, this, this, this, this, Trail, Clock,
            equipment ? new EquipmentService(Heart, this, Store) : null, logger);

    public T Read<T>(string read) => (T)(read switch
    {
        "MainPlayer" => Game.Snapshot.Player,
        "Inventory" => Game.Snapshot.Inventory,
        "Objects" => Game.Snapshot.Objects,
        "Monsters" => Game.Snapshot.Monsters,
        "Quests" => (object)Game.Snapshot.Quests,
        _ => throw new InvalidOperationException($"A read of {read}, which this fake does not hold."),
    })!;

    public void Put(string read, object? value) => Game.Apply(new RecordedRead(_seconds += 0.1, 1, read, value));

    public void Show(params GameObject[] objects) => Put("Objects", Game.Snapshot.Objects.Concat(objects).ToList());

    public void Carry(ItemId item, UnitId? id = null) => SetItems([.. Items, new Item { Id = id ?? new UnitId(_nextItem++), Class = item, Location = ItemLocation.Inventory }]);

    public void Wear(UnitId id, ItemId item) => SetItems([.. Items, new Item { Id = id, Class = item, Location = ItemLocation.Equipped }]);

    public void DropOnGround(ItemId item, Point at) =>
        SetItems([.. Items, new Item { Id = new UnitId(_nextItem++), Class = item, Location = ItemLocation.Ground, Position = at }]);

    public void StandAt(Point at) => Put("MainPlayer", Her with { Position = at });

    public ItemId? Worn() => Items.FirstOrDefault(i => i.Location == ItemLocation.Equipped)?.Class;

    public MainPlayer Player() => Her;

    public MainPlayer? ReadPlayer() => Game.Snapshot.Player;

    public IReadOnlyList<Item> ReadItems() => Game.Snapshot.Inventory.Items;

    public IReadOnlyList<GameObject> ReadObjects() => Game.Snapshot.Objects;

    public IReadOnlyList<Monster> ReadMonsters() => Game.Snapshot.Monsters;

    public QuestStatus QuestState(QuestId quest) => Game.Snapshot.Quests.GetValueOrDefault(quest);

    public void TravelTo(AreaId area)
    {
        Calls.Add($"TravelTo {area}");
        Put("MainPlayer", Her with { Area = area });
    }

    public void WalkTo(Point target, int arriveWithin, Func<bool>? until = null)
    {
        Calls.Add($"WalkTo ({target.X}, {target.Y}) within {arriveWithin}");
        Put("MainPlayer", Her with { Position = target });
    }

    public void GoTo(Point target, int arriveWithin, Func<bool>? until = null)
    {
        Calls.Add($"GoTo ({target.X}, {target.Y}) within {arriveWithin}");
        Put("MainPlayer", Her with { Position = target });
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
        if (!ReadMonsters().Any(isBoss))
            return false;
        Put("Monsters", ReadMonsters().Where(m => !isBoss(m)).ToList());
        return true;
    }

    public bool UseObject(ObjectId objectClass, Func<bool>? until = null)
    {
        Calls.Add($"UseObject {objectClass}");
        if (Drops.TryGetValue(objectClass, out var drop))
            DropOnGround(drop, Her.Position);
        if (PortalsTo.TryGetValue(objectClass, out var to))
            Put("MainPlayer", Her with { Area = to });
        Put("Objects", ReadObjects().Select(o => o.Class == objectClass ? o with { Mode = 2 } : o).ToList());
        OnUse?.Invoke(objectClass);
        return until?.Invoke() ?? true;
    }

    public void PickUpNearby(int range)
    {
        Calls.Add($"PickUpNearby {range}");
        SetItems(Items.Select(i => i.Location == ItemLocation.Ground && i.Position.DistanceTo(Her.Position) <= range
            ? i with { Location = ItemLocation.Inventory } : i).ToList());
    }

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
        return Her.Area == area;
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

    public void WearOldWeapon(ItemId instead, UnitId? old)
    {
        Calls.Add($"WearOldWeapon {instead} {old}");
        var items = Items;
        if (!items.Any(i => i.Class == instead && i.Location == ItemLocation.Equipped))
            return;
        var weapon = items.FirstOrDefault(i => i.Id == old && i.Location == ItemLocation.Inventory)
            ?? items.FirstOrDefault(i => i.Location == ItemLocation.Inventory && i.Class != instead);
        if (weapon is null)
            return;
        SetItems(items.Select(i => i == weapon ? i with { Location = ItemLocation.Equipped }
            : i.Class == instead && i.Location == ItemLocation.Equipped ? i with { Location = ItemLocation.Inventory } : i).ToList());
    }

    protected void SetItems(List<Item> items) => Put("Inventory", Game.Snapshot.Inventory with { Items = items });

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
        WalkTo(target, arriveWithin, until);
        return Task.CompletedTask;
    }

    // (One open level: the walk's fake ignores the grid; the real QuestServices only hands it on.)
    MapGrid IPlayerGrid.GridHere() => _grid;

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
            throw new NotSupportedException("The quests' services fight all about her.");
        FightNearby(range);
        return Task.CompletedTask;
    }

    Task<bool> IBossFight.FightAsync(Func<Monster, bool> isBoss, string name, CancellationToken cancellationToken) => Task.FromResult(FightBoss(isBoss, name));

    Task<bool> IObjectUse.UseObjectAsync(ObjectId objectClass, Func<bool>? until, UnitId? only, CancellationToken cancellationToken)
    {
        if (only is not null)
            throw new NotSupportedException("The quests' services click the nearest of a class.");
        return Task.FromResult(UseObject(objectClass, until));
    }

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

    Task<UnitId?> IWeaponSwap.WearInHandAsync(ItemId item, CancellationToken cancellationToken) => Task.FromResult(WearInHand(item));

    Task IWeaponSwap.WearOldWeaponAsync(ItemId instead, UnitId? old, CancellationToken cancellationToken)
    {
        WearOldWeapon(instead, old);
        return Task.CompletedTask;
    }

    // ---- IScreenshots (the ProofTrail's pictures: none taken) ----

    string IScreenshots.Folder => "";

    string? IScreenshots.Screenshot(string reason) => null;

    string? IScreenshots.Save(string folder, string prefix, string reason, bool log) => null;

    void IScreenshots.KeepWithinBudget()
    {
    }

    void IScreenshots.Flush()
    {
    }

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

/// <summary>The quest steps' fake with what the moved act quests borrow besides (<see cref="ILegacyActQuests"/>).</summary>
internal sealed class FakeActBot(AreaId area) : FakeQuestBot(area), ILegacyActQuests
{
    public GameDatabase? Database { get; set; }

    public List<(int ClassId, Point Position)> Npcs { get; } = [];

    public HashSet<ActId> ActsBeen { get; } = [];

    public Dictionary<ActId, AreaId[]> Waypoints { get; } = [];

    public HashSet<AreaId> Have { get; } = [];

    public AreaId? FailWaypoint { get; set; }

    public bool AnvilWorks { get; set; }

    public Action? OnNewGame { get; set; }

    public Action? OnWalkWithoutFighting { get; set; }

    public Action<MonsterId, int>? OnChoose { get; set; }

    public Action<int>? OnKey { get; set; }

    // (Read by the boss quests before they need it, as bot.Data was: null where a test needs none.)
    public GameDatabase Data => Database!;

    public Difficulty Difficulty => On;

    public CharacterProfile Profile => Profiles.FireSorceress;

    public void SetQuest(QuestId quest, QuestStatus status) =>
        Put("Quests", new Dictionary<QuestId, QuestStatus>(Game.Snapshot.Quests) { [quest] = status });

    public void SetStats(int energy, int statPoints) => Put("MainPlayer", Her with
    {
        Stats = new StatList([new Stat(StatId.Level, 30), new Stat(StatId.StatPoints, statPoints), new Stat(StatId.Energy, energy)]),
        BaseStats = new StatList([new Stat(StatId.Level, 30), new Stat(StatId.Energy, energy)]),
    });

    public void MoveTo(AreaId to) => Put("MainPlayer", Her with { Area = to });

    public void CarryItem(Item item) => SetItems([.. Items, item]);

    public void ReadTheScroll() =>
        SetItems([.. Items.Select(i => i.Class == ItemId.ScrollOfInifuss ? i with { Class = ItemId.KeyToTheCairnStones } : i)]);

    public OpenMenus ReadMenus() => default;

    public IReadOnlyList<(int ClassId, Point Position)> NpcPresets() => Npcs;

    public Task WalkWithoutFightingAsync(Point target, int arriveWithin, Func<bool>? until = null, CancellationToken cancellationToken = default)
    {
        WalkWithoutFighting(target, arriveWithin, until);
        return Task.CompletedTask;
    }

    public void WalkWithoutFighting(Point target, int arriveWithin, Func<bool>? until = null)
    {
        Calls.Add($"WalkWithoutFighting ({target.X}, {target.Y}) within {arriveWithin}");
        OnWalkWithoutFighting?.Invoke();
    }

    public Task<bool> UseObjectUnitAsync(ObjectId objectClass, UnitId only, Func<bool>? until = null, CancellationToken cancellationToken = default) => Task.FromResult(UseObjectUnit(objectClass, only, until));

    public bool UseObjectUnit(ObjectId objectClass, UnitId only, Func<bool>? until = null)
    {
        Calls.Add($"UseObjectUnit {objectClass} {only}");
        return until?.Invoke() ?? true;
    }

    public Task NewGameAsync(CancellationToken cancellationToken = default)
    {
        NewGame();
        return Task.CompletedTask;
    }

    public void NewGame()
    {
        Calls.Add("NewGame");
        OnNewGame?.Invoke();
    }

    public bool HasBeenInAct(ActId act) => ActsBeen.Contains(act);

    public Task<bool> WaitThroughCinematicAsync(AreaId area, int seconds, CancellationToken cancellationToken = default) => Task.FromResult(WaitThroughCinematic(area, seconds));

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
    public async Task<bool> ChooseOptionAsync(MonsterId npc, Func<CancellationToken, Task<bool>> done, double settle, int option, CancellationToken cancellationToken = default)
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

    public Task CloseDialogAsync(CancellationToken cancellationToken = default)
    {
        CloseDialog();
        return Task.CompletedTask;
    }

    public void CloseDialog() => Calls.Add("CloseDialog");

    public void Failure(string message) => Calls.Add($"Failure {message}");

    public void ProofQuestLog(string moment) => Calls.Add($"ProofQuestLog {moment}");

    public IReadOnlyList<AreaId> WaypointsOf(ActId act) => Waypoints.GetValueOrDefault(act, []);

    public bool HasWaypoint(MainPlayer player, AreaId area) => Have.Contains(area);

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
        if (!AnvilWorks)
            return false;
        SetQuest(quest, QuestStatus.RewardGranted);
        return true;
    }

    // ---- Act 2 (stage 55) ----

    /// <summary>The act whose map she is in (Act 2 unless set).</summary>
    public ActId Act { get; set; } = ActId.Act2;

    /// <summary>The levels whose map places an object, and which.</summary>
    public Dictionary<AreaId, ObjectId> Placed { get; } = [];

    /// <summary>What the orifice's panel takes when its button is pressed (the staff put in, the quest log moved on).</summary>
    public Action? OnImbueAccept { get; set; }

    public bool ImbueOpen { get; set; }

    public Item? OnCursor { get; private set; }

    /// <summary>Where her town portal takes her back to from town (none when she has no portal).</summary>
    public AreaId? PortalBackTo { get; set; }

    public ActId CurrentAct => Act;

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
        Put("Monsters", ReadMonsters().Where(m => m.Id != monster).ToList());
    }

    public Task<bool> OpenPortalHereAsync(CancellationToken cancellationToken = default) => Task.FromResult(OpenPortalHere());

    public bool OpenPortalHere()
    {
        Calls.Add("OpenPortalHere");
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
        // (Into the orifice's slot: no longer hers.)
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

    /// <summary>What a mana top-up does (the potions drunk, her mana up).</summary>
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

    // ---- Act 5 (stage 58) ----

    /// <summary>Where each level places objects of each class (the cages).</summary>
    public Dictionary<(AreaId Area, ObjectId Class), List<Point>> Placements { get; } = [];

    /// <summary>What a fight that passes some over does (the waves killed).</summary>
    public Action<int>? OnFightWorth { get; set; }

    /// <summary>The inputs sent so far.</summary>
    public int Inputs { get; set; }

    public bool InGame { get; set; } = true;

    public bool AtCharacterSelection { get; set; }

    public Difficulty On { get; set; } = Difficulty.Normal;

    /// <summary>What starting a game on a difficulty does (true: started).</summary>
    public Func<Difficulty, bool>? OnStart { get; set; }

    public IReadOnlyList<Point> PresetPositions(AreaId area, ObjectId objectClass) => Placements.GetValueOrDefault((area, objectClass), []);

    public Task FightNearbyAsync(int range, Func<Monster, bool> worth, CancellationToken cancellationToken = default)
    {
        FightNearby(range, worth);
        return Task.CompletedTask;
    }

    public void FightNearby(int range, Func<Monster, bool> worth)
    {
        Calls.Add($"FightNearbyWorth {range}");
        OnFightWorth?.Invoke(range);
    }

    public IReadOnlyList<Monster> Enemies(Point from, int range) =>
        ReadMonsters().Where(m => m.IsEnemy && m.Class != MonsterId.POW && from.DistanceTo(m.Position) <= range).OrderBy(m => from.DistanceTo(m.Position)).ToList();

    public Point? NearestWalkable(Point target, int within) => target;

    public int InputCount => Inputs;

    public bool IsInGame() => InGame;

    public bool IsInCharacterSelection() => AtCharacterSelection;

    public Task SkipEndCinematicAsync(TimeSpan limit, CancellationToken cancellationToken = default)
    {
        SkipEndCinematic(limit);
        return Task.CompletedTask;
    }

    public void SkipEndCinematic(TimeSpan limit) => Calls.Add($"SkipEndCinematic {limit.TotalMinutes}");

    public Task<bool> StartFromCharacterSelectionAsync(Difficulty difficulty, CancellationToken cancellationToken = default) => Task.FromResult(StartFromCharacterSelection(difficulty));

    public bool StartFromCharacterSelection(Difficulty difficulty)
    {
        Calls.Add($"StartFromCharacterSelection {difficulty}");
        return BeginGame(difficulty);
    }

    public Task<bool> NewGameOnAsync(Difficulty difficulty, CancellationToken cancellationToken = default) => Task.FromResult(NewGameOn(difficulty));

    public bool NewGameOn(Difficulty difficulty)
    {
        Calls.Add($"NewGameOn {difficulty}");
        return BeginGame(difficulty);
    }

    private bool BeginGame(Difficulty difficulty)
    {
        if (!(OnStart?.Invoke(difficulty) ?? true))
            return false;
        On = difficulty;
        return true;
    }
}
