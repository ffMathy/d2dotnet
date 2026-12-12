using D2Dotnet;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Game;

// Stage 30 of docs/architecture.md: the walk is the library's. WalkTo and WalkToCore are its Walker (Bot.Walk.cs's
// WalkTo forwards), the walk's state a WalkSession made per call (was _walkTarget, _walkPath and _walkingToName), the
// chores at each step its interjections (OncomingThreat, Loot, ShrineAndChest, BeltRefill), run in the same order by an
// InterjectionRunner that never starts one while it runs (was _usingObject); the hit noted on the way is the walker's
// (was _hitWhileWalking). What the walk still borrows from the bot is the seam ILegacyWalk, implemented below. (Stage 31:
// the doors and the way out of a stall are the DoorService's and the StuckChain's, Bot.Navigation.cs.)
internal sealed partial class Bot : ILegacyWalk
{
    private Walker? _walker;

    /// <summary>The walk along the level's paths, with its chores at each step.</summary>
    public Walker Walker => _walker ??= new Walker(PlayerRead, MonsterQueries, PanelCloser, this, reader, Clock, BotDiagnostics.Reporter, TeleportPaths, Teleporting, Walking,
        new InterjectionRunner([
            new OncomingThreatInterjection(PlayerRead, MonsterQueries, this, Clock, new BotLogger<OncomingThreatInterjection>()),
            new BuffInterjection(Buffs, Summons, PlayerRead, Clock, new BotLogger<BuffInterjection>()),
            new LootInterjection(this, BotDiagnostics.Reporter, Clock, new BotLogger<LootInterjection>()),
            new ShrineAndChestInterjection(this, BotDiagnostics.Reporter, Clock, new BotLogger<ShrineAndChestInterjection>()),
            new BeltRefillInterjection(this, BotDiagnostics.Reporter, Clock, new BotLogger<BeltRefillInterjection>()),
        ]),
        Doors, StuckHandlers(), new BotLogger<Walker>(), Blinks);

    // ---- ILegacyWalk ----

    string ILegacyWalk.Describe(Point at) => Describe(at);

    async Task ILegacyWalk.ClearCursorAsync(CancellationToken cancellationToken) => await ClearCursorAsync(cancellationToken: cancellationToken);

    // (Stage 31: the spots passed while exploring are the LevelExplorer's.)
    void ILegacyWalk.NotePassing()
    {
        if (Explorer.Exploring)
            Explorer.NotePassing(Player().Position);
    }

    bool ILegacyWalk.TeleportTravel(MainPlayer me) => TeleportTravel(me);

    bool ILegacyWalk.Travelling => Traveler.Travelling;

    int ILegacyWalk.OncomingRange => OncomingRange;

    int ILegacyWalk.FightRange => FightRange;

    IReadOnlyList<Monster> ILegacyWalk.Oncoming(Point me, Point target, IReadOnlyList<Point>? path) => Oncoming(me, target, path);

    bool ILegacyWalk.IsImmune(MainPlayer player, Monster monster) => IsImmune(player, monster);

    bool ILegacyWalk.GivenUp(UnitId id) => GivenUp(id);

    bool ILegacyWalk.Hopeless(MainPlayer player, Monster monster) => Hopeless(player, monster);

    bool ILegacyWalk.GivesExperience(MainPlayer player, Monster monster) => GivesExperience(player, monster);

    Task ILegacyWalk.FightNearbyAsync(int range, Func<Monster, bool>? worth, CancellationToken cancellationToken) =>
        Clearer.FightNearbyAsync(range, worth, cancellationToken);

    bool ILegacyWalk.MonsterToFight() => MonsterToFight();

    Task<bool> ILegacyWalk.MeteorAtAsync(MainPlayer player, Point at, CancellationToken cancellationToken) =>
        PackOpener.OpenOnPackAsync(player, at, cancellationToken);

    // (Stage 63: the pick-up and the chests and shrines on the way awaited by the walk's interjections.)
    Task ILegacyWalk.PickUpNearbyAsync(CancellationToken cancellationToken) => Loot.PickUpNearbyAsync(cancellationToken: cancellationToken);

    Task ILegacyWalk.UseNearbyObjectsAsync(bool shrinesOnly, CancellationToken cancellationToken) => Shrines.UseNearbyObjectsAsync(shrinesOnly, cancellationToken);

    async Task ILegacyWalk.RefillBeltWhenQuietAsync(CancellationToken cancellationToken) => await BeltRefiller.RefillBeltWhenQuietAsync(cancellationToken: cancellationToken);

    void ILegacyWalk.Screenshot(string why) => Screenshot(why);
}
