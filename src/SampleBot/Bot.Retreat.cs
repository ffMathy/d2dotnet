using D2Dotnet.Automation.World;
using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using D2Dotnet.Screen;

internal sealed partial class Bot
{
    /// <summary>
    /// Leaves the danger by leaving the game: Save and Exit (the single player menu stops the game at once), and a new
    /// game, where the character starts again in town with the monsters back; quicker and safer than a portal, and the
    /// next try is more experience.
    /// </summary>
    public async Task ExitAndRetryAsync(string reason, CancellationToken cancellationToken = default)
    {
        Log($"{reason} Leaving the game to try again.");
        Proof("leaving the game");
        // (The portal of this game is forgotten by the new game itself: the PortalTracker, a lifecycle handler.)
        ClosePanels();
        await Session.NewGameAsync(cancellationToken: cancellationToken);
        await HealInTownAsync(cancellationToken: cancellationToken);
    }

    /// <summary>True while an area is avoided (the character had to leave it twice in a row): the Retreat's (stage 26).</summary>
    public bool IsAvoided(AreaId area) => Retreater.IsAvoided(area);

    // (Stage 33 of docs/architecture.md: SellingTrip and GoRepairWhenBroken, with _nextBrokenCheck and _brokenSentToTown,
    // moved verbatim to the library's Town.TownTripCheck; its one caller, IsWanted, is the LootCollector's, so SellingTrip's
    // forwarder went; GoRepairWhenBroken forwards until stage 69.)

    // Something she wears broke (it does nothing until repaired): to town for the smith, at most every two minutes.
    private void GoRepairWhenBroken(MainPlayer player) => TownTrips.RepairWhenBroken(player);

    // No more gold than when the smith last did not repair: a trip for repairs would fail the same way. Nor while gold
    // farming once he has not: the round ends in town, where repairs are tried with what it brought in (run2524: 5 gold
    // more, 1,814 against 2,030, and out of the Pit for it at once).
    private bool RepairsAffordable() =>
        reader.ReadInventory() is var purse && purse.Gold + purse.StashGold.Sum() > TownTasks.Repair.FailedWithGold
        && !(GoldFarmQuest.Farming && TownTasks.Repair.FailedWithGold >= 0);

    /// <summary>True after fleeing a hit-and-run fight: the next town visit only heals and refills, then back (the Retreat's).</summary>
    public bool QuickReturn
    {
        get => Retreater.QuickReturn;
        set => Retreater.QuickReturn = value;
    }

    /// <summary>
    /// To town for <paramref name="reason"/>, by portal or on foot, and healed; a second retreat from the same area within
    /// three minutes avoids it for ten (stage 26: the library's <see cref="D2Dotnet.Automation.Survival.Retreat"/>).
    /// </summary>
    public Task RetreatAsync(string reason, CancellationToken cancellationToken = default) => Retreater.ToTownAsync(reason, cancellationToken: cancellationToken);
}
