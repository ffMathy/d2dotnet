using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Navigation;

// Stage 31 of the architecture's migration: the SampleBot's Bot.ExploreLevel and RoomCentre (Bot.Walk.cs), with the spots the character
// stood on their way (_passed, noted by the walk at each step, through ILegacyWalk.NotePassing until stage 69), moved verbatim with their
// comments. What changed: the times come from the clock's TimeProvider (the system's in the bot, so the same); the act's
// map, the mercenary's kind and the repairs trip were the seam's then (ILegacyNavigation), the fight's range and the
// fight the walk's seam's (ILegacyWalk).
// Stage 61: ExploreAsync, each room's walk awaited, a token passed down; nothing else changed.
// Stage 69 (step 11): the ILegacyWalk seam is retired: the fight's range is ThreatTracker.FightRange, the fight the
// INearbyFight's (the AreaClearer, through Lazy: it walks), and the walker notes the spots passed here itself.
// Stage 69 (step 12): the ILegacyNavigation seam is retired: the act's map is the IActMap (the ActMapCache), the
// mercenary's kind the IMercenaryKindCheck (the MercenaryService, through Lazy: their hire goes through the town's shops)
// and the repairs trip the TownTripCheck's (through Lazy: its trips take the town portal, which walks).

/// <summary>Explores a level: every room of it looked at (nearest first, or towards the monsters in sight), fighting what it meets.</summary>
public sealed class LevelExplorer : ILevelExplorer
{
    private StepScope? _steps;

    /// <summary>
    /// The step scope its checkpoints and tasks are told in: the one from dependency injection, which tells the panel
    /// what the character does (.claude/rules/flow-and-interrupts.md). Left unset, one of its own.
    /// </summary>
    public StepScope Steps { get => _steps ??= new StepScope(Reporter); init => _steps = value; }

    private readonly HeartbeatPlayer _player;
    private readonly MonsterQueries _monsters;
    private readonly IActMap _act;
    private readonly Lazy<IMercenaryKindCheck> _mercenary;
    private readonly Lazy<TownTripCheck> _trips;
    private readonly Wolverine.IMessageBus _bus;
    private readonly IGameClock _clock;
    private readonly ILogger _logger;

    /// <summary>Those no room is picked for: given up on, or run off (null: none).</summary>
    public Func<UnitId, bool>? LeftAlone { get; init; }

    // Where the character stood on their way while exploring a level (each step of a walk), for the rooms passed through; null otherwise.
    private List<Point>? _passed;

    // How near the middle of a room the character has to come for it to count as looked at (its monsters read from the game).
    private const int RoomSeenWithin = 35;

    // The same after champions and chests: the game holds the rooms round theirs (40 subtiles a room), and what a room holds that
    // is worth a detour shows from the one beside it.
    private const int RoomSeenHunting = 45;

