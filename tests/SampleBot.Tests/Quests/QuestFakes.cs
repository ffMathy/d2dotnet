using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Data;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Automation.Tests.Quests;

// (Stage 54: out of QuestShapesTests, for the act quests' tests too. Stage 55: the act quests' fake and the wearable
// evaluator out of Act1QuestsTests, for Act 2's, with what Act 2 borrows besides. Stage 56: what Act 3 borrows besides.)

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
internal class FakeQuestBot : ILegacyQuestSteps, ILegacyEquipment
{
    /// <summary>Where she stands at first.</summary>
    public static readonly Point Start = new(1000, 1000);

    private double _seconds;
    private uint _nextItem = 100;

    public FakeQuestBot(AreaId area)
    {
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

    public string CharacterName => Her.Name;

    protected MainPlayer Her => Game.Snapshot.Player!;

    protected List<Item> Items => Game.Snapshot.Inventory.Items.ToList();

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

    public Task TravelToAsync(AreaId area, CancellationToken cancellationToken = default)
    {
        TravelTo(area);
        return Task.CompletedTask;
    }

    public void TravelTo(AreaId area)
    {
        Calls.Add($"TravelTo {area}");
        Put("MainPlayer", Her with { Area = area });
    }

    public Point? PresetPosition(ObjectId objectClass, AreaId? area = null) => Presets.TryGetValue(objectClass, out var at) ? at : null;

    public Point? PresetMonster(MonsterId monster) => MonsterPresets.TryGetValue(monster, out var at) ? at : null;

    public Task WalkToAsync(Point target, int arriveWithin, Func<bool>? until = null, CancellationToken cancellationToken = default)
    {
        WalkTo(target, arriveWithin, until);
        return Task.CompletedTask;
    }

    public void WalkTo(Point target, int arriveWithin, Func<bool>? until = null)
    {
        Calls.Add($"WalkTo ({target.X}, {target.Y}) within {arriveWithin}");
        Put("MainPlayer", Her with { Position = target });
    }

    public Task GoToAsync(Point target, int arriveWithin, Func<bool>? until = null, CancellationToken cancellationToken = default)
    {
        GoTo(target, arriveWithin, until);
        return Task.CompletedTask;
    }

    public void GoTo(Point target, int arriveWithin, Func<bool>? until = null)
    {
        Calls.Add($"GoTo ({target.X}, {target.Y}) within {arriveWithin}");
        Put("MainPlayer", Her with { Position = target });
        OnGoTo?.Invoke();
    }

    public Task ExploreLevelAsync(Func<bool>? until = null, CancellationToken cancellationToken = default)
    {
        ExploreLevel(until);
        return Task.CompletedTask;
    }

    public void ExploreLevel(Func<bool>? until = null)
    {
        Calls.Add("ExploreLevel");
        OnExplore?.Invoke();
    }

    public Task FightNearbyAsync(int range, CancellationToken cancellationToken = default)
    {
        FightNearby(range);
        return Task.CompletedTask;
    }

    public void FightNearby(int range)
    {
        Calls.Add($"FightNearby {range}");
        OnFight?.Invoke(range);
    }

    public Task<bool> FightBossAsync(Func<Monster, bool> isBoss, string name, CancellationToken cancellationToken = default) => Task.FromResult(FightBoss(isBoss, name));

    public bool FightBoss(Func<Monster, bool> isBoss, string name)
    {
        Calls.Add($"FightBoss {name}");
        if (!ReadMonsters().Any(isBoss))
            return false;
        Put("Monsters", ReadMonsters().Where(m => !isBoss(m)).ToList());
        return true;
    }

    public Task<bool> UseObjectAsync(ObjectId objectClass, Func<bool>? until = null, CancellationToken cancellationToken = default) => Task.FromResult(UseObject(objectClass, until));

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

    public Task PickUpNearbyAsync(int range, CancellationToken cancellationToken = default)
    {
        PickUpNearby(range);
        return Task.CompletedTask;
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

    public Task<bool> TalkToAsync(MonsterId npc, int speech, CancellationToken cancellationToken = default) => Task.FromResult(TalkTo(npc, speech));

    public bool TalkTo(MonsterId npc, int speech)
    {
        Calls.Add($"TalkTo {npc} {speech}");
        OnTalk?.Invoke(npc);
        return true;
    }

    public Task<bool> WaitForAreaAsync(AreaId area, int seconds, CancellationToken cancellationToken = default) => Task.FromResult(WaitForArea(area, seconds));

    public bool WaitForArea(AreaId area, int seconds)
    {
        Calls.Add($"WaitForArea {area} {seconds}");
        return Her.Area == area;
    }

    public Task ActivateWaypointHereAsync(CancellationToken cancellationToken = default)
    {
        ActivateWaypointHere();
        return Task.CompletedTask;
    }

    public void ActivateWaypointHere() => Calls.Add("ActivateWaypointHere");

    public Task TransmuteAsync(IReadOnlyList<ItemId> inputs, ItemId output, CancellationToken cancellationToken = default)
    {
        Transmute(inputs, output);
        return Task.CompletedTask;
    }

    public void Transmute(IReadOnlyList<ItemId> inputs, ItemId output)
    {
        Calls.Add($"Transmute {string.Join(", ", inputs)} into {output}");
        if (TransmuteFails)
            return;
        SetItems(Items.Where(i => !inputs.Contains(i.Class)).ToList());
        Carry(output);
    }

    public void Proof(string moment) => Calls.Add($"Proof {moment}");

    public Task<UnitId?> WearInHandAsync(ItemId item, CancellationToken cancellationToken = default) => Task.FromResult(WearInHand(item));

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

    public Task WearOldWeaponAsync(ItemId instead, UnitId? old, CancellationToken cancellationToken = default)
    {
        WearOldWeapon(instead, old);
        return Task.CompletedTask;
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
