using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Automation.Quests;

// Stage 53 of the architecture's migration (.claude/rules/roles-and-registration.md): the common shapes of the quests, as a chain of steps. It replaces the three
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

    /// <summary>Run beside each one still shut, everything about it dead, right before it is opened; null: nothing.</summary>
    public Func<ObjectId, CancellationToken, Task>? BeforeOpening { get; init; }

    /// <summary>What the way to one, and the fights beside it, are left for: <see cref="WhenMet"/> is run, and the way gone on with; null: nothing.</summary>
    internal Func<bool>? StopsFor { get; init; }

    /// <summary>What is done about what <see cref="StopsFor"/> tells of; it must tell of it no longer in the end.</summary>
    internal Func<CancellationToken, Task>? WhenMet { get; init; }
}

/// <summary>
/// A quest's steps in a chain, run in order by <see cref="RunAsync"/> (from <see cref="QuestContext.Steps"/>): each method adds
/// a step and returns the chain.
/// </summary>
public sealed partial class QuestSteps
{
    private static readonly TimeSpan CalledWait = TimeSpan.FromMilliseconds(800);
    // With one within CalledNear the next round of the fight comes after this at the latest (a round that finds nothing to shoot at takes no time).
    private static readonly TimeSpan AmongThem = TimeSpan.FromMilliseconds(100);
    private const int CalledNear = 30;
    // How long what a container calls may take to come up: the Gidbinn's altar's Flayers are there some 8 s after it opens (nothing in the game's
    // memory tells of them before), and "nothing near" says nothing until then. Left 2.4 s after it opened, three times and out of the game,
    // each time just before they came: run3960 22:59:40-22:59:48, 23 December 2026.
    private static readonly TimeSpan CalledComeWithin = TimeSpan.FromSeconds(20);
    // How far off what it called is gone to: some four hops, the rooms the game keeps about a character.
    private const int CalledReach = 90;

    private static readonly TimeSpan CalledFor = TimeSpan.FromSeconds(60);

    private readonly QuestServices _bot;
    private readonly IGameClock _clock;
    private readonly EquipmentService? _equipment;
    private readonly ILogger _logger;
    private readonly string _name;
    private readonly List<Func<CancellationToken, Task>> _steps = [];
    private readonly StepScope _scope = new();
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
    public QuestSteps Travel(AreaId area) => Add(ct => _bot.TravelAsync(area, ct));

    /// <summary>To the town of the act the character is in.</summary>
    public QuestSteps TravelToTown() => Add(ct => _bot.TravelAsync(_bot.Town, ct));

    /// <summary>
    /// Where the level the character is in places <paramref name="objectClass"/> (or the first of <paramref name="others"/> it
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
    public QuestSteps PickUp(int range = 15) => Add(ct => _bot.PickUpAsync(range, ct));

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
    /// Each of <paramref name="objects"/> the level places, nearest first from where the character stands: walked up to, fought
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
    /// <paramref name="takeWaypoint"/>. Nothing when the character is already there. Fails when the portal did not take them.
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
    public QuestSteps PutBackWeapon() => Add("their own weapon back", async _ =>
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

    /// <summary>A step of the quest's own, awaited when the chain reaches it (its checkpoints shown, its walks and fights nested).</summary>
    public QuestSteps Do(Func<CancellationToken, Task> step)
    {
        ArgumentNullException.ThrowIfNull(step);
        return Add("", step);
    }

    /// <summary>A line in the log, when the chain reaches it.</summary>
    public QuestSteps Say(string line) => Do(() => Log(_logger, line));

    /// <summary>A screenshot for the trail, named <paramref name="moment"/>, when the chain reaches it.</summary>
    public QuestSteps Proof(string moment) => Do(() => _bot.Proof(moment));

    /// <summary>
    /// Runs the steps in order, each awaited. A step that throws ends the chain there (a quest weapon then stays worn, for
    /// <see cref="EquipmentService.PutBackAsync"/>); once they all went through, a weapon still wielded is put back.
    /// </summary>
    // (Each step nested in turn, what it does (the journey, the walk, the fights, the clicks, the talks) shown under the
    // quest's task: .claude/rules/flow-and-interrupts.md.)
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        foreach (var step in _steps)
            await step(cancellationToken).ConfigureAwait(false);

        if (_wield is { } worn)
            await worn.DisposeAsync().ConfigureAwait(false);
        _wield = null;
    }

