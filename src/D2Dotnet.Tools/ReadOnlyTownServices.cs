using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Game;

namespace D2Dotnet.Tools;

/// <summary>
/// The town services' seam (D2Dotnet.Automation.Migration, which the SampleBot's <c>Bot</c> implements) for a read-only
/// probe: what it reads (the player, the town, what she carries) answered from the game's memory, and every action
/// refused, as <c>NoInput</c> refuses every send. The library's <c>RunewordPlanner</c> takes the seam for the player it
/// weighs runewords for; the tool, which cannot use the SampleBot, gives it this (stage 66 of docs/architecture.md). It
/// goes with the seam.
/// </summary>
internal sealed class ReadOnlyTownServices(LiveGame game) : ILegacyTownServices
{
    public MainPlayer Player() => game.Player();

    public AreaId Town => game.Act.Levels.First(l => l.Id.IsTown()).Id;

    public bool NoPotions => false;

    public bool HasItem(ItemId item) =>
        game.Reader.ReadInventory().Items.Any(i => i.Class == item && i.Location is ItemLocation.Inventory or ItemLocation.Belt);

    public int KeysCarried() => throw ReadOnly(nameof(KeysCarried));

    public int TownPortals() => throw ReadOnly(nameof(TownPortals));

    public Task CloseDialogAsync(CancellationToken cancellationToken = default) => throw ReadOnly(nameof(CloseDialogAsync));

    public void ClosePanels() => throw ReadOnly(nameof(ClosePanels));

    public Task StowCursorAndClosePanelsAsync(GameUi ui, CancellationToken cancellationToken = default) =>
        throw ReadOnly(nameof(StowCursorAndClosePanelsAsync));

    public Task ClearCursorAsync(CancellationToken cancellationToken = default) => throw ReadOnly(nameof(ClearCursorAsync));

    public Task<bool> UseObjectAsync(ObjectId objectClass, Func<bool> until, CancellationToken cancellationToken = default) =>
        throw ReadOnly(nameof(UseObjectAsync));

    public Task MakeRoomForAsync(int width, int height, bool dropKept, CancellationToken cancellationToken = default) =>
        throw ReadOnly(nameof(MakeRoomForAsync));

    public Task PickUpNearbyAsync(int range, CancellationToken cancellationToken = default) => throw ReadOnly(nameof(PickUpNearbyAsync));

    public void IgnoreItem(UnitId id)
    {
        // Nothing is picked up by a probe: nothing to ignore.
    }

    public double LowestDurability() => throw ReadOnly(nameof(LowestDurability));

    public bool MercenaryDead() => throw ReadOnly(nameof(MercenaryDead));

    public Task<int> SellLootToSmithAsync(GameUi ui, CancellationToken cancellationToken = default) => throw ReadOnly(nameof(SellLootToSmithAsync));

    public void Failure(string message)
    {
        // A probe takes no pictures and keeps no failure log.
    }

    public void Proof(string moment)
    {
        // A probe takes no pictures.
    }

    private static NotSupportedException ReadOnly(string member) =>
        new($"A read-only probe does not act on the game ({member}).");
}
