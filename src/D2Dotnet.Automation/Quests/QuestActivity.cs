using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Quests;

// Stage 53 of docs/architecture.md, section 4.3: the quest as an activity, by template method. The SampleBot's IQuest
// (Quests.cs) had an Id, a MinimumLevel, IsDone, RewardGivers, Title and Run, and each quest added its quest items to
// bot.QuestItems at the start of Run; QuestActivity keeps the same defaults (level 1, no reward givers, done once the quest
// log says the goal is met as ClearAreaQuest asked it) and does the quest items itself before the quest's own steps.
// Departures from section 4.3's sketch, and why: the context carries no token (RunQuestAsync takes it beside the context);
// asynchronous since stage 64 (RunAsync, RunQuestAsync), as IActivity is;
// the context carries the steps' services through QuestServices (the ILegacyQuestSteps seam, the clock, the equipment)
// until the GameAgent of stage 59 is its Agent. Act 1's quests are on it since stage 54 (Quests.Act1). Stage 69 (step 15):
// QuestServices holds the library's roles in the seam's place.

/// <summary>
/// What a quest's steps are taken with (section 4.3's one parameter object): her and the game's reads, the travel, the
/// walk, the level explored, the fights, the objects and the NPCs, the pick-up, the waypoint taken, the cube, the trail,
/// the clock and the quest weapons. Each step is also a member here, the call the old quests made, over its role.
/// </summary>
// Stage 69 (step 15): the ILegacyQuestSteps seam is retired; the roles it forwarded to are held here, and each of its
// members is one line over them, by the same name (the quests' bodies keep their calls, Services.Bot.X became Services.X).
public sealed class QuestServices
{
    private readonly GameReader _reader;

    /// <summary>The quests' services.</summary>
    /// <param name="reader">The game's reads without a safe point (her, the items, the objects, the monsters, the quest log).</param>
    /// <param name="player">Her, read afresh at a safe point (the heartbeat's guards run).</param>
    /// <param name="traveler">The travel to a level and to a spot as a traveller, and the act's town.</param>
    /// <param name="walker">The walk with the fight on the way.</param>
    /// <param name="grid">The walkable grid of her level.</param>
    /// <param name="explorer">The level explored.</param>
    /// <param name="fight">The monsters about her fought (the AreaClearer's).</param>
    /// <param name="bosses">A boss fought until dead.</param>
    /// <param name="objects">An object clicked (the ObjectInteractor's).</param>
    /// <param name="presets">Where the levels place objects and monsters (the act's map).</param>
    /// <param name="loot">The pick-up and the quest items kept (the LootCollector's).</param>
    /// <param name="carried">What she carries (the InventoryKeeper's).</param>
    /// <param name="npcs">An NPC talked to.</param>
    /// <param name="transitions">The wait for her to be in a level.</param>
    /// <param name="waypoints">The waypoint where she stands taken.</param>
    /// <param name="cube">The Horadric Cube's transmute.</param>
    /// <param name="proof">The trail's screenshots.</param>
    /// <param name="clock">The one wait.</param>
    /// <param name="equipment">Quest weapons worn for a moment; null when the quests need none.</param>
    /// <param name="logger">Where the quests' lines go.</param>
    public QuestServices(GameReader reader, HeartbeatPlayer player, ITraveler traveler, IWalker walker, IPlayerGrid grid, ILevelExplorer explorer,
        INearbyFight fight, IBossFight bosses, IObjectUse objects, ILevelPresets presets, IQuestLoot loot, ICarriedItems carried, INpcTalk npcs,
        IAreaTransitionWaiter transitions, IWaypointActivation waypoints, ITransmuter cube, ProofTrail proof, IGameClock clock,
        EquipmentService? equipment = null, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(traveler);
        ArgumentNullException.ThrowIfNull(walker);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(explorer);
        ArgumentNullException.ThrowIfNull(fight);
        ArgumentNullException.ThrowIfNull(bosses);
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(presets);
        ArgumentNullException.ThrowIfNull(loot);
        ArgumentNullException.ThrowIfNull(carried);
        ArgumentNullException.ThrowIfNull(npcs);
        ArgumentNullException.ThrowIfNull(transitions);
        ArgumentNullException.ThrowIfNull(waypoints);
        ArgumentNullException.ThrowIfNull(cube);
        ArgumentNullException.ThrowIfNull(proof);
        ArgumentNullException.ThrowIfNull(clock);
        _reader = reader;
        (PlayerRead, Traveler, Walker, Grid, Explorer, Fight, Bosses, Objects) = (player, traveler, walker, grid, explorer, fight, bosses, objects);
        (Presets, Loot, Carried, Npcs, Transitions, Waypoints, Cube, Trail) = (presets, loot, carried, npcs, transitions, waypoints, cube, proof);
        (Clock, Equipment) = (clock, equipment);
        Logger = logger ?? NullLogger.Instance;
    }