    private QuestSteps Add(Func<CancellationToken, Task> step)
    {
        _steps.Add(step);
        return this;
    }

    // A leaf of the chain: one step with its words (none: the step before it still tells what the character does).
    private QuestSteps Add(string doing, Func<CancellationToken, Task> step) => Add(async ct =>
    {
        await _scope.MarkAsync(doing, ct).ConfigureAwait(false);
        await step(ct).ConfigureAwait(false);
    });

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

    private async Task DoClearAround(int radius, int arriveWithin, CancellationToken cancellationToken)
    {
        var (_, placed, spot) = Located();
        await _bot.WalkAsync(spot, arriveWithin, what: $"the {_bot.NameOf(placed)}", cancellationToken: cancellationToken).ConfigureAwait(false);
        await _bot.FightRoundObjectAsync(radius, cancellationToken).ConfigureAwait(false);
        _cleared = true;
    }

    private async Task DoInteract(ObjectId objectClass, Func<bool>? until, string? failure, CancellationToken cancellationToken)
    {
        bool used = default;
        used = await _bot.UseObjectAsync(objectClass, until, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!used && failure is not null)
            throw Fail(failure);
    }

    // Whichever of the located classes the game shows there (the decoy preset may be made the real one), nearest to them.
    private ObjectId Shown()
    {
        var (classes, placed, _) = Located();
        var player = _bot.Player();
        return _bot.ReadObjects().Where(o => classes.Contains(o.Class)).MinBy(o => player.Position.DistanceTo(o.Position))?.Class ?? placed;
    }

