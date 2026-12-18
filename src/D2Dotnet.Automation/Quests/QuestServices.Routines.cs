using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests;

// .claude/rules/flow-and-interrupts.md: the quests' actions as routines, so a quest's steps nest what they do (the journey,
// the walk, the exploring, the fights, the clicks, the talks) and the panel's tree shows each under the quest. The ways and
// the interactions are sent as commands (actions-as-commands.md, stage 4), whose handlers run the role's routine in the
// sender's run; the fights are still the role's routines (stage 5). These Routine members go with the routines (stage 6).

public sealed partial class QuestServices
{
    private RoutineRunner? _runner;

    /// <summary>Runs the quests' steps: the one runner from dependency injection; left unset, one with the acts' reporter.</summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(Acts.Reporter); init => _runner = value; }

    /// <summary><see cref="TravelTo"/> as a routine.</summary>
    /// <param name="area">Where to.</param>
    public Routine Travel(AreaId area) => cancellationToken => Bus.InvokeAsync(new TravelTo(area), cancellationToken);

    /// <summary><see cref="WalkTo"/> as a routine (the level's grid read when it starts).</summary>
    /// <param name="target">Where to.</param>
    /// <param name="arriveWithin">How near is there.</param>
    /// <param name="until">Ends the walk once it holds.</param>
    /// <param name="what">What she walks to, for the panel.</param>
    public Routine Walk(Point target, int arriveWithin, Func<bool>? until = null, string? what = null) =>
        cancellationToken => Bus.InvokeAsync(new WalkTo(Grid.GridHere(), target, arriveWithin, Fight: true, until, what), cancellationToken);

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

    /// <summary><see cref="Navigation.GoTo"/> as a routine: the walk nested.</summary>
    /// <param name="target">Where to.</param>
    /// <param name="arriveWithin">How near is there.</param>
    /// <param name="what">What she goes to, for the panel.</param>
    /// <param name="until">Ends the way once it holds.</param>
    public Routine GoTo(Point target, int arriveWithin, string what, Func<bool>? until = null) =>
        cancellationToken => Bus.InvokeAsync(new Navigation.GoTo(target, arriveWithin, what, until), cancellationToken);

    /// <summary><see cref="Navigation.ActivateWaypoint"/> as a routine: the walk to the waypoint and its click nested.</summary>
    /// <param name="activated">Set true when it is on record afterwards.</param>
    /// <param name="force">Whether one already on record is clicked again.</param>
    public Routine ActivateWaypoint(StrongBox<bool> activated, bool force = false) =>
        async cancellationToken => activated.Value = await Bus.InvokeAsync<bool>(new Navigation.ActivateWaypoint(force), cancellationToken).ConfigureAwait(false);

    /// <summary><see cref="ExploreLevel"/> as a routine.</summary>
    /// <param name="until">Ends the exploring once it holds.</param>
    public Routine Explore(Func<bool>? until = null) => cancellationToken => Bus.InvokeAsync(new ExploreLevel(until), cancellationToken);

    /// <summary><see cref="Combat.ClearAround"/> as a routine.</summary>
    /// <param name="range">How far round her.</param>
    /// <param name="worth">Which are fought (all, when null).</param>
    public Routine FightNearby(int range, Func<Monster, bool>? worth = null) => (Routine)(ct => Bus.InvokeAsync(new Combat.ClearAround(range, worth), ct));

    /// <summary><see cref="Interaction.UseObject"/> as a routine: whether <paramref name="until"/> came put in <paramref name="used"/>.</summary>
    /// <param name="objectClass">The object.</param>
    /// <param name="used">Whether it was used.</param>
    /// <param name="until">What using it brings.</param>
    public Routine UseObject(ObjectId objectClass, StrongBox<bool> used, Func<bool>? until = null) =>
        async cancellationToken => used.Value = await Bus.InvokeAsync<bool>(new Interaction.UseObject(objectClass, until), cancellationToken).ConfigureAwait(false);

    /// <summary><see cref="Interaction.TalkTo"/> as a routine: whether a dialog opened put in <paramref name="talked"/>.</summary>
    /// <param name="npc">Whom to talk to.</param>
    /// <param name="talked">Whether the dialog opened.</param>
    /// <param name="speech">The seconds of speech sat through.</param>
    public Routine TalkTo(MonsterId npc, StrongBox<bool> talked, int speech = 2) =>
        async cancellationToken => talked.Value = await Bus.InvokeAsync<bool>(new Interaction.TalkTo(npc, speech), cancellationToken).ConfigureAwait(false);

    /// <summary><see cref="PickUpNearby"/> as one step.</summary>
    /// <param name="range">How far round her.</param>
    public Routine PickUp(int range) => Routines.Do("picking up what lies about", cancellationToken => Bus.InvokeAsync(new PickUpNearby(range), cancellationToken));

    /// <summary><see cref="KillBossAsync"/> as a routine (the fight and the pick-up of his drop nested): whether he died put in <paramref name="killed"/>.</summary>
    /// <param name="isBoss">Tells the boss.</param>
    /// <param name="name">His name, for the panel.</param>
    /// <param name="killed">Whether he died.</param>
    public Routine KillBoss(Func<Monster, bool> isBoss, string name, StrongBox<bool> killed) =>
        BossLoot.Kill(isBoss, name, (watched, dead) => (Routine)(async ct => dead.Value = await Bus.InvokeAsync<bool>(new Combat.FightBoss(watched, name), ct).ConfigureAwait(false)), killed);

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
