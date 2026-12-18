using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests;

// .claude/rules/flow-and-interrupts.md: the quests' actions as routines, so a quest's steps nest what they do (the journey,
// the walk, the exploring, the fights, the clicks, the talks) and the panel's tree shows each under the quest. Each is the
// routine of the role it asks (Journeys.To, Walks.To, Explorations.Of, NearbyFights.Within, ObjectUses.Use, NpcTalks.To),
// or one step that awaits the role's task where the role has no routine of its own.

public sealed partial class QuestServices
{
    private RoutineRunner? _runner;

    /// <summary>Runs the quests' steps: the one runner from dependency injection; left unset, one with the acts' reporter.</summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(Acts.Reporter); init => _runner = value; }

    /// <summary><see cref="TravelToAsync"/> as a routine.</summary>
    /// <param name="area">Where to.</param>
    public Routine Travel(AreaId area) => Journeys.To(Traveler, area);

    /// <summary><see cref="WalkToAsync"/> as a routine (the level's grid read when it starts).</summary>
    /// <param name="target">Where to.</param>
    /// <param name="arriveWithin">How near is there.</param>
    /// <param name="until">Ends the walk once it holds.</param>
    /// <param name="what">What she walks to, for the panel.</param>
    public Routine Walk(Point target, int arriveWithin, Func<bool>? until = null, string? what = null) =>
        cancellationToken => Walks.To(Walker, Grid.GridHere(), target, arriveWithin, fight: true, until, what)(cancellationToken);

    /// <summary>
    /// <see cref="Walk"/> to a spot a boss guards (the Hellforge, the Tree of Inifuss, the Cairn Stones): ended as soon as a
    /// unique or super unique within <see cref="GuardReach"/> of it is in sight, so the fight that follows begins from as far
    /// as she sees him, not on the spot among his pack. (Hell, the Hellforge: six tries landed by teleport beside Hephasto and
    /// his pack, 99 % to 49 % in 2 s, run3534 12:34:44, and the quest was put off to level.)
    /// </summary>
    /// <param name="spot">The guarded spot.</param>
    /// <param name="arriveWithin">How near is there when no guard is seen on the way.</param>
    /// <param name="what">What she walks to, for the panel.</param>
    public Routine WalkToGuarded(Point spot, int arriveWithin, string what)
    {
        bool GuardInSight() => ReadMonsters().Any(m => m.IsEnemy && m.Type is MonsterType.Unique or MonsterType.SuperUnique
            && m.Position.DistanceTo(spot) <= GuardReach);
        return Walk(spot, arriveWithin, GuardInSight, what);
    }

    /// <summary>How far from the spot it guards a boss stands (<see cref="WalkToGuarded"/>).</summary>
    public const int GuardReach = 25;

    /// <summary><see cref="GoToAsync"/> as a routine: the walk nested.</summary>
    /// <param name="target">Where to.</param>
    /// <param name="arriveWithin">How near is there.</param>
    /// <param name="what">What she goes to, for the panel.</param>
    /// <param name="until">Ends the way once it holds.</param>
    public Routine GoTo(Point target, int arriveWithin, string what, Func<bool>? until = null) =>
        Journeys.GoTo(Traveler, target, arriveWithin, what, until);

    /// <summary><see cref="ActivateWaypointAsync"/> as a routine: the walk to the waypoint and its click nested.</summary>
    /// <param name="activated">Set true when it is on record afterwards.</param>
    /// <param name="force">Whether one already on record is clicked again.</param>
    public Routine ActivateWaypoint(StrongBox<bool> activated, bool force = false) => WaypointActivations.Activate(Waypoints, force, activated);

    /// <summary><see cref="ExploreLevelAsync"/> as a routine.</summary>
    /// <param name="until">Ends the exploring once it holds.</param>
    public Routine Explore(Func<bool>? until = null) => cancellationToken => Explorations.Of(Explorer, until)(cancellationToken);

    /// <summary><see cref="FightNearbyAsync"/> as a routine.</summary>
    /// <param name="range">How far round her.</param>
    /// <param name="worth">Which are fought (all, when null).</param>
    public Routine FightNearby(int range, Func<Monster, bool>? worth = null) => NearbyFights.Within(Fight, range, worth);

    /// <summary><see cref="UseObjectAsync"/> as a routine: whether <paramref name="until"/> came put in <paramref name="used"/>.</summary>
    /// <param name="objectClass">The object.</param>
    /// <param name="used">Whether it was used.</param>
    /// <param name="until">What using it brings.</param>
    public Routine UseObject(ObjectId objectClass, StrongBox<bool> used, Func<bool>? until = null) => ObjectUses.Use(Objects, objectClass, used, until);

    /// <summary><see cref="TalkToAsync"/> as a routine: whether a dialog opened put in <paramref name="talked"/>.</summary>
    /// <param name="npc">Whom to talk to.</param>
    /// <param name="talked">Whether the dialog opened.</param>
    /// <param name="speech">The seconds of speech sat through.</param>
    public Routine TalkTo(MonsterId npc, StrongBox<bool> talked, int speech = 2) => NpcTalks.To(Npcs, npc, talked, speech);

    /// <summary><see cref="PickUpNearbyAsync"/> as one step.</summary>
    /// <param name="range">How far round her.</param>
    public Routine PickUp(int range) => Routines.Do("picking up what lies about", cancellationToken => PickUpNearbyAsync(range, cancellationToken));

    /// <summary><see cref="KillBossAsync"/> as a routine (the fight and the pick-up of his drop nested): whether he died put in <paramref name="killed"/>.</summary>
    /// <param name="isBoss">Tells the boss.</param>
    /// <param name="name">His name, for the panel.</param>
    /// <param name="killed">Whether he died.</param>
    public Routine KillBoss(Func<Monster, bool> isBoss, string name, StrongBox<bool> killed) =>
        BossLoot.Kill(isBoss, name, (watched, dead) => BossFights.Of(Bosses, watched, name, dead), killed);

    /// <summary>The game's names, for the panel's words; null: the ids' names (a test without the game's files).</summary>
    public Localization? Names { get; init; }

    /// <summary>What the panel and the log call an object.</summary>
    /// <param name="objectClass">The object.</param>
    public string NameOf(ObjectId objectClass) => Names?.NameOf(objectClass) ?? objectClass.ToString();

    /// <summary>What the panel and the log call a level.</summary>
    /// <param name="area">The level.</param>
    public string NameOf(AreaId area) => Names?.NameOf(area) ?? area.ToString();

    /// <summary>What the panel and the log call a monster.</summary>
    /// <param name="monster">The monster.</param>
    public string NameOf(MonsterId monster) => Names?[monster] is { Length: > 0 } name ? name : monster.ToString();

    /// <summary>What the panel and the log call an item.</summary>
    /// <param name="item">The item.</param>
    public string NameOf(ItemId item) => Names?[item] is { Length: > 0 } name ? name : item.ToString();

    /// <summary>A routine made only when it starts, from what is true then (the level she is in by then, not when the quest began).</summary>
    /// <param name="make">Makes the routine.</param>
    public static Routine Later(Func<Routine> make)
    {
        ArgumentNullException.ThrowIfNull(make);
        return cancellationToken => make()(cancellationToken);
    }
}