    private async Task DoFetchFrom(ObjectId container, ItemId item, FetchOptions o, CancellationToken cancellationToken)
    {
        _bot.KeepQuestItem(item);
        ObjectId[] classes = [container, .. o.AlsoPlacedAs];
        if (_located is not { } located || !located.Classes.Intersect(classes).Any() || !_cleared)
        {
            DoLocate(classes);
            Log(_logger, $"{_name}: the {item} from the {Located().Placed} in {_bot.ReadPlayer()?.Area.ToString() ?? "this level"}.");
            await _bot.RoomForAsync(item, cancellationToken).ConfigureAwait(false);
            await DoClearAround(o.ClearRadius, o.ArriveWithin, cancellationToken).ConfigureAwait(false);
        }

        var placed = Located().Placed;
        var shown = Shown();
        if (shown != placed)
            Log(_logger, $"At the {shown} (the map places a {placed}).");
        _bot.Proof($"at the {shown}");
        bool Dropped() => _bot.ReadItems().Any(i => i.Class == item);
        // (What calls monsters is done with once it opens: its item falls with one of them. The Gidbinn's altar, open after the first click, was
        // clicked six times more, 8 s, by every character; run3918 13:25:40, 23 December 2026.)
        bool Opened() => o.FightWhatItCalls && _bot.ReadObjects().Where(x => x.Class == shown).MinBy(x => _bot.Player().Position.DistanceTo(x.Position)) is { Mode: not 0 };
        // (What stands about before it opens: any enemy beside these afterwards is one it called, however far off it came up.)
        var before = Opened() ? [] : _bot.ReadMonsters().Select(m => m.Id).ToHashSet();
        if (!Dropped() && !Opened())
        {
            await _bot.UseObjectAsync(shown, until: () => Dropped() || Opened(), cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        if (o.FightWhatItCalls)
        {
            // What the container calls (the Gidbinn's altar: Flayers, one of them a unique that drops the Gidbinn near it)
            // fought round it for up to a minute, picking up as they fall, until the item is carried.
            var opened = _clock.Time.GetUtcNow();
            var until = opened + CalledFor;
            var come = opened + CalledComeWithin;
            var quiet = 0;
            var told = false;
            while (!_bot.HasItem(item) && _clock.Time.GetUtcNow() < until && (quiet < 3 || _clock.Time.GetUtcNow() < come))
            {
                // (The pace of the rounds, ended the moment the item is about, lying or carried: it is carried only once the
                // pick-up below took it, so a wait for it carried always ran out, 805 ms at Lam Esen's tome, 17 December 2026.)
                // (And the moment something is near enough to fight: stood out between two hops from 31 Soul Killers and Flayers, 0.8 s and more at a
                // time, from 78 % of their life to 39 %; run4208 02:29:44-02:29:48, 27 December 2026.)
                var round = _clock.Time.GetUtcNow();
                await _clock.UntilAsync(() => _bot.HasItem(item) || Dropped()
                    || (_clock.Time.GetUtcNow() - round >= AmongThem && _bot.Player().Position is var stands && _bot.ReadMonsters().Any(m => m.IsEnemy && m.Position.DistanceTo(stands) <= CalledNear)),
                    CalledWait, "QuestSteps.FetchFrom", cancellationToken).ConfigureAwait(false);
                await _bot.TakeAtTheirFeetAsync(item, cancellationToken).ConfigureAwait(false);
                if (_bot.HasItem(item))
                    break;
                var here = _bot.Player().Position;
                var enemies = _bot.ReadMonsters().Where(m => m.IsEnemy).ToList();
                // (They come up away from it, and may stand there: Ysmira waited out the 20 s at the altar with nothing within 30 steps, went to
                // town, and met them on the way back two or three hops short of it, numbered next after the last the jungle had made; run4025
                // 20:52:18-20:53:33, 24 December 2026. So they are gone to, by what is new since it opened.)
                var called = enemies.Where(m => !before.Contains(m.Id)).Select(m => here.DistanceTo(m.Position)).Where(d => d <= CalledReach)
                    .DefaultIfEmpty(0).Min();
                if (called > 0 && !told)
                {
                    told = true;
                    Log(_logger, $"{_name}: what the {shown} called is {called:0} off, {(_clock.Time.GetUtcNow() - opened).TotalSeconds:0.0} s after it opened.");
                }

                var reach = Math.Max(30, (int)Math.Ceiling(called));
                quiet = enemies.Any(m => here.DistanceTo(m.Position) <= reach) ? 0 : quiet + 1;
                await _bot.FightNearbyAsync(reach, cancellationToken: cancellationToken).ConfigureAwait(false);
                await _bot.PickUpAsync(30, cancellationToken: cancellationToken).ConfigureAwait(false);
            }
        }
        else
        {
            // (The item falls out of the container: picked up once it lies. 1.3 s were lost at Khalim's chest, 13:24.)
            await _bot.PickUpQuestItemAsync(item, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        if (!_bot.HasItem(item))
            throw Fail($"No {item} after the {shown}.");
        Log(_logger, $"{_name}: got the {item}.");
        _bot.Proof($"got the {item}");
    }

    private async Task DoVisitAllPresets(IReadOnlyList<ObjectId> objects, Func<ObjectId, CancellationToken, Task>? atEach, VisitOptions o,
        CancellationToken cancellationToken)
    {
        var left = objects.Select(s => (Object: s, Spot: _bot.PresetPosition(s))).Where(s => s.Spot is not null)
            .Select(s => (s.Object, Spot: s.Spot!.Value)).ToList();
        if (left.Count == 0)
            throw Fail($"{_bot.ReadPlayer()?.Area.ToString() ?? "This level"} places no {string.Join(" or ", objects.Distinct())}.");
        var level = _bot.Player().Area;
        var crossings = 0;
        while (left.Count > 0)
        {
            // (Over the level's edge on the way or in a fight there, after what lay there or away from a pack: the object is not there to
            // be seen. Back in, and to it again. Run3872, 20:51:47, 22 December 2026: gold at the Chaos Sanctuary's edge, "No
            // DiabloSeal3 in sight" in the River of Flame, and the quest's try was over. Looked at once, before the fights: driven over
            // it a second time by five Venom Lords, the seal was taken for visited, run3921 14:22:07-14:22:23, 23 December 2026.)
            if (_bot.Player().Area != level)
                await _bot.TravelAsync(level, cancellationToken).ConfigureAwait(false);
            var here = _bot.Player().Position;
            var next = left.MinBy(s => here.DistanceTo(s.Spot));
            left.Remove(next);
            Log(_logger, $"{_name}: to {next.Object}.");
            await _bot.WalkAsync(next.Spot, o.ArriveWithin, until: o.StopsFor, what: $"the {_bot.NameOf(next.Object)}", cancellationToken: cancellationToken).ConfigureAwait(false);
            if (OverTheEdge() || await MetAsync().ConfigureAwait(false))
                continue;
            await _bot.FightRoundObjectAsync(o.ClearRadius, cancellationToken).ConfigureAwait(false);
            if (OverTheEdge() || await MetAsync().ConfigureAwait(false))
                continue;
            // (Not in sight at all is not open: "All" over none said every seal was, and one never clicked held Diablo back, the
            // Grand Vizier never called. Run 2793.)
            bool Seen() => _bot.ReadObjects().Any(x => x.Class == next.Object);
            bool Idle() => !Seen() || _bot.ReadObjects().Any(x => x.Class == next.Object && x.Mode == 0);
            if (o.Operate && o.CallsABossAt is { } calls && Idle())
            {
                await _scope.MarkAsync($"clearing round the {_bot.NameOf(next.Object)} before it calls its boss", cancellationToken).ConfigureAwait(false);
                await _bot.ClearBeforeCallingAsync([next.Spot, .. calls(next.Spot)], _bot.NameOf(next.Object), cancellationToken: cancellationToken).ConfigureAwait(false);
                if (OverTheEdge() || await MetAsync().ConfigureAwait(false))
                    continue;
            }
            if (o.Operate)
            {
                // (Open once no object of its class in sight is idle.)
                bool Opened() => Seen() && _bot.ReadObjects().Where(x => x.Class == next.Object).All(x => x.Mode != 0);
                if (!Opened())
                {
                    if (o.BeforeOpening is { } ready)
                    {
                        await ready(next.Object, cancellationToken).ConfigureAwait(false);
                        // (Led its guards off to 28 away, the character was asked whether they were ready there; the way back among fourteen Doom Knights took 74 % of
                        // their life to 55 %, the seal was opened, and Lord De Seis's pack killed them 8 s later: run4060 05:11:41-05:11:51, 25 December 2026.)
                        for (var back = 0; back < MostWaysBack && _bot.Player().Position.DistanceTo(next.Spot) > o.ArriveWithin; back++)
                        {
                            await _bot.WalkAsync(next.Spot, o.ArriveWithin, what: $"the {_bot.NameOf(next.Object)}", cancellationToken: cancellationToken).ConfigureAwait(false);
                            await ready(next.Object, cancellationToken).ConfigureAwait(false);
                        }
                    }

                    await _bot.UseObjectAsync(next.Object, until: Opened, cancellationToken: cancellationToken).ConfigureAwait(false);
                }
                Log(_logger, Opened() ? $"{next.Object} is open." : $"{next.Object} did not open"
                    + $" (in sight: {string.Join(", ", _bot.ReadObjects().Where(x => x.Class == next.Object).Select(x => $"{x.Position.DistanceTo(_bot.Player().Position):F0} off, mode {x.Mode}").DefaultIfEmpty("none"))}).");
            }

            if (atEach is not null)
            {
                await _scope.MarkAsync("", cancellationToken).ConfigureAwait(false);
                await atEach(next.Object, cancellationToken).ConfigureAwait(false);
            }

            // Something the way is left for: seen to, and the object still to be visited.
            async Task<bool> MetAsync()
            {
                if (o.WhenMet is not { } see || o.StopsFor?.Invoke() != true)
                    return false;
                await see(cancellationToken).ConfigureAwait(false);
                left.Add(next);
                return true;
            }

            // On another level than the object's: it is still to be visited.
            bool OverTheEdge()
            {
                if (_bot.Player().Area == level)
                    return false;
                if (++crossings > MostCrossings)
                    throw Fail($"Driven out of {_bot.NameOf(level)} {crossings} times on the way to the {_bot.NameOf(next.Object)}.");
                Log(_logger, $"{_name}: over the edge into {_bot.NameOf(_bot.Player().Area)}: back for {next.Object}.");
                left.Add(next);
                return true;
            }
        }
    }

    // A round of visits' ways back over the level's edge, after which it is given up.
    private const int MostCrossings = 6;

    // How often the character goes back to an object and looks again whether they are ready for what it calls.
    private const int MostWaysBack = 3;

    private async Task DoTransmute(IReadOnlyList<ItemId> inputs, ItemId output, CancellationToken cancellationToken)
    {
        Log(_logger, $"{_name}: {string.Join(", ", inputs.Distinct())} into the cube.");
        await _bot.TravelAsync(_bot.Town, cancellationToken).ConfigureAwait(false);
        await _scope.MarkAsync($"making the {_bot.NameOf(output)} in the cube", cancellationToken).ConfigureAwait(false);
        await _bot.TransmuteAsync(inputs, output, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!_bot.HasItem(output))
            throw Fail($"No {output} after the transmute.");
        Log(_logger, $"{output} is made.");
        _bot.Proof(output.ToString());
    }

    private async Task DoKillBoss(MonsterId boss, string name, bool required, CancellationToken cancellationToken)
    {
        bool IsBoss(Monster m) => m.IsEnemy && m.Class == boss;
        bool InSight() => _bot.ReadMonsters().Any(IsBoss);

        // Where the level places the boss (Izual): straight there, by teleport past the packs, not room by room.
        if (!InSight() && _bot.PresetMonster(boss) is { } lair)
        {
            Log(_logger, $"{name} is placed at {lair}: going there.");
            await _bot.GoToAsync(lair, arriveWithin: 20, name, until: InSight, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        if (!InSight())
        {
            await _bot.ExploreAsync(until: InSight, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        bool killed = default;
        killed = await _bot.KillBossAsync(IsBoss, name, cancellationToken).ConfigureAwait(false);
        if (killed)
            return;
        if (required)
        {
            throw Fail($"{name} is not killed: still alive, or not found.");
        }
        else
        {
            Log(_logger, $"{name} not killed.");
        }
    }

    private async Task DoTakeObjectPortal(ObjectId portal, AreaId to, bool takeWaypoint, CancellationToken cancellationToken)
    {
        bool There() => _bot.ReadPlayer()?.Area == to;
        if (There())
            return;
        if (_bot.PresetPosition(portal) is { } spot)
        {
            await _bot.WalkAsync(spot, arriveWithin: 6, what: $"the {_bot.NameOf(portal)} to {_bot.NameOf(to)}", cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        bool used = default;
        used = await _bot.UseObjectAsync(portal, until: There, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!used)
            throw Fail($"Could not take the {portal} to {to}.");
        await _bot.WaitForAreaAsync(to, seconds: 10, cancellationToken: cancellationToken).ConfigureAwait(false);
        // (A journey by portal is not by travelling, which takes waypoints on the way: the one by the landing is taken.)
        if (takeWaypoint)
        {
            await _scope.MarkAsync("the waypoint by the landing", cancellationToken).ConfigureAwait(false);
            await _bot.ActivateWaypointAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task DoDeliverTo(MonsterId npc, int speech, Func<bool>? done, CancellationToken cancellationToken)
    {
        Log(_logger, $"{_name}: to {npc}.");
        await _bot.TravelAsync(TownNpcs.NpcTown(npc) ?? _bot.Town, cancellationToken).ConfigureAwait(false);
        await _bot.TalkToAsync(npc, speech, cancellationToken: cancellationToken).ConfigureAwait(false);
        _bot.Proof($"talked to {npc}");
        if (done is not null && !done())
            Log(_logger, $"{_name}: the quest log has not moved on.");
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    internal static partial void Log(ILogger logger, string line);
}
