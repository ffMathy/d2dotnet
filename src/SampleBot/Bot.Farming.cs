using D2Dotnet.Automation.World;
using D2Dotnet;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Game;

// Stage 52 of docs/architecture.md: the farm runs (the library's Farming.GoldFarmRun and BossRun) take their steps through
// this seam until those steps move (stages 53 to 69).
internal sealed partial class Bot : ILegacyFarming
{
    Difficulty ILegacyFarming.Difficulty => Act.Difficulty;

    AreaId ILegacyFarming.Town => Town;

    MainPlayer ILegacyFarming.Player() => Player();

    MainPlayer? ILegacyFarming.ReadPlayer() => reader.ReadMainPlayer();

    int ILegacyFarming.Gold()
    {
        var inventory = reader.ReadInventory();
        return inventory.Gold + inventory.StashGold.Sum();
    }

    IReadOnlyList<Monster> ILegacyFarming.ReadMonsters() => reader.ReadMonsters();

    bool ILegacyFarming.HasBeenInAct(ActId act) => HasBeenInAct(act);

    bool ILegacyFarming.HasItem(ItemId item) => HasItem(item);

    CountessRunewordPlan? ILegacyFarming.CountessTarget(Difficulty difficulty, double minGain) => Runewords.CountessTarget(difficulty, minGain);

    async Task ILegacyFarming.TravelToAsync(AreaId area, bool fight, CancellationToken cancellationToken) => await TravelToAsync(area, fight, cancellationToken: cancellationToken);

    async Task ILegacyFarming.ExploreLevelAsync(Func<bool>? until, CancellationToken cancellationToken) => await ExploreLevelAsync(until, cancellationToken: cancellationToken);

    async Task ILegacyFarming.PickUpNearbyAsync(int range, CancellationToken cancellationToken) => await PickUpNearbyAsync(range, cancellationToken: cancellationToken);

    Task<bool> ILegacyFarming.FightBossAsync(Func<Monster, bool> isBoss, string name, CancellationToken cancellationToken) => Bosses.FightAsync(isBoss, name, cancellationToken: cancellationToken);

    async Task ILegacyFarming.VisitTownAsync(CancellationToken cancellationToken) => await VisitTownAsync(D2Dotnet.Automation.Activities.TownVisitProfile.Full, NewUi(), cancellationToken: cancellationToken);

    Task ILegacyFarming.NewGameAsync(CancellationToken cancellationToken) => Session.NewGameAsync(cancellationToken: cancellationToken);

    void ILegacyFarming.FarmingMode(bool on)
    {
        NoPotions = on;
        ObjectReach = on ? 30 : 12;
        PickupReach = on ? 25 : 15;
    }
}
