using D2Dotnet;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Game;

// Stage 30 of docs/architecture.md: the walk is the library's. WalkTo and WalkToCore are its Walker (Bot.Walk.cs's
// WalkTo forwards), the walk's state a WalkSession made per call (was _walkTarget, _walkPath and _walkingToName), the
// chores at each step its interjections (OncomingThreat, Loot, ShrineAndChest, BeltRefill), run in the same order by an
// InterjectionRunner that never starts one while it runs (was _usingObject); the hit noted on the way is the walker's
// (was _hitWhileWalking). What the walk still borrows from the bot is the seam ILegacyWalk, implemented below.
internal sealed partial class Bot : ILegacyWalk
{
    private Walker? _walker;

    /// <summary>The walk along the level's paths, with its chores at each step.</summary>
    public Walker Walker => _walker ??= new Walker(this, this, reader, Clock, BotDiagnostics.Reporter, TeleportPaths, Teleporting, Walking,
        new InterjectionRunner([
            new OncomingThreatInterjection(this, this, Clock, new BotLogger<OncomingThreatInterjection>()),
            new LootInterjection(this, BotDiagnostics.Reporter, Clock, new BotLogger<LootInterjection>()),
            new ShrineAndChestInterjection(this, BotDiagnostics.Reporter, Clock, new BotLogger<ShrineAndChestInterjection>()),
            new BeltRefillInterjection(this, BotDiagnostics.Reporter, Clock, new BotLogger<BeltRefillInterjection>()),
        ]),
        new BotLogger<Walker>());

    // ---- ILegacyWalk ----

    string ILegacyWalk.Describe(Point at) => Describe(at);

    void ILegacyWalk.ClearCursor() => ClearCursor();

    void ILegacyWalk.NotePassing()
    {
        if (_passed is { Count: < 20000 })
            _passed.Add(Player().Position);
    }

    bool ILegacyWalk.TeleportTravel(MainPlayer me) => TeleportTravel(me);

    bool ILegacyWalk.Travelling => _travelling;

    int ILegacyWalk.OncomingRange => OncomingRange;

    int ILegacyWalk.FightRange => FightRange;

    IReadOnlyList<Monster> ILegacyWalk.Oncoming(Point me, Point target, IReadOnlyList<Point>? path) => Oncoming(me, target, path);

    bool ILegacyWalk.IsImmune(MainPlayer player, Monster monster) => IsImmune(player, monster);

    bool ILegacyWalk.GivenUp(UnitId id) => GivenUp(id);

    bool ILegacyWalk.Hopeless(MainPlayer player, Monster monster) => Hopeless(player, monster);

    bool ILegacyWalk.GivesExperience(MainPlayer player, Monster monster) => GivesExperience(player, monster);

    void ILegacyWalk.FightNearby(int range, Func<Monster, bool>? worth) => FightNearby(range, worth);

    bool ILegacyWalk.MonsterToFight() => MonsterToFight();

    bool ILegacyWalk.MeteorAt(MainPlayer player, Point at) => Combat.MeteorAt(this, player, at);

    void ILegacyWalk.PickUpNearby() => PickUpNearby();

    void ILegacyWalk.UseNearbyObjects(bool shrinesOnly) => UseNearbyObjects(shrinesOnly);

    void ILegacyWalk.RefillBeltWhenQuiet() => RefillBeltWhenQuiet();

    bool ILegacyWalk.IsStuckDoor(AreaId area, Point at) => _stuckDoors.Contains((area, at));

    void ILegacyWalk.OpenDoorInWay(IReadOnlyList<Point> path) => OpenDoorInWay(path);

    bool ILegacyWalk.OpeningDoor => _openingDoor;

    void ILegacyWalk.OpenBlockingDoor(GameObject door)
    {
        // (Moved from WalkToCore: the door's re-entrancy flag stays the bot's until the DoorService of stage 31.)
        _openingDoor = true;
        try
        {
            UseObject(door.Class, until: () => !reader.ReadObjects().Any(o => o.Id == door.Id && o.IsSelectable), only: door.Id);
        }
        finally
        {
            _openingDoor = false;
        }
    }

    void ILegacyWalk.Screenshot(string why) => Screenshot(why);
}
