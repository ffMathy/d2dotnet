using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Automation.Quests;

// Stage 53 of docs/architecture.md, section 4.3: the common shapes of the quests, as a chain of steps. It replaces the three
// copies of fetch-from-a-container (the SampleBot's FetchQuestItem in QuestsAct2.cs, KhalimPartQuest and Act3.FetchFrom in
// QuestsAct3.cs: FetchFrom below is the three merged) and the hand-written visit-every-preset loop (Terror's End's seals
// in QuestsAct4.cs: VisitAllPresets). Each step is the calls those quests made, in their order, with their reaches and
// waits; the other shapes are lifted the same way: Travel and the travel to town, Locate (the first of the classes the
// level places), ClearAround (walk up and fight round), Interact (the object clicked until something holds), PickUp,
// Transmute (TransmuteWillQuest: to town, the cube), KillBoss (ClearAreaQuest's boss: to where the level places it, the
// level explored until it is in sight, the fight), TakeObjectPortal (Act2.ToCanyon's portals), DeliverTo (Tools of the
// Trade's Charsi, ClearAreaQuest's giver) and the quest weapon worn for a moment (Wield, PutBackWeapon: Act3.WearWill and
// WearOldWeapon round the Compelling Orb). Departures from the copies, and why: one wording for the lines the copies
// worded each their own way ("<quest>: got the <item>."); the "At the <shown> (the map places a <placed>)." line only when
// the two differ; a failure is a NavigationStuckException (the copies' Stuck) unless FailingWith says otherwise (the Act 1
// quests stopped with BotStopped, an AutomationStoppedException). Tools of the Trade is on it since stage 54. Stage 64: the
// steps are asynchronous (a step is a Func<CancellationToken, Task>, the chain's RunAsync awaits each in turn, the clock's
// waits awaited with the same durations and names); a quest's own step (Do) and VisitAllPresets' atEach are awaited too.

/// <summary>How <see cref="QuestSteps.FetchFrom"/> reaches the container and waits for its item.</summary>
public sealed record FetchOptions
{
    /// <summary>Other object classes the level may place the container as (the Gidbinn's altar's decoy, the three Khalim chests).</summary>
    public IReadOnlyList<ObjectId> AlsoPlacedAs { get; init; } = [];

    /// <summary>How near to walk to it (8; Act3.FetchFrom walked to 6).</summary>
    public int ArriveWithin { get; init; } = 8;

    /// <summary>How far round it to fight before the click.</summary>
    public int ClearRadius { get; init; } = 25;

    /// <summary>
    /// What the container calls fought round it for up to a minute, picking up as they fall, until the item is carried
    /// (the Gidbinn's altar calls Flayers, one of whom drops the Gidbinn); otherwise a short wait, a fight within 15 and
    /// the pick-up.
    /// </summary>
    public bool FightWhatItCalls { get; init; }
}

/// <summary>How <see cref="QuestSteps.VisitAllPresets"/> goes round the objects.</summary>
public sealed record VisitOptions
{
    /// <summary>How near to walk to each.</summary>
    public int ArriveWithin { get; init; } = 6;

    /// <summary>How far round each to fight.</summary>
    public int ClearRadius { get; init; } = 30;

    /// <summary>Each clicked until it is open (its mode no longer idle); false to only go there.</summary>
    public bool Operate { get; init; } = true;

    /// <summary>
    /// Non-null when each calls a boss (Diablo's seals): given where the object is, where what it calls comes out. Every
    /// monster about both is then killed before it is opened (<see cref="QuestServices.ClearBeforeCallingAsync"/>).
    /// </summary>
    public Func<Point, IReadOnlyList<Point>>? CallsABossAt { get; init; }
}

/// <summary>
/// A quest's steps in a chain, run in order by <see cref="RunAsync"/> (from <see cref="QuestContext.Steps"/>): each method adds
/// a step and returns the chain.
/// </summary>
public sealed partial class QuestSteps
{
    private static readonly TimeSpan CalledWait = TimeSpan.FromMilliseconds(800);
    private static readonly TimeSpan CalledFor = TimeSpan.FromSeconds(60);

