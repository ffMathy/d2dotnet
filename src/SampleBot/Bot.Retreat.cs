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
        _portalArea = null;
        ClosePanels();
        GameSession.NewGame(this);
        HealInTown();
    }

    private (AreaId Area, DateTime At)? _lastRetreat;
    private readonly Dictionary<AreaId, DateTime> _avoided = [];

    /// <summary>True while an area is avoided (the character had to leave it twice in a row).</summary>
    public bool IsAvoided(AreaId area) => _avoided.TryGetValue(area, out var until) && DateTime.UtcNow < until;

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
        new TownChores(this, new GameUi(this), Items).SellingVisit();
        if (!TakePortalBack(area))
            throw new NeedTown($"{why}: sold, but the portal back to {area} did not take her.");
        Log($"Back in {area} after selling: picking up on.");
        return true;
    }
    private DateTime _lastFleeToTown = DateTime.MinValue;

    private DateTime _nextBrokenCheck = DateTime.MinValue;
    private readonly HashSet<UnitId> _brokenSentToTown = [];

    // Something she wears broke (it does nothing until repaired): to town for the smith, at most every two minutes.
    private void GoRepairWhenBroken(MainPlayer player)
    {
        if (DateTime.UtcNow < _nextBrokenCheck || _retreating || Healers.ContainsKey(player.Area) || TownPortals() == 0)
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

    private void FleeWithoutPotions(MainPlayer player)
    {
        if (_retreating || Healers.ContainsKey(player.Area))
            return;
        var life = player.LifePercent ?? 100;
        var mana = player.ManaPercent ?? 100;
        if (life < LeaveBelow && Enemies(player.Position, 15).Any())
            throw new LowLife($"Life is at {life}% (no potions while gold farming).");
        if (life < 50 || mana < 10)
        {
            if (TownPortals() == 0)
                throw new LowLife($"Life {life}%, mana {mana}%, no potions while gold farming and no town portal.");
            throw new NeedTown($"Life {life}%, mana {mana}%: no potions while gold farming, to town to heal.");
        }
    }

    /// <summary>True after fleeing a hit-and-run fight: the next town visit only heals and refills, then back.</summary>
    public bool QuickReturn { get; set; }

    public void Retreat(string reason)
    {
        // A second retreat from the same area within three minutes: what is there is too much for now; the area is
        // avoided for a while, and its portal not taken back.
        var leaving = Player().Area;
        var twice = _lastRetreat is { } last && last.Area == leaving && DateTime.UtcNow - last.At < TimeSpan.FromMinutes(3);
        _lastRetreat = (leaving, DateTime.UtcNow);
        // (Not an act boss's level: going back and forth through a portal there is the way to wear the boss down.)
        if (twice && !Healers.ContainsKey(leaving) && !HitAndRun.Contains(leaving))
        {
            _avoided[leaving] = DateTime.UtcNow.AddMinutes(10);
            Log($"{leaving}: retreating from it twice in a row; avoiding it for ten minutes.");
        }

        _retreating = true;
        // Out of a hit-and-run fight to heal: a quick town visit, and straight back (a whole round of chores took 40 s).
        QuickReturn = HitAndRun.Contains(leaving);
        try
        {
            Log($"{reason} Leaving for town.");
            if (Player().Area != Town && TownPortalHome(reason.TrimEnd('.')))
            {
                Log("Back in town through a town portal.");
            }
            else
            {
                // No way home on foot (Tal Rasha's tomb, the Arcane Sanctuary): out of the game instead.
                if (Act.FindRoute(Player().Area, Town) is null)
                    throw new LowLife($"{reason} No town portal, and no way to town on foot from {Player().Area}.");
                Log($"{reason} Running back to town.");
                TravelTo(Town, fight: false);
            }
        }
        finally
        {
            _retreating = false;
        }

        HealInTown();
    }
}
