using System.Collections.Immutable;
using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;

/// <summary>
/// What the bot does with items in town: stashes its gold, identifies with the Tome of Identify, wears upgrades, and
/// sells what it does not need (while total gold is below <see cref="D2Dotnet.Automation.Items.SellPolicy.SellingBelowGold"/>, or when the
/// inventory is nearly full). Every step is checked through memory.
/// </summary>
/// <remarks>
/// Positions from the HD layouts (reference pixels from the panel's corner): the inventory (playerinventory*layouthd,
/// a right panel) has a 10 by 4 grid from (93, 897) with 98-pixel cells, the gold button at (429, 1347), and slots
/// head (482, 185, 196x196), neck (718, 353, 98x98), torso (482, 428, 196x294), weapon (108, 232, 196x392), shield
/// (860, 232, 196x392), rings (344, 770) and (718, 770) (98x98), belt (483, 769, 196x98), feet (859, 672, 196x196),
/// gloves (107, 672, 196x196). A shop's goods (vendorpanellayouthd, a left panel) are from (91, 233).
/// </remarks>
// Stage 69 (step 18) of docs/architecture.md: the town tasks are the library's (Activities.TownTasks), which reach what is left
// here through the temporary ITownChores until step 19 moves it too. The members that only forwarded to a service (the gold,
// the identify, the repair, the shops looked over, the base hunt, the mercenary, the grid's questions) are gone, with Shop
// and StashPanel; their callers call the service.
internal sealed class TownChores(Bot bot, GameUi ui) : D2Dotnet.Automation.Activities.ITownChores
{
    // (Stage 69, step 14: the grid's GridX, GridY and Cell, and the shop's ShopDropPoint, went with StowCursorItemAsync and
    // SellInOpenShopAsync to the library's CursorStower and LootSale, their only users; Columns and Rows were used by none.)

    // Potions kept in the inventory besides the belt; more are sold.
    private const int PotionReserve = 11;

    // (Stage 69, step 15: SlotRects, the worn slots on the inventory panel, moved verbatim with QuestEquipment's clicks to the
    // library's Items.QuestWeapons, which reads them too.)

    // Stage 37 of docs/architecture.md: the visit is the library's Activities.TownRoutine, its steps the town tasks of
    // Activities.TownTasks, in exactly the old Run's order (TownVisitProfile.Full and Quick). The old body's pieces that
    // were no method of their own are below (PickUpCorpseInTown, LogCarried, AnnounceQuickVisit, HasLeftoversToIdentify,
    // BeltRunsShort, EndVisit), moved verbatim.

    /// <summary>The quick visit announced in the log (back from a hit-and-run fight, healed already).</summary>
    public void AnnounceQuickVisit() =>
        Bot.Log("A quick town visit: the belt refilled, then back to the fight.");

    /// <summary>True when her corpse lies in town (a run stopped while she was dead: the next one played on naked).</summary>
    public bool CorpseInTown() => bot.Reader.ReadPlayers().Any(p => p.IsCorpse);

    /// <summary>Her corpse lying in town picked up.</summary>
    public async Task PickUpCorpseInTownAsync(CancellationToken cancellationToken = default)
    {
        // Her corpse lying in town (a run stopped while she was dead: the next one played on naked) picked up first.
        Bot.Log("Her corpse lies in town: picking it up.");
        await bot.PickUpCorpseAsync(cancellationToken: cancellationToken);
    }

    /// <summary>The end of a visit, whatever happened in it (the old Run's finally): the dialog, the panels, the cursor.</summary>
    public async Task EndVisitAsync(CancellationToken cancellationToken = default)
    {
        await bot.CloseDialogAsync(cancellationToken: cancellationToken);
        await ClosePanelsAsync(cancellationToken: cancellationToken);
        await bot.ClearCursorAsync(cancellationToken: cancellationToken);
    }

    // ---- The inventory ----

    // Stage 69 (step 14) of docs/architecture.md: ClosePanelsAsync (the cursor's item stowed first, then the panels
    // closed) and StowCursorItemAsync moved verbatim to the library's Items.CursorStower (Bot.CursorStower), which the town
    // services and the mercenary take; these forward to it, clicking through this visit's panels.
    private Task ClosePanelsAsync(CancellationToken cancellationToken) => bot.CursorStower.StowCursorAndClosePanelsAsync(ui, cancellationToken: cancellationToken);

    // ---- Buying gear ----

    // ---- Wearing ----

    // ---- The bow's arrows and the weapon swap (stage 47 of docs/architecture.md) ----

    // ---- Selling ----
}

// Stage 69 (step 4) of docs/architecture.md: the static InventoryPanel that stood here is gone. Its geometry, Open and
// Close were the library's Steps.Panels.InventoryPanel (Bot.InventoryUi) since stage 21, FreePlace its static, Drink the
// PotionDrinker's (Bot.Drinker) since stage 25; RefillBeltAsync moved verbatim to the library's Survival.BeltRefiller
// (Bot.BeltRefiller).
