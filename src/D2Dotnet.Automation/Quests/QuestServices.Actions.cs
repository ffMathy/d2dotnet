using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.World;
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

    /// <summary>Walks to <paramref name="target"/> on the level's grid as it is when the character sets out (<see cref="WalkTo"/>). What stands on the way is passed by unless it is a danger to them.</summary>
    /// <param name="target">Where to.</param>
    /// <param name="arriveWithin">How near is there.</param>
    /// <param name="until">Ends the walk once it holds.</param>
    /// <param name="what">What the character walks to, for the panel.</param>
    /// <param name="cancellationToken">Stops it.</param>
    // (A trip like any other, not the level's monsters come for: on the way to Anya in the Frozen River ten of 26 Lancers where the next hop landed were stopped for by their number
    // alone, 1,934 % of the character's life foreseen, and the character died there nine seconds later; run4250 12:11:43-12:11:52, 27 December 2026.)
    public async Task WalkAsync(Point target, int arriveWithin, Func<bool>? until = null, string? what = null, CancellationToken cancellationToken = default)
    {
        using var search = Acts.Field?.Search();
        await Bus.InvokeAsync(new WalkTo(Grid.GridHere(), target, arriveWithin, Fight: true, until, what), cancellationToken).ConfigureAwait(false);
    }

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
    // (The level's waypoint first, where it lies well on the way and is not theirs yet: driven out of the game short of the spot, they start from it the next time. Five tries at Hell's
    // Forge ended among the Urdars and Maw Fiends of the first hundred steps, the River of Flame's waypoint 430 steps on and 154 from the forge never asked for; run4473 23:46-23:49,
    // 29 December 2026.)
    public async Task WalkToGuardedAsync(Point spot, int arriveWithin, string what, CancellationToken cancellationToken = default)
    {
        var player = Player();
        if (!HasWaypoint(player, player.Area) && GameObject.Waypoints.Select(w => PresetPosition(w)).FirstOrDefault(w => w is not null) is { } waypoint
            && IsWellOnTheWay(player.Position, waypoint, spot))
            await ActivateWaypointAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        bool GuardInSight() => ReadMonsters().Any(m => m.IsEnemy && m.Type is MonsterType.Unique or MonsterType.SuperUnique
            && m.Position.DistanceTo(spot) <= GuardReach);
        await WalkAsync(spot, arriveWithin, GuardInSight, what, cancellationToken).ConfigureAwait(false);
    }

    // How much nearer a waypoint must lie to the spot than the character (subtiles) to be worth taking first: some four screens of monsters less in the next try.
    private const int WellOnTheWay = 100;

    /// <summary>Whether <paramref name="waypoint"/> lies well on the way from <paramref name="from"/> to <paramref name="spot"/>.</summary>
    internal static bool IsWellOnTheWay(Point from, Point waypoint, Point spot) => from.DistanceTo(spot) - waypoint.DistanceTo(spot) >= WellOnTheWay;

    /// <summary>
    /// Uses an object that monsters stand about without a fight for it, where the character can teleport: straight there, those about it led off
    /// (<see cref="Combat.LeadOff"/>), and the object used, and what a quest wants of it picked up, before they are back. False when the character has no hop now,
    /// they were not led off, or the use brought nothing: the object is then fought for. One who walks runs there past what stands about, as to a waypoint
    /// that is not theirs yet (<see cref="Navigation.RunPast"/>), and uses it with them at their heels.
    /// </summary>
    /// <param name="objectClass">The object.</param>
    /// <param name="spot">Where it stands.</param>
    /// <param name="what">Its name, for the panel, as said after "the".</param>
    /// <param name="until">What using it brings; null: a click it answers is all of it.</param>
    /// <param name="gives">The quest's item it gives, whose room in the bag is made before the character goes there; null: none.</param>
    /// <param name="cancellationToken">Stops it.</param>
    // (Hell's Dark Wood: Treehead Woodfist's Brutes are immune to cold, and six tries at the Tree of Inifuss were fights a blizzard cannot win, driven out at 36 to 50 %
    // of life within 10 to 25 s; the pack had come 50 steps from the tree after the character each time. run4189 22:20-22:27, 26 December 2026.)
    public async Task<bool> SnatchAsync(ObjectId objectClass, Point spot, string what, Func<bool>? until, ItemId? gives = null, CancellationToken cancellationToken = default)
    {
        // (One who walks fought all the way to the frozen Anya, some 490 steps: out of the game at 43 % and at 23 % of life within a quarter of it, by three champion Ghosts and
        // then a unique Yeti's pack, while the level before was run through in 33 s past twenty at 91 % or better; run4520 15:24:55-15:31:35, 30 December 2026.)
        // (Run to as a waypoint is, for good: the run has to succeed only once. Every third try was fought from the way in, for two runs driven out of, and each new start of the bot had to be
        // driven out first; run4521 15:45:17-15:45:23, 30 December 2026.)
        var hops = Acts.LeadOff?.Can() == true;
        if (!hops && Acts.Past is null)
            return false;
        if (gives is { } item)
            await RoomForAsync(item, cancellationToken).ConfigureAwait(false);
        if (!(hops ? await GoAmongAsync(spot, what, cancellationToken).ConfigureAwait(false)
                : await Acts.Past!.RunForGoodAsync(Grid.GridHere(), spot, 4, $"the {what}", cancellationToken).ConfigureAwait(false)) || !await UseObjectAsync(objectClass, until, cancellationToken).ConfigureAwait(false))
            return false;
        QuestSteps.Log(Logger, $"Used the {what} with {Enemies(spot, ThreatTracker.OncomingRange).Count} monsters about it, none fought for it.");
        if (gives is { } given)
            await TakeAtTheirFeetAsync(given, cancellationToken).ConfigureAwait(false);
        await UntilLandedAsync(cancellationToken).ConfigureAwait(false);
        if (ReadItems().Any(i => i.IsQuestItem && i.Location is ItemLocation.Ground))
            await PickUpAsync(10, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Strikes an object that monsters stand about, with the weapon in hand and without a fight for it, as <see cref="SnatchAsync"/> uses one, but beside those that
    /// would not be led off too: its blows take a second. False when the character has no hop now, or the blows brought nothing.
    /// </summary>
    /// <param name="objectClass">The object.</param>
    /// <param name="spot">Where it stands.</param>
    /// <param name="what">Its name, for the panel, as said after "the".</param>
    /// <param name="done">What striking it brings.</param>
    /// <param name="cancellationToken">Stops it.</param>
    internal async Task<bool> StrikeAmongAsync(ObjectId objectClass, Point spot, string what, Func<bool> done, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(done);
        if (Acts.LeadOff?.Can() != true)
            return false;
        // (Back 3 steps from the orb after 2.4 s, seven of the Council about it, and off again with not a blow struck: run4237 08:54:25, 27 December 2026.)
        if (!await GoAmongAsync(spot, what, cancellationToken, besideThem: true).ConfigureAwait(false)
            || !await Bus.InvokeAsync<bool>(new Interaction.StrikeObject(objectClass, done), cancellationToken).ConfigureAwait(false))
            return false;
        QuestSteps.Log(Logger, $"Struck the {what} with {Enemies(spot, ThreatTracker.OncomingRange).Count} monsters about it, none fought for it.");
        return true;
    }

    /// <summary>Makes the room in the bag a quest's item needs, as its pick-up would, before the character stands where it is to be had.</summary>
    /// <param name="item">The item.</param>
    /// <param name="cancellationToken">Stops it.</param>
    // (Three potions dropped for the Scroll of Inifuss, 2 s beside Treehead's Brutes, who broke the pick-up off; run4189 22:31:43-22:31:45, 26 December 2026.)
    public async Task RoomForAsync(ItemId item, CancellationToken cancellationToken = default)
    {
        if (!HasItem(item) && Acts.SizeOf(item) is var (width, height))
            await Bus.InvokeAsync(new Items.MakeRoom(width, height, DropKept: true), cancellationToken).ConfigureAwait(false);
    }

    // To a spot with monsters about it, fought by nobody: those about it led off first. False when some stay beside it, unless it is gone to beside them too.
    // (Those that shoot do not come after the character: five archers stayed about Cain's cage, 9 steps from the character at 74 % of life, and were fought for half a
    // minute, the mercenary dead, before a click that took 0.2 s; run4191 22:45:39-22:46:09, 26 December 2026.)
    private async Task<bool> GoAmongAsync(Point spot, string what, CancellationToken cancellationToken, bool besideThem = false)
    {
        // (As far as the last hop or two a trip like any other, past the level's packs or round them.)
        if (Player().Position.DistanceTo(spot) > TripUntil)
            await WalkAsync(spot, TripUntil, what: $"the {what}", cancellationToken: cancellationToken).ConfigureAwait(false);
        await Bus.InvokeAsync(new WalkTo(Grid.GridHere(), spot, SeenFrom, Fight: false, What: $"the {what}"), cancellationToken).ConfigureAwait(false);
        if (Enemies(spot, ThreatTracker.OncomingRange).Count > 0 && !await Acts.LeadOff!.OffAsync(spot, what, atLeast: 1, cancellationToken).ConfigureAwait(false)
            && Enemies(spot, BesideIt).Count > 0 && !besideThem && !OnlyAMoment(spot))
            return false;
        await Bus.InvokeAsync(new WalkTo(Grid.GridHere(), spot, ArriveWithin: 4, Fight: false, What: $"the {what}"), cancellationToken).ConfigureAwait(false);
        return true;
    }

    // Whether the character stands so near the spot that a click there is a moment's work, and that moment would not be deadly: nobody has to be out of the way for it.
    // (Out of the portal 8 steps from the frozen Anya at full life, Malah's potion in the bag and 13 about them who left no landing to lead them to: 73 s of fighting,
    // one more trip to town, and the potion not used; run4255 13:18:43-13:19:59, 27 December 2026.)
    private bool OnlyAMoment(Point spot) => Player() is var me && me.Position.DistanceTo(spot) <= SeenFrom
        && Acts.Engagement?.At(me, spot, RoundTheClick, D2Dotnet.Automation.World.ThreatStay.Passing).Grade < D2Dotnet.Automation.World.ThreatGrade.Deadly;

    // What is at the character within the moment the last steps and a click take (as at a way in, Navigation.AroundClearer).
    private const int RoundTheClick = 12;

    // From where those about the spot are seen, and see the character: near enough for the game to tell of them, and out of their blows.
    private const int SeenFrom = 28;

    // From where on nobody is fought on the way to it: a hop and a half further off than that.
    private const int TripUntil = 60;

    // How near a spot one that stays there is in the way of a click on it: it strikes before the character is off again.
    private const int BesideIt = 8;

    /// <summary>How far from the spot it guards a boss stands (<see cref="WalkToGuardedAsync"/>).</summary>
    public const int GuardReach = 25;

    /// <summary>Goes to <paramref name="target"/> by whatever way there is (<see cref="Navigation.GoTo"/>).</summary>
    /// <param name="target">Where to.</param>
    /// <param name="arriveWithin">How near is there.</param>
    /// <param name="what">What the character goes to, for the panel.</param>
    /// <param name="until">Ends the way once it holds.</param>
    /// <param name="cancellationToken">Stops it.</param>
    // (Not run to past what stands about, as a way out of the level is: a run to where the character has to fight brings the crowd along. To the Hellforge two runs of five ended among 13 and 23
    // monsters, no portal near, and the game left; three tries fought on through killed 65, their portal along, and reached Hephasto; run4383 21:59:11-22:04:55 and run4379 21:01:22-21:09:30,
    // 28 December 2026.)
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

    /// <summary>
    /// Fights the enemies within <paramref name="range"/> of an object or a drop the character came for: as <see cref="FightNearbyAsync"/>, but those none of
    /// the character's skills hurts are not waited beside for the mercenary to kill them (<see cref="Survival.FieldMode.AtAnObject"/>).
    /// </summary>
    // (Ten Claw Vipers and Salamanders about the Tainted Sun's altar, 30.2 s of getting clear of them again and again, the mercenary killing none, and
    // then one click opened it; run4203 01:19:54-01:20:24, 27 December 2026. And two Ghoul Lords by Horazon's Journal, over 35 s: 01:22:20.)
    internal async Task FightRoundObjectAsync(int range, CancellationToken cancellationToken = default)
    {
        if (Acts.Field is not { AtAnObject: false } field)
        {
            await FightNearbyAsync(range, cancellationToken: cancellationToken).ConfigureAwait(false);
            return;
        }

        field.AtAnObject = true;
        try
        {
            await FightNearbyAsync(range, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            field.AtAnObject = false;
        }
    }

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