    private readonly QuestServices _bot;
    private readonly IGameClock _clock;
    private readonly EquipmentService? _equipment;
    private readonly ILogger _logger;
    private readonly string _name;
    private readonly List<Routine> _steps = [];
    private Func<string, Exception> _fail = reason => new NavigationStuckException(reason);

    // What Locate found (the classes asked for, the one the level places and where), and whether ClearAround went there.
    private (ObjectId[] Classes, ObjectId Placed, Point Spot)? _located;
    private bool _cleared;
    private WieldScope? _wield;

    /// <summary>A chain of steps taken with <paramref name="services"/>, its lines starting with <paramref name="name"/>.</summary>
    public QuestSteps(QuestServices services, string name)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(name);
        (_bot, _clock, _equipment, _logger, _name) = (services, services.Clock, services.Equipment, services.Logger, name);
    }

    /// <summary>How many steps are in the chain.</summary>
    public int Count => _steps.Count;

    /// <summary>A step's failure thrown as <paramref name="failure"/> makes it (a NavigationStuckException otherwise).</summary>
    public QuestSteps FailingWith(Func<string, Exception> failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        _fail = failure;
        return this;
    }

    /// <summary>To <paramref name="area"/> (waypoint, warps or walking), fighting on the way.</summary>
    public QuestSteps Travel(AreaId area) => Add(QuestServices.Later(() => _bot.Travel(area)));

    /// <summary>To the town of the act she is in.</summary>
    public QuestSteps TravelToTown() => Add(QuestServices.Later(() => _bot.Travel(_bot.Town)));

    /// <summary>
    /// Where the level she is in places <paramref name="objectClass"/> (or the first of <paramref name="others"/> it
    /// places instead): the target of the steps that follow. Fails when it places none.
    /// </summary>
    public QuestSteps Locate(ObjectId objectClass, params ObjectId[] others) => Do(() => DoLocate([objectClass, .. others]));

    /// <summary>Walks up to what <see cref="Locate"/> found (within <paramref name="arriveWithin"/>) and fights within <paramref name="radius"/> of it.</summary>
    public QuestSteps ClearAroundLocated(int radius = 25, int arriveWithin = 8) => Add(ct => DoClearAround(radius, arriveWithin, ct));

    /// <summary><see cref="Locate"/> <paramref name="objectClass"/>, then <see cref="ClearAroundLocated"/> it.</summary>
    public QuestSteps ClearAround(ObjectId objectClass, int radius = 25, int arriveWithin = 8) =>
        Locate(objectClass).ClearAroundLocated(radius, arriveWithin);

    /// <summary>
    /// What <see cref="Locate"/> found clicked until <paramref name="until"/> holds (once, when it is null); with
    /// <paramref name="failure"/>, a click that did not make it hold fails with that reason.
    /// </summary>
    public QuestSteps InteractWithLocated(Func<bool>? until = null, string? failure = null) =>
        Add(ct => DoInteract(Shown(), until, failure, ct));

    /// <summary>The nearest <paramref name="objectClass"/> clicked until <paramref name="until"/> holds; see <see cref="InteractWithLocated"/>.</summary>
    public QuestSteps Interact(ObjectId objectClass, Func<bool>? until = null, string? failure = null) =>
        Add(ct => DoInteract(objectClass, until, failure, ct));

    /// <summary>Picks up what is worth it (the quest items kept among it) within <paramref name="range"/>.</summary>
    public QuestSteps PickUp(int range = 15) => Add(_bot.PickUp(range));

    /// <summary>
    /// A quest item from a container (the Horadric Cube's chest, the Staff of Kings' chest, the Tainted Sun altar, a Khalim
    /// chest, Lam Esen's tome, the Gidbinn's altar): the item kept; the container located, walked up to and fought round
    /// (unless <see cref="ClearAroundLocated"/> just did); clicked until the item drops; what guards or answers it
    /// fought; the item picked up. Fails when it is not carried then.
    /// </summary>
    public QuestSteps FetchFrom(ObjectId container, ItemId item, FetchOptions? options = null)
    {
        var o = options ?? new FetchOptions();
        return Add(ct => DoFetchFrom(container, item, o, ct));
    }

    /// <summary>
    /// Each of <paramref name="objects"/> the level places, nearest first from where she stands: walked up to, fought
    /// round, clicked until open (<see cref="VisitOptions.Operate"/>), then <paramref name="atEach"/> (the seal's bosses).
    /// Fails when the level places none.
    /// </summary>
    public QuestSteps VisitAllPresets(IReadOnlyList<ObjectId> objects, Func<ObjectId, CancellationToken, Task>? atEach = null, VisitOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(objects);
        var o = options ?? new VisitOptions();
        return Add(ct => DoVisitAllPresets(objects, atEach, o, ct));
    }

    /// <summary>In town, <paramref name="inputs"/> transmuted in the Horadric Cube into <paramref name="output"/>. Fails when it is not carried then.</summary>
    public QuestSteps Transmute(IReadOnlyList<ItemId> inputs, ItemId output)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        return Add(ct => DoTransmute(inputs, output, ct));
    }

    /// <summary>In town, <paramref name="recipe"/> transmuted (Khalim's Will, the Horadric Staff).</summary>
    public QuestSteps Transmute(CubeRecipe recipe)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        return Transmute(recipe.Inputs, recipe.Output);
    }

    /// <summary>
    /// <paramref name="boss"/> found and fought until dead: straight to where the level places it (by teleport past the
    /// packs), else the level explored until it is in sight. With <paramref name="required"/>, fails when it is still
    /// alive after the fight.
    /// </summary>
    public QuestSteps KillBoss(MonsterId boss, string? name = null, bool required = false) =>
        Add(ct => DoKillBoss(boss, name ?? _bot.NameOf(boss), required, ct));

    /// <summary>
    /// Into <paramref name="to"/> through the object portal <paramref name="portal"/> (the Arcane Sanctuary's, Horazon's
    /// Journal's red one), walked up to where the level places it; its waypoint taken on arrival with
    /// <paramref name="takeWaypoint"/>. Nothing when she is already there. Fails when the portal did not take her.
    /// </summary>
    public QuestSteps TakeObjectPortal(ObjectId portal, AreaId to, bool takeWaypoint = false) =>
        Add(ct => DoTakeObjectPortal(portal, to, takeWaypoint, ct));

    /// <summary>
    /// To <paramref name="npc"/>'s town and a talk with them through <paramref name="speech"/> seconds of speech (a quest
    /// item handed over, the quest log moved on); <paramref name="done"/>, when given, says whether it did.
    /// </summary>
    public QuestSteps DeliverTo(MonsterId npc, int speech = 2, Func<bool>? done = null) => Add(ct => DoDeliverTo(npc, speech, done, ct));

    /// <summary>
    /// <paramref name="item"/> (Khalim's Will, the Hellforge Hammer) worn in the weapon slot until <see cref="PutBackWeapon"/>
    /// or the end of the chain. An interrupt leaves it worn, the old weapon's id kept for <see cref="EquipmentService.PutBackAsync"/>.
    /// </summary>
    public QuestSteps Wield(ItemId item) => Add($"wielding the {_bot.NameOf(item)}", async ct =>
    {
        var equipment = _equipment ?? throw new InvalidOperationException("Wield needs the QuestServices' EquipmentService.");
        if (_wield is { } worn)
            await worn.DisposeAsync().ConfigureAwait(false);
        _wield = await equipment.WieldAsync(item, ct).ConfigureAwait(false);
    });

    /// <summary>The weapon a <see cref="Wield"/> replaced worn again.</summary>
    public QuestSteps PutBackWeapon() => Add("her own weapon back", async _ =>
    {
        if (_wield is { } worn)
            await worn.DisposeAsync().ConfigureAwait(false);
        _wield = null;
    });

    /// <summary>A step of the quest's own, which waits on nothing.</summary>
    public QuestSteps Do(Action step)
    {
        ArgumentNullException.ThrowIfNull(step);
        return Add("", _ =>
        {
            step();
            return Task.CompletedTask;
        });
    }

    /// <summary>A step of the quest's own, awaited.</summary>
    public QuestSteps Do(Func<CancellationToken, Task> step)
    {
        ArgumentNullException.ThrowIfNull(step);
        return Add("", step);
    }

    /// <summary>A quest's own step as a routine (its marks shown, its walks and fights nested), when the chain reaches it.</summary>
    public QuestSteps Do(Routine step)
    {
        ArgumentNullException.ThrowIfNull(step);
        return Add(step);
    }

    /// <summary>A line in the log, when the chain reaches it.</summary>
    public QuestSteps Say(string line) => Do(() => Log(_logger, line));

    /// <summary>A screenshot for the trail, named <paramref name="moment"/>, when the chain reaches it.</summary>
    public QuestSteps Proof(string moment) => Do(() => _bot.Proof(moment));

    /// <summary>
    /// Runs the steps in order, each awaited. A step that throws ends the chain there (a quest weapon then stays worn, for
    /// <see cref="EquipmentService.PutBackAsync"/>); once they all went through, a weapon still wielded is put back.
    /// </summary>
    public Task RunAsync(CancellationToken cancellationToken = default) => _bot.Runner.RunAsync(Run(), cancellationToken: cancellationToken);

    /// <summary>
    /// The chain as one routine (docs/architecture/supervisor.md 7.4): each step nested in turn, what it does (the journey,
    /// the walk, the fights, the clicks, the talks) shown under the quest's task; then a weapon still wielded put back.
    /// </summary>
    public Routine Run() => RunCore;

    private async IAsyncEnumerable<RoutineMark> RunCore([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var step in _steps)
        {
            await foreach (var mark in step(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }

        if (_wield is { } worn)
            await worn.DisposeAsync().ConfigureAwait(false);
        _wield = null;
    }

    private QuestSteps Add(Routine step)
    {
        _steps.Add(step);
        return this;
    }

    // A leaf of the chain: one step with its words (none: the step before it still tells what she does).
    private QuestSteps Add(string doing, Func<CancellationToken, Task> step) => Add(Routines.Do(doing, step));

    private Exception Fail(string reason) => _fail(reason);

    private (ObjectId[] Classes, ObjectId Placed, Point Spot) Located() =>
        _located ?? throw new InvalidOperationException("Locate (or FetchFrom) first: no object to go to.");

    private void DoLocate(ObjectId[] classes)
    {
        // (The level may place another class of it: the Flayer Jungle's map has the Gidbinn's altar as its "decoy", 252.)
        var (placed, spot) = classes.Select(c => (Class: c, Spot: _bot.PresetPosition(c))).FirstOrDefault(c => c.Spot is not null);
        if (spot is not { } at)
            throw Fail($"{_bot.ReadPlayer()?.Area.ToString() ?? "This level"} has no {classes[0]}.");
        _located = (classes, placed, at);
        _cleared = false;
    }

    private async IAsyncEnumerable<RoutineMark> DoClearAround(int radius, int arriveWithin, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var (_, placed, spot) = Located();
        await foreach (var mark in _bot.Walk(spot, arriveWithin, what: $"the {_bot.NameOf(placed)}")(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        await foreach (var mark in _bot.FightNearby(radius)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        _cleared = true;
    }

    private async IAsyncEnumerable<RoutineMark> DoInteract(ObjectId objectClass, Func<bool>? until, string? failure, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var used = new StrongBox<bool>();
        await foreach (var mark in _bot.UseObject(objectClass, used, until)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        if (!used.Value && failure is not null)
            throw Fail(failure);
    }

    // Whichever of the located classes the game shows there (the decoy preset may be made the real one), nearest to her.
    private ObjectId Shown()
    {
        var (classes, placed, _) = Located();
        var player = _bot.Player();
        return _bot.ReadObjects().Where(o => classes.Contains(o.Class)).MinBy(o => player.Position.DistanceTo(o.Position))?.Class ?? placed;
    }

    private async IAsyncEnumerable<RoutineMark> DoFetchFrom(ObjectId container, ItemId item, FetchOptions o, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        _bot.KeepQuestItem(item);
        ObjectId[] classes = [container, .. o.AlsoPlacedAs];
        if (_located is not { } located || !located.Classes.Intersect(classes).Any() || !_cleared)
        {
            DoLocate(classes);
            Log(_logger, $"{_name}: the {item} from the {Located().Placed} in {_bot.ReadPlayer()?.Area.ToString() ?? "this level"}.");
            await foreach (var mark in DoClearAround(o.ClearRadius, o.ArriveWithin, cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }

        var placed = Located().Placed;
        var shown = Shown();
        if (shown != placed)
            Log(_logger, $"At the {shown} (the map places a {placed}).");
        _bot.Proof($"at the {shown}");
        bool Dropped() => _bot.ReadItems().Any(i => i.Class == item);
        if (!Dropped())
        {
            await foreach (var mark in _bot.UseObject(shown, new StrongBox<bool>(), until: Dropped)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }
        if (o.FightWhatItCalls)
        {
            // What the container calls (the Gidbinn's altar: Flayers, one of them a unique that drops the Gidbinn near it)
            // fought round it for up to a minute, picking up as they fall, until the item is carried.
            var until = _clock.Time.GetUtcNow() + CalledFor;
            var quiet = 0;
            while (!_bot.HasItem(item) && _clock.Time.GetUtcNow() < until && quiet < 3)
            {
                // (The pace of the rounds, ended the moment the item is about, lying or carried: it is carried only once the
                // pick-up below took it, so a wait for it carried always ran out, 805 ms at Lam Esen's tome, 17 December 2026.)
                await _clock.UntilAsync(() => _bot.HasItem(item) || Dropped(), CalledWait, "QuestSteps.FetchFrom", cancellationToken).ConfigureAwait(false);
                var here = _bot.Player().Position;
                var near = _bot.ReadMonsters().Count(m => m.IsEnemy && here.DistanceTo(m.Position) <= 30);
                quiet = near == 0 ? quiet + 1 : 0;
                await foreach (var mark in _bot.FightNearby(30)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
                await foreach (var mark in _bot.PickUp(30)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
            }
        }
        else
        {
            // (The item falls out of the container: picked up once it lies. 1.3 s were lost at Khalim's chest, 13:24.)
            await _bot.UntilLandedAsync(cancellationToken).ConfigureAwait(false);
            await foreach (var mark in _bot.FightNearby(15)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            await foreach (var mark in _bot.PickUp(15)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }

        if (!_bot.HasItem(item))
            throw Fail($"No {item} after the {shown}.");
        Log(_logger, $"{_name}: got the {item}.");
        _bot.Proof($"got the {item}");
    }

    private async IAsyncEnumerable<RoutineMark> DoVisitAllPresets(IReadOnlyList<ObjectId> objects, Func<ObjectId, CancellationToken, Task>? atEach, VisitOptions o,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var left = objects.Select(s => (Object: s, Spot: _bot.PresetPosition(s))).Where(s => s.Spot is not null)
            .Select(s => (s.Object, Spot: s.Spot!.Value)).ToList();
        if (left.Count == 0)
            throw Fail($"{_bot.ReadPlayer()?.Area.ToString() ?? "This level"} places no {string.Join(" or ", objects.Distinct())}.");
        while (left.Count > 0)
        {
            var here = _bot.Player().Position;
            var next = left.MinBy(s => here.DistanceTo(s.Spot));
            left.Remove(next);
            Log(_logger, $"{_name}: to {next.Object}.");
            await foreach (var mark in _bot.Walk(next.Spot, o.ArriveWithin, what: $"the {_bot.NameOf(next.Object)}")(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            await foreach (var mark in _bot.FightNearby(o.ClearRadius)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            // (Not in sight at all is not open: "All" over none said every seal was, and one never clicked held Diablo back, the
            // Grand Vizier never called. Run 2793.)
            bool Seen() => _bot.ReadObjects().Any(x => x.Class == next.Object);
            bool Idle() => !Seen() || _bot.ReadObjects().Any(x => x.Class == next.Object && x.Mode == 0);
            if (o.Operate && o.CallsABossAt is { } calls && Idle())
            {
                yield return new RoutineMark($"clearing round the {_bot.NameOf(next.Object)} before it calls its boss");
                await foreach (var mark in _bot.ClearBeforeCalling([next.Spot, .. calls(next.Spot)], new StrongBox<bool>())(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
            }
            if (o.Operate)
            {
                // (Open once no object of its class in sight is idle.)
                bool Opened() => Seen() && _bot.ReadObjects().Where(x => x.Class == next.Object).All(x => x.Mode != 0);
                if (!Opened())
                {
                    await foreach (var mark in _bot.UseObject(next.Object, new StrongBox<bool>(), until: Opened)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                        yield return mark;
                }
                Log(_logger, Opened() ? $"{next.Object} is open." : $"{next.Object} did not open"
                    + $" (in sight: {string.Join(", ", _bot.ReadObjects().Where(x => x.Class == next.Object).Select(x => $"{x.Position.DistanceTo(_bot.Player().Position):F0} off, mode {x.Mode}").DefaultIfEmpty("none"))}).");
            }

            if (atEach is not null)
            {
                yield return new RoutineMark("");
                await atEach(next.Object, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async IAsyncEnumerable<RoutineMark> DoTransmute(IReadOnlyList<ItemId> inputs, ItemId output, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        Log(_logger, $"{_name}: {string.Join(", ", inputs.Distinct())} into the cube.");
        await foreach (var mark in _bot.Travel(_bot.Town)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        yield return new RoutineMark($"making the {_bot.NameOf(output)} in the cube");
        await _bot.TransmuteAsync(inputs, output, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!_bot.HasItem(output))
            throw Fail($"No {output} after the transmute.");
        Log(_logger, $"{output} is made.");
        _bot.Proof(output.ToString());
    }

    private async IAsyncEnumerable<RoutineMark> DoKillBoss(MonsterId boss, string name, bool required, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        bool IsBoss(Monster m) => m.IsEnemy && m.Class == boss;
        bool InSight() => _bot.ReadMonsters().Any(IsBoss);

        // Where the level places the boss (Izual): straight there, by teleport past the packs, not room by room.
        if (!InSight() && _bot.PresetMonster(boss) is { } lair)
        {
            Log(_logger, $"{name} is placed at {lair}: going there.");
            await foreach (var mark in _bot.GoTo(lair, arriveWithin: 20, name, until: InSight)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }

        if (!InSight())
        {
            await foreach (var mark in _bot.Explore(until: InSight)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }

        var killed = new StrongBox<bool>();
        await foreach (var mark in _bot.KillBoss(IsBoss, name, killed)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        if (killed.Value)
            yield break;
        if (required)
        {
            throw Fail($"{name} is not killed: still alive, or not found.");
        }
        else
        {
            Log(_logger, $"{name} not killed.");
        }
    }

    private async IAsyncEnumerable<RoutineMark> DoTakeObjectPortal(ObjectId portal, AreaId to, bool takeWaypoint, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        bool There() => _bot.ReadPlayer()?.Area == to;
        if (There())
            yield break;
        if (_bot.PresetPosition(portal) is { } spot)
        {
            await foreach (var mark in _bot.Walk(spot, arriveWithin: 6, what: $"the {_bot.NameOf(portal)} to {_bot.NameOf(to)}")(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }

        var used = new StrongBox<bool>();
        await foreach (var mark in _bot.UseObject(portal, used, until: There)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        if (!used.Value)
            throw Fail($"Could not take the {portal} to {to}.");
        await _bot.WaitForAreaAsync(to, seconds: 10, cancellationToken: cancellationToken).ConfigureAwait(false);
        // (A journey by portal is not by travelling, which takes waypoints on the way: the one by the landing is taken.)
        if (takeWaypoint)
        {
            yield return new RoutineMark("the waypoint by the landing");
            await foreach (var mark in _bot.ActivateWaypoint(new StrongBox<bool>())(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }
    }

    private async IAsyncEnumerable<RoutineMark> DoDeliverTo(MonsterId npc, int speech, Func<bool>? done, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        Log(_logger, $"{_name}: to {npc}.");
        await foreach (var mark in _bot.Travel(TownNpcs.NpcTown(npc) ?? _bot.Town)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        await foreach (var mark in _bot.TalkTo(npc, new StrongBox<bool>(), speech)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        _bot.Proof($"talked to {npc}");
        if (done is not null && !done())
            Log(_logger, $"{_name}: the quest log has not moved on.");
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    internal static partial void Log(ILogger logger, string line);
}