    /// <summary>An explorer that walks with walks sent on <paramref name="bus"/>.</summary>
    /// <param name="player">Them, read afresh at a safe point.</param>
    /// <param name="monsters">The enemies near them.</param>
    /// <param name="act">The act's map (the level's rooms).</param>
    /// <param name="mercenary">The mercenary's kind, checked in each room.</param>
    /// <param name="trips">The repairs trip, after each room.</param>
    /// <param name="bus">The walks from room to room.</param>
    /// <param name="clock">The times.</param>
    /// <param name="logger">The log lines.</param>
    public LevelExplorer(HeartbeatPlayer player, MonsterQueries monsters, IActMap act, Lazy<IMercenaryKindCheck> mercenary, Lazy<TownTripCheck> trips, Wolverine.IMessageBus bus, IGameClock clock,
        ILogger<LevelExplorer>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(act);
        ArgumentNullException.ThrowIfNull(mercenary);
        ArgumentNullException.ThrowIfNull(trips);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(clock);
        (_player, _act, _mercenary, _trips, _bus, _clock) = (player, act, mercenary, trips, bus, clock);
        _monsters = monsters;
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>What the field is played for, told when something is looked for in a level (null: nobody is told).</summary>
    public D2Dotnet.Automation.Survival.FieldMode? Field { get; init; }

    /// <summary>The hunt for gold the monsters seen on the way are told to (null: none).</summary>
    public D2Dotnet.Automation.Survival.GoldHunt? Hunt { get; init; }

    /// <summary>Which monsters the character goes towards while a level is gone through (null: any).</summary>
    public Engagement? Engagement { get; init; }

    private MainPlayer Player() => _player.Player();

    private IEnumerable<Monster> Enemies(Point from, int range) => _monsters.Enemies(from, range);

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    private void Log(string line) => NavigationLog.Line(_logger, line);

    /// <summary>True while a level is being explored (the walk's steps are noted).</summary>
    public bool Exploring => _passed is not null;

    /// <summary>Notes where the character stands, for the rooms passed while exploring (nothing when the character is not exploring).</summary>
    // (Was ILegacyWalk.NotePassing's body in Bot.Walker.cs.)
    public void NotePassing(Point at)
    {
        if (_passed is { Count: < 20000 })
            _passed.Add(at);
        if (Hunt is { On: true } hunt && Exploring)
        {
            hunt.Seen(Enemies(at, 35));
            hunt.SeenLeaders(Enemies(at, 70));
        }
    }

    /// <summary>True while a whole level is explored, nothing looked for in it: to clear it of its monsters.</summary>
    public bool ClearingAll { get; private set; }

    /// <summary>Where an exploration is a task of the panel's tree ("exploring the Halls of Pain"); null: none.</summary>
    public IActivityReporter? Reporter { get; init; }

    /// <summary>The game's names of the areas, for the panel; null: the area's kind is shown.</summary>
    public D2Dotnet.Data.Localization? Names { get; init; }

    /// <summary>Where a level cleared whole is kept for the game (<see cref="NavigationMemory.ClearedLevels"/>); null: nowhere.</summary>
    public NavigationMemory? Memory { get; init; }

    /// <summary>Visits every room of the player's level (nearest first), fighting what it meets, until <paramref name="until"/> holds.</summary>
    public async Task ExploreAsync(Func<bool>? until = null, CancellationToken cancellationToken = default) =>
        // (A run of its own: the step shown before it comes back after it.)
        await Steps.RunAsync(ct => ExploreCoreAsync(until, ct), cancellationToken: cancellationToken).ConfigureAwait(false);

    private async Task ExploreCoreAsync(Func<bool>? until, CancellationToken cancellationToken)
    {
        using (Steps.Task($"exploring {Name(Player().Area)}"))
            await ExploreCore(until, cancellationToken).ConfigureAwait(false);
    }

    // What a player calls an area, from the game's strings.
    private string Name(AreaId area) => Names?.NameOf(area) ?? area.ToString();

    private async Task ExploreCore(Func<bool>? until, CancellationToken cancellationToken)
    {
        ClearingAll = until is null;
        _unseen.Forget();
        // (Looked through for something, a boss or a quest's object, not for its monsters: those are passed by unless they are
        // a danger. Levelling and a hunt for gold say so themselves.)
        var searches = until is not null && Field is { Clearing: false, OnlyWorth: null, Searching: false };
        if (searches)
            Field!.Searching = true;
        try
        {
            var area = Player().Area;
            await ExploreRooms(until, cancellationToken).ConfigureAwait(false);
            // Every room looked through and everything in it fought (no search for one thing, which passes monsters by):
            // this game's monsters here are dead.
            if (until is null && Player().Area == area)
                Memory?.ClearedLevels.Add(area);
        }
        finally
        {
            ClearingAll = false;
            if (searches)
                Field!.Searching = false;
        }
    }

    private async Task ExploreRooms(Func<bool>? until, CancellationToken cancellationToken)
    {
        // (What is looked for in sight already: nothing to explore, and no search of the level first.)
        if (until?.Invoke() == true)
            return;
        var level = _act.Act[Player().Area];
        var grid = new MapGrid(level);
        if (!grid.IsWalkable(Player().Position) && grid.NearestWalkable(Player().Position, 5) is null)
            throw new AutomationStoppedException($"The player at {Player().Position} is not on the generated {level.Id}: the map does not match the game.");

        // (The rooms the character can get to, by one flood from where the character stands. A path searched to each took 11 s in the Plains of
        // Despair, which the character stood among Izual's guards: the level's 60-odd rooms, 0.1 to 0.4 s apiece.)
        var reachable = grid.NearestWalkable(Player().Position) is { } standing ? grid.ReachableFrom(standing) : [];
        var rooms = level.Rooms
            .Select(r => grid.NearestWalkable(level.ToWorld(RoomCentre(level, r)), 25))
            .OfType<Point>()
            .Where(reachable.Contains)
            .ToList();
        var visited = new HashSet<int>();
        _passed = [];
        var quietRooms = 0;
        DateTime? roomDone = null;
        // After champions and chests: towards those alone, and a room is looked at from further off, as they show from afar (the
        // game holds the monsters of the rooms round theirs, and a leader stands out among them).
        var hunting = Engagement is { Purpose: FieldPurpose.Prizes };
        var seenWithin = hunting ? RoomSeenHunting : RoomSeenWithin;
        var goneTo = new Dictionary<UnitId, int>();
        // (A whole level cleared goes after the monsters still in sight too, once every room is seen: Hell's Den of Evil
        // ended "towards Fallen, 43 away" at its last room, the quest never done, eight passes, run2907/2908 16 December 2026.)
        var chasing = hunting || ClearingAll && Engagement is not null;
        while ((visited.Count < rooms.Count || chasing && Wanted(Player().Position, goneTo) is not null) && until?.Invoke() != true)
        {
            // While levelling, 15 rooms in a row without a monster in sight: this game's monsters here are dead.
            if (until is not null && !hunting && quietRooms >= 15)
            {
                Log($"{level.Id}: no monster in the last {quietRooms} rooms; it looks cleared.");
                break;
            }

            if (roomDone is { } done && (Now() - done).TotalMilliseconds > 100)
                Log($"Slow: {(Now() - done).TotalMilliseconds:F0} ms between two rooms.");
            var here = Player().Position;
            if (ClearingAll)
                Remember(here);
            // A room is not for walking into: it is a place monsters may be, and the game holds the monsters of the rooms
            // round them (read up to 70 off). Every room the character passed within 35 of the middle of (on the way to another, or
            // arrived at) is looked at: what was in it was seen, and gone after (the walk to the nearest seen monster
            // below). Walking to the middle of each one made a zigzag of the whole level.
            _passed.Add(here);
            var passedBy = Enumerable.Range(0, rooms.Count).Where(i => !visited.Contains(i) && _passed.Any(p => p.DistanceTo(rooms[i]) <= seenWithin)).ToList();
            visited.UnionWith(passedBy);
            _passed.Clear();
            if (visited.Count >= rooms.Count && !chasing)
                break;
            // Monsters in sight beyond the fight's reach (the game holds those within a few rooms of them): the room by the
            // nearest of them next, not the nearest room (every room of Tal Rasha's tomb was walked while farming). The
            // walk there fights them on the way.
            // (After champions and chests: to the leader itself, where the character can shoot at it. The room nearest to it, of those not
            // looked at yet, was gone to before: in the Ruined Fane one 18 off behind a wall led them to a room 39 off from it, and
            // the character left the level without it.)
            var leader = hunting || chasing && visited.Count >= rooms.Count ? Wanted(here, goneTo) : null;
            var spot = leader is not null ? SpotToFightFrom(grid, here, leader.Position) : null;
            if (leader is not null)
                goneTo[leader.Id] = goneTo.GetValueOrDefault(leader.Id) + 1;
            var unvisited = Enumerable.Range(0, rooms.Count).Where(i => !visited.Contains(i)).ToList();
            if (spot is null && unvisited.Count == 0)
                continue;
            var seen = leader is null ? Enemies(here, 70).Where(m => !hunting && here.DistanceTo(m.Position) > ThreatTracker.FightRange && LeftAlone?.Invoke(m.Id) != true).MinBy(m => here.DistanceTo(m.Position)) : null;
            int? next = spot is not null ? null
                : seen is not null ? unvisited.MinBy(i => seen.Position.DistanceTo(rooms[i]))
                : unvisited.MinBy(i => here.DistanceTo(rooms[i]));
            Log(spot is not null ? $"{level.Id}: to the {leader!.Class}, {here.DistanceTo(leader.Position):F0} away."
                : $"{level.Id}: room {visited.Count + 1} of {rooms.Count}{(seen is not null ? $" (towards {seen.Class}, {here.DistanceTo(seen.Position):F0} away)" : leader is not null ? $" (no way to the {leader.Class}, {here.DistanceTo(leader.Position):F0} away)" : "")}.");
            _mercenary.Value.CheckMercenaryKind();
            var doing = spot is not null ? $"to the {leader!.Class}, {here.DistanceTo(leader.Position):F0} away"
                : seen is not null ? $"looking through the room towards the {seen.Class}" : $"looking through room {visited.Count + 1} of {rooms.Count}";
            // (The room as a task of the tree, the walk there and its errands under it.)
            NavigationStuckException? stuck = null;
            try
            {
                using (Steps.Task(doing))
                {
                    if (next is { } room)
                        await _bus.InvokeAsync(new Navigation.WalkTo(grid, rooms[room], ArriveWithin: 8, Fight: true, Until: until), cancellationToken).ConfigureAwait(false);
                    else
                    {
                        await _bus.InvokeAsync(new Navigation.WalkTo(grid, spot!.Value, ArriveWithin: 3, Fight: true, Until: until, What: leader!.Class.ToString()), cancellationToken).ConfigureAwait(false);
                        await _bus.InvokeAsync(new Combat.ClearAround(ThreatTracker.FightRange), cancellationToken).ConfigureAwait(false);
                    }
                }
            }
            catch (NavigationStuckException e)
            {
                stuck = e;
            }

            if (stuck is { } stall)
                Log($"{stall.Message} Skipping the {(next is null ? leader!.Class.ToString() : "room")}.");

            roomDone = Now();

            // Broken gear: to town for repairs, when there is gold for them (else the trip is for nothing), once in a while.
            // (The TownTripCheck's: it throws the NeedTownException.)
            _trips.Value.RepairTripIfDue();
            quietRooms = Enemies(Player().Position, 35).Any() ? 0 : quietRooms + 1;
            here = Player().Position;
            for (var i = 0; i < rooms.Count; i++)
            {
                if (here.DistanceTo(rooms[i]) <= seenWithin)
                    visited.Add(i);
            }

            if (next is { } looked)
                visited.Add(looked);
        }

        _passed = null;
        if (until?.Invoke() != true)
        {
            using (Steps.Task("fighting what is left near them"))
                await _bus.InvokeAsync(new Combat.ClearAround(30), cancellationToken).ConfigureAwait(false);
        }

        if (ClearingAll && until is null)
        {
            await BackToTheUnseen(grid, level.Id, cancellationToken).ConfigureAwait(false);
        }
    }

    // Every monster seen alive while a whole level is cleared, by where it was last seen: one gone out of sight was not
    // seen to die. (Hell's Den of Evil, run2910 13:36: explored, nothing in sight at the end, the quest not done.)
    private readonly UnseenMonsters _unseen = new();

    /// <summary>Forgets the monsters seen alive: a unit id of the old game is another unit in the new one.</summary>
    public void ForgetGame() => _unseen.Forget();

    // The most walks back in one pass over the level: past it the quest log is asked, and the level gone over again.
    private const int MostGoneBackTo = 12;

    // (Not those none of their skills hurts and in sight: those were left to the mercenary where the character met them.)
    private void Remember(Point here) => _unseen.Look(here, Enemies(here, 200), _monsters.Read());

    // Back to each monster seen alive and not seen dead, those in sight that were given up on too: the level is cleared only so.
    private async Task BackToTheUnseen(MapGrid grid, AreaId area, CancellationToken cancellationToken)
    {
        Remember(Player().Position);
        Log($"{area}: explored; {_unseen.Count} monsters seen alive were not seen dying"
            + (_unseen.Count > 0 ? $": {string.Join(", ", _unseen.Left.Take(8).Select(e => $"{e.Class} at {e.At}"))}." : "."));
        for (var tries = 0; tries < MostGoneBackTo; tries++)
        {
            var here = Player().Position;
            Remember(here);
            if (_unseen.Next(here) is not { } left)
                break;
            var (id, kind, at) = left;
            var inSight = Enemies(here, 200).FirstOrDefault(m => m.Id == id);
            if (inSight is not null && _monsters.IsImmune(Player(), inSight))
                continue;
            Log($"{area}: back to {(inSight is null ? $"where a {kind} was last seen" : $"the {kind} left alive")}, {here.DistanceTo(at):F0} away.");
            // (Given up on where the character stood: looked at anew from the place gone to.)
            TakeUpAgain?.Invoke(id);
            var spot = inSight is null ? null : SpotToFightFrom(grid, here, at);
            NavigationStuckException? stuck = null;
            try
            {
                using (Steps.Task(inSight is null ? $"back to where a {kind} was last seen" : $"back to the {kind} left alive"))
                {
                    await _bus.InvokeAsync(new Navigation.WalkTo(grid, spot ?? at, ArriveWithin: spot is null ? 8 : 3, Fight: true), cancellationToken).ConfigureAwait(false);
                    await _bus.InvokeAsync(new Combat.ClearAround(ThreatTracker.FightRange), cancellationToken).ConfigureAwait(false);
                }
            }
            catch (NavigationStuckException e)
            {
                stuck = e;
            }

            if (stuck is { } stall)
                Log($"{stall.Message} Skipping the {kind}.");
        }

        _unseen.Forget();
    }

    /// <summary>Takes a monster given up on up again, once the character goes back to it (<see cref="TargetBlacklist.TakeUpAgain"/>).</summary>
    public Action<UnitId>? TakeUpAgain { get; init; }

    // (After gold, not those that drove the character out of the last hunts: GoldHunt.LetsBe.)
    // The nearest the character came for in sight that the character has not gone to twice already (one that cannot be fought from there either).
    private Monster? Wanted(Point here, Dictionary<UnitId, int> goneTo)
    {
        var me = Player();
        return Enemies(here, 70).Where(m => Engagement!.IsWanted(m) && goneTo.GetValueOrDefault(m.Id) < 2 && LeftAlone?.Invoke(m.Id) != true && !_monsters.IsImmune(me, m)
                && !(Hunt is { On: true } hunt && hunt.LetsBe(m.Class)))
            .MinBy(m => here.DistanceTo(m.Position));
    }

    /// <summary>
    /// The nearest spot on foot from <paramref name="from"/> that has <paramref name="monster"/> in a clear line within 15:
    /// where a walk to fight it goes; null when there is none.
    /// </summary>
    /// <param name="grid">The level's grid.</param>
    /// <param name="from">Where the character is.</param>
    /// <param name="monster">Where it stands.</param>
    public static Point? SpotToFightFrom(MapGrid grid, Point from, Point monster)
    {
        ArgumentNullException.ThrowIfNull(grid);
        return grid.FindPathTo(from, p => p.DistanceTo(monster) <= 15 && grid.IsLineClear(p, monster, RangedPositioning.MissileHalfWidth)) is { Count: > 0 } path ? path[^1] : null;
    }

    /// <summary>The middle of <paramref name="room"/>, in subtiles from the level's corner.</summary>
    public static Point RoomCentre(MapLevel level, MapRoom room)
    {
        ArgumentNullException.ThrowIfNull(level);
        return new(
            (room.Bounds.X - level.Bounds.X) * MapLevel.SubtilesPerTile + room.Bounds.Width * MapLevel.SubtilesPerTile / 2,
            (room.Bounds.Y - level.Bounds.Y) * MapLevel.SubtilesPerTile + room.Bounds.Height * MapLevel.SubtilesPerTile / 2);
    }
}
