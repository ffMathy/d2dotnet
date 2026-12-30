using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Quests;

// What the rewards' tests ask of the quests' bot besides (the main file is at its length).
internal sealed partial class FakeQuestBot
{
    /// <summary>The clicks that put their own weapon back do nothing.</summary>
    public bool WeaponClicksFail { get; set; }

    /// <summary>What comes once a quest's weapon is in their hand.</summary>
    public Action? OnWield { get; set; }

    /// <summary>The item Charsi's imbue is for; null: any plain one.</summary>
    public Automation.Items.IImbueBases? ImbueBases { get; set; }

    /// <summary>The commands' bus: the room made for a reward; null: none is.</summary>
    public Wolverine.IMessageBus? Bus { get; set; }

    /// <summary>Whether the room made before a reward falls is among the calls.</summary>
    public bool RecordsMakeRoom { get; set; }

    /// <summary>The room made in the bag, sent as <see cref="Automation.Items.MakeRoom"/>: recorded when asked to.</summary>
    public Task MakeRoomForAsync(int width, int height, bool dropKept, bool keepPotions, CancellationToken cancellationToken)
    {
        if (RecordsMakeRoom)
            Calls.Add($"MakeRoom {width}x{height}");
        return Task.CompletedTask;
    }

    /// <summary>What a town visit does to the bag.</summary>
    public Action? OnVisit { get; set; }

    /// <summary>A town visit, sent as <see cref="Automation.Town.VisitTown"/>.</summary>
    public Task VisitAsync(Automation.Town.TownVisitProfile profile, CancellationToken cancellationToken)
    {
        Calls.Add($"Visit {profile.Name}");
        OnVisit?.Invoke();
        return Task.CompletedTask;
    }

    /// <summary>What parking in the stash does to the bag; null: nothing may go.</summary>
    public Action? OnPark { get; set; }

    /// <summary>Room made by parking, sent as <see cref="Automation.Town.ParkInStash"/>.</summary>
    public Task<bool> ParkForAsync(IReadOnlyList<Item> incoming, IReadOnlySet<UnitId> keep, CancellationToken cancellationToken)
    {
        Calls.Add($"Park for {string.Join(", ", incoming.Select(i => $"{i.Info!.InventoryWidth}x{i.Info.InventoryHeight}"))}{(keep.Count > 0 ? $", {keep.Count} kept" : "")}");
        OnPark?.Invoke();
        return Task.FromResult(OnPark is not null);
    }

    /// <summary>Fills every cell of the bag with small finds.</summary>
    public void FillBag() => SetItems([.. Items, .. Enumerable.Range(0, 40).Select(n => new Item
    {
        Id = new UnitId(_nextItem++), Class = ItemId.SmallCharm, Location = ItemLocation.Inventory, Position = new Point(n % 10, n / 10),
    })]);

    /// <summary>Empties the bag.</summary>
    public void EmptyBag() => SetItems([.. Items.Where(i => i.Location != ItemLocation.Inventory)]);

    private UnitId? Wielded(UnitId? old)
    {
        OnWield?.Invoke();
        return old;
    }

    Task<bool> Automation.Interaction.IObjectUse.StrikeObjectAsync(ObjectId objectClass, Func<bool> done, int maxStrikes, CancellationToken cancellationToken)
    {
        Calls.Add($"StrikeObject {objectClass}");
        for (var strike = 0; strike < maxStrikes && !done(); strike++)
            OnUse?.Invoke(objectClass);
        return Task.FromResult(done());
    }
}
