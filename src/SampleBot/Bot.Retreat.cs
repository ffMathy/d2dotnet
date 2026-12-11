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
    public void ExitAndRetry(string reason)
    {
        Log($"{reason} Leaving the game to try again.");
        Proof("leaving the game");
        // (The portal of this game is forgotten by the new game itself: the PortalTracker, a lifecycle handler.)
        ClosePanels();
        Session.NewGame();
        HealInTown();
    }

    /// <summary>True while an area is avoided (the character had to leave it twice in a row): the Retreat's (stage 26).</summary>
    public bool IsAvoided(AreaId area) => Retreater.IsAvoided(area);

    /// <summary>
    /// By town portal to town, the loot sold (see <see cref="TownChores.SellingVisit"/>), and back through the same
    /// portal. True when she is back where she was; false when she did not get to town (nothing changed). Stuck in town
    /// (the portal back failed): a town errand, so the quest goes on from town.
    /// </summary>
    private bool SellingTrip(string why)
    {
        var area = Player().Area;
        Log($"{why}: to town to sell, and back by the portal.");
        if (area == Town || !TownPortalHome($"{why}: to sell"))
            return false;
        new TownChores(this, NewUi(), Items).SellingVisit();
        if (!TakePortalBack(area))
            throw new NeedTown($"{why}: sold, but the portal back to {area} did not take her.");
        Log($"Back in {area} after selling: picking up on.");
        return true;
    }

    private DateTime _nextBrokenCheck = DateTime.MinValue;
    private readonly HashSet<UnitId> _brokenSentToTown = [];

    // Something she wears broke (it does nothing until repaired): to town for the smith, at most every two minutes.
    private void GoRepairWhenBroken(MainPlayer player)
    {
        if (DateTime.UtcNow < _nextBrokenCheck || Retreating || player.Area.IsTown() || TownPortals() == 0)
            return;
        _nextBrokenCheck = DateTime.UtcNow.AddSeconds(10);
        if (reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Equipped && i.IsBroken) is not { } broken
            || !RepairsAffordable())
            return;
        // (Once per item: a smith that would not repair it, then a trip for it every two minutes, out of Baal's waves
        // five times; the town visit wears another instead, or she goes on without it.)
        if (!_brokenSentToTown.Add(broken.Id))
            return;
        _nextBrokenCheck = DateTime.UtcNow.AddMinutes(2);
        throw new NeedTown($"Her {broken.Class} is broken: to town to repair it.");
    }

    // No more gold than when the smith last did not repair: a trip for repairs would fail the same way. Nor while gold
    // farming once he has not: the round ends in town, where repairs are tried with what it brought in (run2524: 5 gold
    // more, 1,814 against 2,030, and out of the Pit for it at once).
    private bool RepairsAffordable() =>
        reader.ReadInventory() is var purse && purse.Gold + purse.StashGold.Sum() > TownChores.RepairFailedWithGold
        && !(GoldFarmQuest.Farming && TownChores.RepairFailedWithGold >= 0);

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
    public void Retreat(string reason) => Retreater.ToTown(reason);
}
