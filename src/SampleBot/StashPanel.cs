using D2Dotnet;
using D2Dotnet.Game;
using D2Dotnet.Automation.World;

// Stage 21 of docs/architecture.md: the panel's geometry, tabs and stacked slots moved to the library's
// D2Dotnet.Automation.Steps.Panels.StashPanel (Bot.StashUi), the slots to StashLayout (read once from the install by
// Program.cs and given to the bot). What goes in the stash and what comes out stays here; the members that moved stay as
// one-line forwarders until stage 69. Stage 38: what goes in and out moved too, to the library's Town.StashService
// (Bot.Stash; the stashed treasures to sell are its ToSell); the members below forward to it until stage 69.
/// <summary>
/// The stash (bankexpansionlayouthd.json, a left panel: the tabs from (82, 146), each 195 by 72, the personal one first;
/// the personal tab's 10 by 10 grid from (89, 219), cells of 98). Unique and set items are never sold or dropped: one
/// that is no use now waits in the personal tab, and each town visit looks there for one that has become of use (she or
/// the mercenary would wear it).
/// </summary>
internal static class StashPanel
{
    /// <summary>The stash's tabs, left to right (bankexpansionlayouthd.json's BankTabs).</summary>
    public const int PersonalTab = D2Dotnet.Automation.Steps.Panels.StashPanel.PersonalTab,
        SharedTab = D2Dotnet.Automation.Steps.Panels.StashPanel.SharedTab,
        GemsTab = D2Dotnet.Automation.Steps.Panels.StashPanel.GemsTab,
        MaterialsTab = D2Dotnet.Automation.Steps.Panels.StashPanel.MaterialsTab,
        RunesTab = D2Dotnet.Automation.Steps.Panels.StashPanel.RunesTab;

    /// <summary>The centre of the item's slot in the gems, materials or runes tab, if it has one.</summary>
    public static (int X, int Y)? SlotCentre(Bot bot, Item item) => bot.StashUi.SlotCentre(item);

    /// <summary>The tab the item stacks in (gems and runes), if any.</summary>
    public static int? StackTab(Item item) => D2Dotnet.Automation.Steps.Panels.StashPanel.StackTab(item);

    /// <summary>Clicks a stash tab (the stash open).</summary>
    public static Task ShowTabAsync(Bot bot, int tab, CancellationToken cancellationToken = default) => bot.StashUi.ShowTabAsync(tab, cancellationToken: cancellationToken);

    /// <summary>
    /// The stashed unique and set items that are now of use (she or the mercenary would wear them; the best one for
    /// each slot), taken into the inventory for <see cref="TownChores.WearUpgradesAsync"/> and the mercenary's gear.
    /// </summary>
    public static Task TakeUpgradesAsync(Bot bot, CancellationToken cancellationToken = default) => bot.Stash.TakeUpgradesAsync(cancellationToken: cancellationToken);

    /// <summary>Takes the stashed items into the inventory (runes for a runeword, gear to wear); true when all came.</summary>
    public static Task<bool> TakeAsync(Bot bot, IReadOnlyList<Item> wanted, string why, CancellationToken cancellationToken = default) => bot.Stash.TakeAsync(wanted, why, cancellationToken: cancellationToken);

    /// <summary>
    /// The carried unique and set items of no use now (not worn by her or the mercenary, not a charm, which works
    /// carried) put in the stash instead of being sold or dropped.
    /// </summary>
    public static Task StoreTreasuresAsync(Bot bot, CancellationToken cancellationToken = default) => bot.Stash.StoreTreasuresAsync(cancellationToken: cancellationToken);

    // The stash opened on its personal tab, the inventory beside it.
    internal static Task<bool> OpenAsync(Bot bot, CancellationToken cancellationToken = default) => bot.Stash.OpenAsync(cancellationToken: cancellationToken);

    /// <summary>The top-left cell of the first free place in the personal tab for an item of the size, or null.</summary>
    public static (int X, int Y)? FreePlace(IReadOnlyList<Item> stashed, int width, int height) =>
        D2Dotnet.Automation.Town.StashService.FreePlace(stashed, width, height);
}
