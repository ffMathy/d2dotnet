using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Migration;

// A migration seam (docs/architecture.md, section 12.1): the town's services (Town.ShopService, RestockService,
// ProfileRestockPlan, StashService, GoldService, RepairService, IdentifyService, HoradricCube and CubeUpgrades) moved at
// stage 38, before what they still call of the bot: the player read and the town (Bot.Player, Bot.Town), gold farming's
// no-potions switch (Bot.NoPotions, stage 63's GoldFarmRun), what she carries (HasItem, KeysCarried, TownPortals), the
// dialog's and the panels' close (CloseDialog, ClosePanels, the town chores' close that stows the cursor's item first),
// the cursor (ClearCursor), the general object click (UseObject), the room made in the inventory and the pickups
// (MakeRoomFor, PickUpNearby, IgnoreItem: the loot, stage 39), the durability read, whether the mercenary is dead (the
// routine's TownVisitState and the field, stage 39's MercenaryService), the sale of loot to the smith (the sale, stage 39)
// and the diagnostics (Failure, Proof). The SampleBot's Bot implements it; it goes when the last of these moves.

/// <summary>What the town's services still borrow from the SampleBot's bot.</summary>
public interface ILegacyTownServices
{
    /// <summary>The player read anew (a safe point: the heartbeat's guards run).</summary>
    MainPlayer Player();

    /// <summary>The town of the act she is in.</summary>
    AreaId Town { get; }

    /// <summary>True while gold farming: no potions bought but the cheapest for the belt.</summary>
    bool NoPotions { get; }

    /// <summary>True when she carries an item of <paramref name="item"/> (inventory or belt).</summary>
    bool HasItem(ItemId item);

    /// <summary>The keys she carries.</summary>
    int KeysCarried();

    /// <summary>The town portals she carries (the tome's charges and loose scrolls).</summary>
    int TownPortals();

    /// <summary>Closes an NPC's dialog or shop.</summary>
    /// <remarks>(Stage 63: asynchronous, as the library's member the bot forwards to is.)</remarks>
    Task CloseDialogAsync(CancellationToken cancellationToken = default);

    /// <summary>Closes the open panels (Escape, up to three times).</summary>
    void ClosePanels();

    /// <summary>
    /// The town chores' close: the item on the cursor put in the inventory first (else dropped), then the panels closed,
    /// clicking through <paramref name="ui"/>.
    /// </summary>
    Task StowCursorAndClosePanelsAsync(GameUi ui, CancellationToken cancellationToken = default);

    /// <summary>Puts back an item held on the cursor.</summary>
    Task ClearCursorAsync(CancellationToken cancellationToken = default);

    /// <summary>Uses the nearest object of <paramref name="objectClass"/> (walks to it, clicks it) until <paramref name="until"/>.</summary>
    /// <remarks>(Stage 63: asynchronous, as the library's member the bot forwards to is.)</remarks>
    Task<bool> UseObjectAsync(ObjectId objectClass, Func<bool> until, CancellationToken cancellationToken = default);

    /// <summary>Room for an item of the size in the inventory: something dropped or stashed for it.</summary>
    Task MakeRoomForAsync(int width, int height, bool dropKept, CancellationToken cancellationToken = default);

    /// <summary>Picks up what lies within <paramref name="range"/> worth having.</summary>
    /// <remarks>(Stage 63: asynchronous, as the library's member the bot forwards to is.)</remarks>
    Task PickUpNearbyAsync(int range, CancellationToken cancellationToken = default);

    /// <summary>An item on the ground not picked up again.</summary>
    void IgnoreItem(UnitId id);

    /// <summary>The worn items' lowest durability, as a share of their maximum (1 when nothing wears out).</summary>
    double LowestDurability();

    /// <summary>Whether her mercenary is dead, for the rows of a hireling's menu.</summary>
    bool MercenaryDead();

    /// <summary>The carried loot the rules sell sold in the open shop (nothing the mercenary would wear better); the gold it brought.</summary>
    Task<int> SellLootToSmithAsync(GameUi ui, CancellationToken cancellationToken = default);

    /// <summary>Logs a failure with a screenshot of it.</summary>
    void Failure(string message);

    /// <summary>A screenshot of a moment worth proving (the trail's).</summary>
    void Proof(string moment);
}