    /// <summary>Her, read afresh at a safe point.</summary>
    public HeartbeatPlayer PlayerRead { get; }

    /// <summary>The travel (to a level, to a spot as a traveller) and the act's town.</summary>
    public ITraveler Traveler { get; }

    /// <summary>The walk with the fight on the way.</summary>
    public IWalker Walker { get; }

    /// <summary>The walkable grid of her level.</summary>
    public IPlayerGrid Grid { get; }

    /// <summary>The level explored.</summary>
    public ILevelExplorer Explorer { get; }

    /// <summary>The monsters about her fought.</summary>
    public INearbyFight Fight { get; }

    /// <summary>A boss fought until dead.</summary>
    public IBossFight Bosses { get; }

    /// <summary>An object clicked.</summary>
    public IObjectUse Objects { get; }

    /// <summary>Where the levels place objects and monsters.</summary>
    public ILevelPresets Presets { get; }

    /// <summary>The pick-up and the quest items kept.</summary>
    public IQuestLoot Loot { get; }

    /// <summary>What she carries.</summary>
    public ICarriedItems Carried { get; }

    /// <summary>An NPC talked to.</summary>
    public INpcTalk Npcs { get; }

    /// <summary>The wait for her to be in a level.</summary>
    public IAreaTransitionWaiter Transitions { get; }

    /// <summary>The waypoint where she stands taken.</summary>
    public IWaypointActivation Waypoints { get; }

    /// <summary>The Horadric Cube's transmute.</summary>
    public ITransmuter Cube { get; }

    /// <summary>The trail's screenshots.</summary>
    public ProofTrail Trail { get; }

    /// <summary>The one wait.</summary>
    public IGameClock Clock { get; }

    /// <summary>Quest weapons worn for a moment; null when the quests need none.</summary>
    public EquipmentService? Equipment { get; }

    /// <summary>Where the quests' lines go.</summary>
    public ILogger Logger { get; }

    // ---- The steps, each the call the old quests made (the seam's members, as the bot answered them) ----

    /// <summary>The town of the act she is in.</summary>
    public AreaId Town => Traveler.Town;

    /// <summary>Her, read anew (a safe point: the heartbeat's guards run).</summary>
    public MainPlayer Player() => PlayerRead.Player();

    /// <summary>Her as the memory has it (no safe point), or null when she is not read.</summary>
    public MainPlayer? ReadPlayer() => _reader.ReadMainPlayer();

    /// <summary>Every item the game knows of (carried, worn, on the cursor and on the ground; no safe point).</summary>
    public IReadOnlyList<Item> ReadItems() => _reader.ReadInventory().Items;

    /// <summary>The objects about her (no safe point).</summary>
    public IReadOnlyList<GameObject> ReadObjects() => _reader.ReadObjects();

    /// <summary>The monsters about her (no safe point).</summary>
    public IReadOnlyList<Monster> ReadMonsters() => _reader.ReadMonsters();

    /// <summary>What the quest log says of <paramref name="quest"/> (none when it says nothing).</summary>
    public QuestStatus QuestState(QuestId quest) => _reader.ReadQuests().GetValueOrDefault(quest);

