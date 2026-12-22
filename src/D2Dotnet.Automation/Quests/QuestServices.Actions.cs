using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests;

// The quests' actions, each the command it sends (actions-as-commands.md): awaited in a quest's steps, so the panel's tree
// shows each under the quest (the commands' ITellsPanel), and every checkpoint inside asks the quest's run.

public sealed partial class QuestServices
{
    private StepScope? _steps;

    /// <summary>The step scope the quests' checkpoints are told in: the one from dependency injection; left unset, one with the acts' reporter.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(Acts.Reporter); init => _steps = value; }

    /// <summary>Travels to <paramref name="area"/> (<see cref="TravelTo"/>).</summary>
    public Task TravelAsync(AreaId area, CancellationToken cancellationToken = default) =>
        Bus.InvokeAsync(new TravelTo(area), cancellationToken);

    /// <summary>Walks to <paramref name="target"/> on the level's grid as it is when the character sets out (<see cref="WalkTo"/>), fighting on the way.</summary>
    /// <param name="target">Where to.</param>
    /// <param name="arriveWithin">How near is there.</param>
    /// <param name="until">Ends the walk once it holds.</param>
    /// <param name="what">What the character walks to, for the panel.</param>
    /// <param name="cancellationToken">Stops it.</param>
    public Task WalkAsync(Point target, int arriveWithin, Func<bool>? until = null, string? what = null, CancellationToken cancellationToken = default) =>
        Bus.InvokeAsync(new WalkTo(Grid.GridHere(), target, arriveWithin, Fight: true, until, what), cancellationToken);

    /// <summary>
    /// <see cref="WalkAsync"/> to a spot a boss guards (the Hellforge, the Tree of Inifuss, the Cairn Stones): ended as soon as a
    /// unique or super unique within <see cref="GuardReach"/> of it is in sight, so the fight that follows begins from as far
    /// as the character sees them, not on the spot among their pack. (Hell, the Hellforge: six tries landed by teleport beside Hephasto and
    /// their pack, 99 % to 49 % in 2 s, run3534 12:34:44, and the quest was put off to level.)
    /// </summary>
    /// <param name="spot">The guarded spot.</param>
    /// <param name="arriveWithin">How near is there when no guard is seen on the way.</param>
    /// <param name="what">What the character walks to, for the panel.</param>
    /// <param name="cancellationToken">Stops it.</param>
    public Task WalkToGuardedAsync(Point spot, int arriveWithin, string what, CancellationToken cancellationToken = default)
    {
        bool GuardInSight() => ReadMonsters().Any(m => m.IsEnemy && m.Type is MonsterType.Unique or MonsterType.SuperUnique
            && m.Position.DistanceTo(spot) <= GuardReach);
        return WalkAsync(spot, arriveWithin, GuardInSight, what, cancellationToken);
    }

    /// <summary>How far from the spot it guards a boss stands (<see cref="WalkToGuardedAsync"/>).</summary>
    public const int GuardReach = 25;

    /// <summary>Goes to <paramref name="target"/> by whatever way there is (<see cref="Navigation.GoTo"/>).</summary>
    /// <param name="target">Where to.</param>
    /// <param name="arriveWithin">How near is there.</param>
    /// <param name="what">What the character goes to, for the panel.</param>
    /// <param name="until">Ends the way once it holds.</param>
    /// <param name="cancellationToken">Stops it.</param>
    public Task GoToAsync(Point target, int arriveWithin, string what, Func<bool>? until = null, CancellationToken cancellationToken = default) =>
        Bus.InvokeAsync(new Navigation.GoTo(target, arriveWithin, what, until), cancellationToken);

    /// <summary>Activates the level's waypoint (<see cref="Navigation.ActivateWaypoint"/>); true when it is on record afterwards.</summary>
    /// <param name="force">Whether one already on record is clicked again.</param>
    /// <param name="cancellationToken">Stops it.</param>
    public Task<bool> ActivateWaypointAsync(bool force = false, CancellationToken cancellationToken = default) =>
        Bus.InvokeAsync<bool>(new Navigation.ActivateWaypoint(force), cancellationToken);

    /// <summary>Explores the level the character stands in (<see cref="ExploreLevel"/>) until <paramref name="until"/> holds.</summary>
    public Task ExploreAsync(Func<bool>? until = null, CancellationToken cancellationToken = default) =>
        Bus.InvokeAsync(new ExploreLevel(until), cancellationToken);

    /// <summary>Fights the enemies within <paramref name="range"/> of them (<see cref="Combat.ClearAround"/>).</summary>
    /// <param name="range">How far round them.</param>
    /// <param name="worth">Which are fought (all, when null).</param>
    /// <param name="cancellationToken">Stops it.</param>
    public Task FightNearbyAsync(int range, Func<Monster, bool>? worth = null, CancellationToken cancellationToken = default) =>
        Bus.InvokeAsync(new Combat.ClearAround(range, worth), cancellationToken);

    /// <summary>Uses the nearest <paramref name="objectClass"/> (<see cref="Interaction.UseObject"/>); true when <paramref name="until"/> came.</summary>
    /// <param name="objectClass">The object.</param>
    /// <param name="until">What using it brings.</param>
    /// <param name="cancellationToken">Stops it.</param>
    public Task<bool> UseObjectAsync(ObjectId objectClass, Func<bool>? until = null, CancellationToken cancellationToken = default) =>
        Bus.InvokeAsync<bool>(new Interaction.UseObject(objectClass, until), cancellationToken);

    /// <summary>Talks to <paramref name="npc"/> (<see cref="Interaction.TalkTo"/>); true when the dialog opened.</summary>
    /// <param name="npc">Whom to talk to.</param>
    /// <param name="speech">The seconds of speech sat through.</param>
    /// <param name="cancellationToken">Stops it.</param>
    public Task<bool> TalkToAsync(MonsterId npc, int speech = 2, CancellationToken cancellationToken = default) =>
        Bus.InvokeAsync<bool>(new Interaction.TalkTo(npc, speech), cancellationToken);

    /// <summary>Picks up what lies within <paramref name="range"/> of them (<see cref="PickUpNearby"/>).</summary>
    public async Task PickUpAsync(int range, CancellationToken cancellationToken = default)
    {
        await Steps.MarkAsync("picking up what lies about", cancellationToken).ConfigureAwait(false);
        await Bus.InvokeAsync(new PickUpNearby(range), cancellationToken).ConfigureAwait(false);
    }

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
}
