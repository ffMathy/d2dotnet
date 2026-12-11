using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Data;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Automation.Tests.Quests;

// (Stage 54: out of QuestShapesTests, for the act quests' tests too.)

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

    public Point? PresetPosition(ObjectId objectClass, AreaId? area = null) => Presets.TryGetValue(objectClass, out var at) ? at : null;

    public Point? PresetMonster(MonsterId monster) => MonsterPresets.TryGetValue(monster, out var at) ? at : null;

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

    public void Proof(string moment) => Calls.Add($"Proof {moment}");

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
}