    /// <summary>Travels to <paramref name="area"/> (waypoint, warps or walking), fighting on the way.</summary>
    public Task TravelToAsync(AreaId area, CancellationToken cancellationToken = default) => Traveler.TravelToAsync(area, cancellationToken: cancellationToken);

    /// <summary>Where the level she is in (or <paramref name="area"/>) places an object of <paramref name="objectClass"/>, or null.</summary>
    public Point? PresetPosition(ObjectId objectClass, AreaId? area = null) => Presets.PresetPosition(area ?? Player().Area, objectClass);

    /// <summary>Where the level she is in places <paramref name="monster"/>, or null.</summary>
    public Point? PresetMonster(MonsterId monster) => Presets.PresetMonster(Player().Area, monster);

    /// <summary>Walks to <paramref name="target"/>, fighting on the way, until within <paramref name="arriveWithin"/> or <paramref name="until"/> holds.</summary>
    public Task WalkToAsync(Point target, int arriveWithin, Func<bool>? until = null, CancellationToken cancellationToken = default) =>
        Walker.WalkToAsync(Grid.GridHere(), target, arriveWithin, fight: true, until, cancellationToken: cancellationToken);

    /// <summary>Goes to <paramref name="target"/> as a traveller (by teleport past the packs), until within <paramref name="arriveWithin"/> or <paramref name="until"/> holds.</summary>
    public Task GoToAsync(Point target, int arriveWithin, Func<bool>? until = null, CancellationToken cancellationToken = default) =>
        Traveler.GoToAsync(target, arriveWithin, until, cancellationToken);

    /// <summary>Explores the level she is in, until <paramref name="until"/> holds or it is all seen.</summary>
    public Task ExploreLevelAsync(Func<bool>? until = null, CancellationToken cancellationToken = default) => Explorer.ExploreAsync(until, cancellationToken);

    /// <summary>Fights the monsters within <paramref name="range"/> of her.</summary>
    public Task FightNearbyAsync(int range, CancellationToken cancellationToken = default) => Fight.FightNearbyAsync(range, cancellationToken: cancellationToken);

    /// <summary>Fights the monster <paramref name="isBoss"/> picks until it is dead; false when it is still alive or never seen.</summary>
    public Task<bool> FightBossAsync(Func<Monster, bool> isBoss, string name, CancellationToken cancellationToken = default) => Bosses.FightAsync(isBoss, name, cancellationToken);

    /// <summary>Clicks the nearest object of <paramref name="objectClass"/> until <paramref name="until"/> holds; false when it never did.</summary>
    public Task<bool> UseObjectAsync(ObjectId objectClass, Func<bool>? until = null, CancellationToken cancellationToken = default) =>
        Objects.UseObjectAsync(objectClass, until, cancellationToken: cancellationToken);

    /// <summary>Picks up what is worth it (the quest items kept among it) within <paramref name="range"/>.</summary>
    public Task PickUpNearbyAsync(int range, CancellationToken cancellationToken = default) => Loot.PickUpNearbyAsync(range, cancellationToken);

    /// <summary>True when an item of <paramref name="item"/>'s class is carried, worn or on the cursor.</summary>
    public bool HasItem(ItemId item) => Carried.HasItem(item);

    /// <summary>Keeps <paramref name="item"/> as a quest item: picked up wherever it lies, never sold or dropped.</summary>
    public void KeepQuestItem(ItemId item) => Loot.KeepQuestItem(item);

    /// <summary>Walks up to <paramref name="npc"/> and talks to them, sitting through <paramref name="speech"/> seconds of speech; false when no dialog opened.</summary>
    public Task<bool> TalkToAsync(MonsterId npc, int speech, CancellationToken cancellationToken = default) => Npcs.TalkToAsync(npc, speech, cancellationToken);

    /// <summary>Waits up to <paramref name="seconds"/> for her to be in <paramref name="area"/>; false when she is not.</summary>
    public Task<bool> WaitForAreaAsync(AreaId area, int seconds, CancellationToken cancellationToken = default) =>
        Transitions.WaitForAreaAsync(area, seconds, cancellationToken);

    /// <summary>The waypoint where she stands taken (activated), when there is one.</summary>
    public Task ActivateWaypointHereAsync(CancellationToken cancellationToken = default) => Waypoints.ActivateWaypointHereAsync(cancellationToken);

    /// <summary>The items of <paramref name="inputs"/> (from the inventory) transmuted in the Horadric Cube into <paramref name="output"/>, which ends in the inventory.</summary>
    public Task TransmuteAsync(IReadOnlyList<ItemId> inputs, ItemId output, CancellationToken cancellationToken = default) =>
        Cube.TransmuteAsync(inputs, output, cancellationToken: cancellationToken);

    /// <summary>A screenshot of the moment for the trail, named <paramref name="moment"/>.</summary>
    public void Proof(string moment) => Trail.Proof(moment);
}

/// <summary>A quest's run: the quest, the activity's context and the steps.</summary>
public sealed class QuestContext
{
    private readonly QuestServices _services;

    internal QuestContext(QuestActivity activity, ActivityContext context, QuestServices services) =>
        (Activity, Context, _services) = (activity, context, services);

    /// <summary>The quest being run.</summary>
    public QuestActivity Activity { get; }

    /// <summary>The goal runner's context (the reporter).</summary>
    public ActivityContext Context { get; }

    /// <summary>The quest's id.</summary>
    public QuestId Quest => Activity.Quest;

    /// <summary>The quests' services, for what the shapes of <see cref="Steps"/> do not cover.</summary>
    public QuestServices Services => _services;

    /// <summary>A new chain of steps, run in order by <see cref="QuestSteps.RunAsync"/>; its lines start with the quest's log name.</summary>
    public QuestSteps Steps => new(_services, Activity.LogName);

    /// <summary>What the quest log says of the quest now.</summary>
    public QuestStatus Status => _services.QuestState(Quest);

    /// <summary>Writes <paramref name="line"/> to the log.</summary>
    public void Log(string line) => QuestSteps.Log(_services.Logger, line);
}

/// <summary>
/// A quest the goal runner can choose (template method): <see cref="RunAsync"/> keeps the quest's items, then runs
/// <see cref="RunQuestAsync"/>. A quest says which it is, its items and its steps; the rest has the old IQuest's defaults.
/// </summary>
public abstract class QuestActivity : IQuestActivity
{
    /// <summary>A quest whose steps are taken with <paramref name="services"/>.</summary>
    protected QuestActivity(QuestServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        Services = services;
    }

    /// <summary>What the steps are taken with.</summary>
    protected QuestServices Services { get; }

    /// <inheritdoc/>
    public abstract QuestId Quest { get; }

    /// <summary>The quest's name as the quest log shows it, for the panel.</summary>
    public virtual string Title => QuestTitles.Of(Quest);

    /// <summary>The quest's id, for the log's lines ("Trying Act1DenOfEvil again.").</summary>
    public virtual string LogName => Quest.ToString();

    /// <inheritdoc/>
    public virtual bool WaitsForGuideLevel => true;

    /// <inheritdoc/>
    public virtual IReadOnlyList<MonsterId> RewardGivers => [];

    /// <summary>The quest items it fetches or carries: picked up wherever they lie, never sold or dropped.</summary>
    protected virtual IReadOnlyList<ItemId> QuestItems => [];

    /// <inheritdoc/>
    public virtual int MinimumLevel(ActivityContext context) => 1;

    /// <inheritdoc/>
    public virtual Readiness Readiness(ActivityContext context) => Activities.Readiness.Ready;

    /// <summary>True once the quest log says the goal is met (only the reward, if any, is left).</summary>
    public virtual bool IsDone(ActivityContext context) => Services.QuestState(Quest).IsGoalMet();

    /// <summary>Keeps the quest's items, then runs its steps.</summary>
    public async Task RunAsync(ActivityContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        foreach (var item in QuestItems)
            Services.KeepQuestItem(item);
        await RunQuestAsync(new QuestContext(this, context, Services), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The quest's own steps. May throw an <see cref="AutomationInterruptedException"/>.</summary>
    protected abstract Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken);
}
