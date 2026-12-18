using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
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
// the context carries the steps' services through QuestServices (the ILegacyQuestSteps seam then, the clock, the
// equipment). Act 1's quests are on it since stage 54 (Quests.Act1). Stage 69 (step 15):
// QuestServices holds the library's roles in the seam's place.

/// <summary>
/// What a quest's steps are taken with (section 4.3's one parameter object): her and the game's reads, the travel, the
/// walk, the level explored, the fights, the objects and the NPCs, the pick-up, the waypoint taken, the cube, the trail,
/// the clock and the quest weapons. Each step is also a member here, the call the old quests made, over its role.
/// </summary>
// Stage 69 (step 15): the ILegacyQuestSteps seam is retired; the roles it forwarded to are held here, and each of its
// members is one line over them, by the same name (the quests' bodies keep their calls, Services.Bot.X became Services.X).
// Step 16: so is the ILegacyActQuests seam, what the acts' quests borrowed beyond these, over the ActQuestRoles.
public sealed partial class QuestServices
{
    private readonly GameReader _reader;

    /// <summary>
    /// The quests taken up again although the quest log counts their goal met: the next act's guide would not take her on
    /// after it (Duriel killed, the goal's bit set, Tyrael and Jerhyn not talked to: Meshif would not sail, 17 December
    /// 2026). Not done until a try of theirs ends; then out of this set.
    /// </summary>
    public ISet<QuestId> Reopened { get; } = new HashSet<QuestId>();

    private QuestLogLines? _logLines;

    /// <summary>
    /// Shows line <paramref name="line"/> (from 1) of <paramref name="quest"/>'s quest log entry, in the game's words
    /// ("Kill Duriel."), under the quest on the panel until disposed; nothing where the game has no such line.
    /// </summary>
    public IDisposable ShowLogLine(QuestId quest, int line) =>
        line > 0 && (_logLines ??= new QuestLogLines(Data.Localization)).Line(quest, line) is { } text && Acts.Reporter is { } reporter
            ? reporter.Because($"“{text.TrimEnd('.')}”")
            : NoLine.Instance;

    private sealed class NoLine : IDisposable
    {
        public static NoLine Instance { get; } = new();

        public void Dispose()
        {
        }
    }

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
    /// <param name="acts">What the acts' quests ask beyond the steps every quest shares.</param>
    /// <param name="equipment">Quest weapons worn for a moment; null when the quests need none.</param>
    /// <param name="logger">Where the quests' lines go.</param>
    public QuestServices(GameReader reader, HeartbeatPlayer player, ITraveler traveler, IWalker walker, IPlayerGrid grid, ILevelExplorer explorer,
        INearbyFight fight, IBossFight bosses, IObjectUse objects, ILevelPresets presets, IQuestLoot loot, ICarriedItems carried, INpcTalk npcs,
        IAreaTransitionWaiter transitions, IWaypointActivation waypoints, ITransmuter cube, ProofTrail proof, IGameClock clock, ActQuestRoles acts,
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
        ArgumentNullException.ThrowIfNull(acts);
        _reader = reader;
        (PlayerRead, Traveler, Walker, Grid, Explorer, Fight, Bosses, Objects) = (player, traveler, walker, grid, explorer, fight, bosses, objects);
        (Presets, Loot, Carried, Npcs, Transitions, Waypoints, Cube, Trail) = (presets, loot, carried, npcs, transitions, waypoints, cube, proof);
        (Clock, Acts, Equipment) = (clock, acts, equipment);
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

    /// <summary>What the acts' quests ask beyond the steps every quest shares.</summary>
    public ActQuestRoles Acts { get; }

    /// <summary>Quest weapons worn for a moment; null when the quests need none.</summary>
    public EquipmentService? Equipment { get; }

    /// <summary>Where the quests' lines go.</summary>
    public ILogger Logger { get; }

    // ---- The steps, each the call the old quests made (were the seam's members, as the bot answered them) ----

    /// <summary>The town of the act she is in.</summary>
    public AreaId Town => Traveler.Town;

    /// <summary>Her, read anew (a safe point: the heartbeat's guards run).</summary>
    public MainPlayer Player() => PlayerRead.Player();

    /// <summary>Her as the memory has it (no safe point), or null when she is not read.</summary>
    public MainPlayer? ReadPlayer() => _reader.ReadMainPlayer();

    /// <summary>Every item the game knows of (carried, worn, on the cursor and on the ground; no safe point).</summary>
    public IReadOnlyList<Item> ReadItems() => _reader.ReadInventory().Items;

    /// <summary>
    /// Until the items dropping to the ground (out of a chest, a tree, an altar) lie there, to be picked up: the game's item
    /// mode (<see cref="Item.IsDropping"/>), a second at most.
    /// </summary>
    // (Half a second was waited for each, whether the item had landed or not: "an item falling is told from one lying by
    // nothing the reader has"; the game's mode 5 tells it. The second caps a drop the game never ends, which it says by
    // nothing else.)
    public async Task UntilLandedAsync(CancellationToken cancellationToken = default) =>
        await Clock.UntilAsync(() => !ReadItems().Any(i => i.IsDropping), TimeSpan.FromSeconds(1), "Quest.UntilLanded", cancellationToken).ConfigureAwait(false);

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

    /// <summary>Fights the monsters within <paramref name="range"/> of her (those <paramref name="worth"/> picks, when given).</summary>
    public Task FightNearbyAsync(int range, Func<Monster, bool>? worth = null, CancellationToken cancellationToken = default) => Fight.FightNearbyAsync(range, worth, cancellationToken);

    /// <summary>Fights the monster <paramref name="isBoss"/> picks until it is dead; false when it is still alive or never seen.</summary>
    public Task<bool> FightBossAsync(Func<Monster, bool> isBoss, string name, CancellationToken cancellationToken = default) => Bosses.FightAsync(isBoss, name, cancellationToken);

    /// <summary>Clicks the nearest object of <paramref name="objectClass"/> until <paramref name="until"/> holds; false when it never did.</summary>
    public Task<bool> UseObjectAsync(ObjectId objectClass, Func<bool>? until = null, CancellationToken cancellationToken = default) =>
        Objects.UseObjectAsync(objectClass, until, cancellationToken: cancellationToken);

    /// <summary>
    /// Clicks the nearest object of <paramref name="objectClass"/> once and waits for <paramref name="until"/>: for one that
    /// answers only in its turn (<see cref="IObjectTouch"/>; used as usual when the object use has no such touch).
    /// </summary>
    public Task<bool> TouchObjectAsync(ObjectId objectClass, Func<bool> until, CancellationToken cancellationToken = default) =>
        Objects is IObjectTouch touch
            ? touch.TouchObjectAsync(objectClass, until, cancellationToken)
            : Objects.UseObjectAsync(objectClass, until, cancellationToken: cancellationToken);

    /// <summary>
    /// Strikes the nearest object of <paramref name="objectClass"/> with the weapon in hand, blow after blow, until
    /// <paramref name="done"/> holds; false when it never did.
    /// </summary>
    public Task<bool> StrikeObjectAsync(ObjectId objectClass, Func<bool> done, CancellationToken cancellationToken = default) =>
        Objects.StrikeObjectAsync(objectClass, done, cancellationToken: cancellationToken);

    /// <summary>Picks up what is worth it (the quest items kept among it) within <paramref name="range"/>.</summary>
    public Task PickUpNearbyAsync(int range, CancellationToken cancellationToken = default) => Loot.PickUpNearbyAsync(range, cancellationToken);

    /// <summary>True when an item of <paramref name="item"/>'s class is carried, worn or on the cursor.</summary>
    public bool HasItem(ItemId item) => Carried.HasItem(item);

    /// <summary>Keeps <paramref name="item"/> as a quest item: picked up wherever it lies, never sold or dropped.</summary>
    public void KeepQuestItem(ItemId item) => Loot.KeepQuestItem(item);

    /// <summary>Walks up to <paramref name="npc"/> and talks to them, sitting through <paramref name="speech"/> seconds of speech; false when no dialog opened.</summary>
    public Task<bool> TalkToAsync(MonsterId npc, int speech, CancellationToken cancellationToken = default) => Npcs.TalkToAsync(npc, speech, cancellationToken);

    /// <summary>
    /// <see cref="TalkToAsync"/> for a talk the quest cannot go on without: throws a <see cref="NavigationStuckException"/>
    /// when it did not take place, so the try is made again instead of ending as if it had (Jerhyn not found after Duriel,
    /// and the Seven Tombs counted as over, 17 December 2026).
    /// </summary>
    public async Task MustTalkToAsync(MonsterId npc, int speech, CancellationToken cancellationToken = default)
    {
        if (!await TalkToAsync(npc, speech, cancellationToken).ConfigureAwait(false))
            throw new NavigationStuckException($"Could not talk to {npc}.");
    }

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

    // ---- What the acts' quests ask beyond them (were the ILegacyActQuests seam's members, as the bot answered them) ----

    /// <summary>The game's data (levels, monsters, super uniques).</summary>
    public GameDatabase Data => Acts.Data;

    /// <summary>The difficulty of the game she is in.</summary>
    public Difficulty Difficulty => Acts.Act.Act.Difficulty;

    /// <summary>The act whose map she is in.</summary>
    public ActId CurrentAct => Acts.Act.Act.Act;

    /// <summary>Her profile (her build, its respec rule).</summary>
    public CharacterProfile Profile => Acts.Profile();

    /// <summary>The inputs sent to the game so far (one more each click or key).</summary>
    public int InputCount => Acts.Inputs.Count;

    /// <summary>The menus and panels open (no safe point).</summary>
    public OpenMenus ReadMenus() => _reader.ReadMenus();

    /// <summary>True while she is in a game.</summary>
    public bool IsInGame() => _reader.IsInGame();

    /// <summary>True while the character selection is shown.</summary>
    public bool IsInCharacterSelection() => _reader.IsInCharacterSelection();

    /// <summary>The NPC presets of the level she is in: monstats.txt's row (or its row count plus a super unique's) and where, in the world.</summary>
    public IReadOnlyList<(int ClassId, Point Position)> NpcPresets() => Presets.NpcPresets(Player().Area);

    /// <summary>True when <paramref name="area"/>, a level of the act she is in, places an object of <paramref name="objectClass"/>.</summary>
    public bool LevelPlaces(AreaId area, ObjectId objectClass) => Presets.LevelPlaces(area, objectClass);

    /// <summary>Every place <paramref name="area"/> (a level of the act she is in) puts an object of <paramref name="objectClass"/>, in the world.</summary>
    public IReadOnlyList<Point> PresetPositions(AreaId area, ObjectId objectClass) => Presets.PresetPositions(area, objectClass);

    /// <summary>The open ground of the level she is in nearest <paramref name="target"/>, within <paramref name="within"/>; null when none.</summary>
    public Point? NearestWalkable(Point target, int within) => Acts.Ground.NearestWalkable(Player().Area, target, within);

    /// <summary>The enemies within <paramref name="range"/> of <paramref name="from"/>, the nearest first (no safe point).</summary>
    public IReadOnlyList<Monster> Enemies(Point from, int range) => Acts.Monsters.Enemies(from, range).ToList();

    // An object that calls a boss (Diablo's seals, the Ancients' altar) is opened only once every monster about it is
    // dead: whatever is still there when the boss and his group come out joins the fight. (2026-12-15, run2782: Lord De
    // Seis's seal opened with Doom and Oblivion Knights standing by it, fought past and left; she met his group with them.)
    // "About" is within OncomingRange of the object and of where what it calls comes out: those come at her as soon as a
    // fight starts there. A few rounds at most, as each round walks to what is left.
    private const int MostCallClearRounds = 3;

    /// <summary>
    /// Before an object that calls a boss is opened: fights every enemy within <see cref="ThreatTracker.OncomingRange"/> of
    /// <paramref name="spots"/> (the object, and where what it calls comes out) until none is left, apart from what
    /// <paramref name="called"/> says the object calls itself; true when none is left that she could fight.
    /// </summary>
    public async Task<bool> ClearBeforeCallingAsync(IReadOnlyList<Point> spots, Func<Monster, bool>? called = null, CancellationToken cancellationToken = default)
    {
        var cleared = new StrongBox<bool>();
        await Runner.RunAsync(ClearBeforeCalling(spots, cleared, called), cancellationToken: cancellationToken).ConfigureAwait(false);
        return cleared.Value;
    }

    /// <summary><see cref="ClearBeforeCallingAsync"/> as a routine: the fights nested; whether none is left she could fight put in <paramref name="cleared"/>.</summary>
    /// <param name="spots">The object, and where what it calls comes out.</param>
    /// <param name="cleared">Set true when none is left that she could fight.</param>
    /// <param name="called">What the object calls itself, not fought before.</param>
    public Routine ClearBeforeCalling(IReadOnlyList<Point> spots, StrongBox<bool> cleared, Func<Monster, bool>? called = null)
    {
        ArgumentNullException.ThrowIfNull(spots);
        ArgumentNullException.ThrowIfNull(cleared);
        return cancellationToken => ClearBeforeCallingCore(spots, cleared, called, cancellationToken);
    }

    private async IAsyncEnumerable<RoutineMark> ClearBeforeCallingCore(IReadOnlyList<Point> spots, StrongBox<bool> cleared, Func<Monster, bool>? called,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        bool About(Monster m) => LeftAbout([m], spots, called).Count > 0;
        for (var round = 0; ; round++)
        {
            var me = Player();
            var left = LeftAbout(spots.SelectMany(s => Enemies(s, ThreatTracker.OncomingRange)), spots, called);
            var fightable = left.Where(m => !Acts.Monsters.IsImmune(me, m)).ToList();
            // Those none of her skills hurt, left to her mercenary one by one while he lives (Doom Knights by a Lord De Seis's seal,
            // run 2794: opened beside them, and they joined his fight).
            if (fightable.Count == 0 && left.Count > 0 && Acts.ByMercenary is { } his && his.CanFight(me))
            {
                foreach (var immune in left.OrderBy(m => me.Position.DistanceTo(m.Position)).Take(MostCallClearRounds))
                {
                    // (Her mercenary's fight: she only stands by, so one step.)
                    yield return new RoutineMark($"her mercenary at the {NameOf(immune.Class)} by the seal");
                    if (!await his.FightAsync(m => m.Id == immune.Id, $"{immune.Class} by the seal", cancellationToken).ConfigureAwait(false))
                        break;
                }

                left = LeftAbout(spots.SelectMany(s => Enemies(s, ThreatTracker.OncomingRange)), spots, called);
            }

            if (fightable.Count == 0 || round >= MostCallClearRounds)
            {
                if (left.Count > 0)
                    QuestSteps.Log(Logger, $"Still about it before it is opened: {string.Join(", ", left.Select(m => m.Class))}"
                                           + (fightable.Count == 0 ? " (none she can hurt)." : $" after {round} rounds."));
                cleared.Value = fightable.Count == 0;
                yield break;
            }

            QuestSteps.Log(Logger, $"{fightable.Count} monsters about it before it is opened: clearing them first.");
            var reach = (int)Math.Ceiling(fightable.Max(m => me.Position.DistanceTo(m.Position))) + 1;
            await foreach (var mark in FightNearby(reach, About)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            // One the fight passed over (given up on a moment ago, no clear shot from where she stood): at it by itself, the
            // nearest first. (Run 2794: three rounds within a second, a Storm Caster just given up on, the seal opened by it.)
            var me2 = Player();
            if (fightable.Where(m => ReadMonsters().Any(n => n.Id == m.Id && n.LifePercent > 0)).MinBy(m => me2.Position.DistanceTo(m.Position)) is { } passed)
            {
                await foreach (var mark in Fights.With(Acts.MonsterFight, passed.Id, seconds: 8)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
            }
        }
    }

    /// <summary>The enemies alive within <see cref="ThreatTracker.OncomingRange"/> of any of <paramref name="spots"/>, but those <paramref name="called"/> picks.</summary>
    internal static IReadOnlyList<Monster> LeftAbout(IEnumerable<Monster> monsters, IReadOnlyList<Point> spots, Func<Monster, bool>? called) =>
        monsters.Where(m => m.IsEnemy && m.LifePercent > 0 && called?.Invoke(m) != true
                            && spots.Any(s => s.DistanceTo(m.Position) <= ThreatTracker.OncomingRange))
            .DistinctBy(m => m.Id).ToList();

    /// <summary>Walks to <paramref name="target"/> without fighting, until within <paramref name="arriveWithin"/> or <paramref name="until"/> holds.</summary>
    public Task WalkWithoutFightingAsync(Point target, int arriveWithin, Func<bool>? until = null, CancellationToken cancellationToken = default) =>
        Walker.WalkToAsync(Grid.GridHere(), target, arriveWithin, fight: false, until, cancellationToken: cancellationToken);

    /// <summary>Clicks the object <paramref name="only"/> (of <paramref name="objectClass"/>) until <paramref name="until"/> holds; false when it never did.</summary>
    public Task<bool> UseObjectUnitAsync(ObjectId objectClass, UnitId only, Func<bool>? until = null, CancellationToken cancellationToken = default) =>
        Objects.UseObjectAsync(objectClass, until, only, cancellationToken);

    /// <summary>Fights the monster <paramref name="monster"/> for up to <paramref name="seconds"/> or until it is dead.</summary>
    public Task FightAsync(UnitId monster, int seconds, CancellationToken cancellationToken = default) => Acts.MonsterFight.FightAsync(monster, seconds, cancellationToken);

    /// <summary>The drops of the quests' bosses: picked up where they fell, gone back for when she had to leave.</summary>
    public BossLoot BossLoot => new(this);

    /// <summary>The quests' rewards: the talks they are given in, and which still wait.</summary>
    public QuestRewards Rewards => new(this, Acts.Folder);

    /// <summary><see cref="FightBossAsync"/>, and once he is dead his drop picked up where he fell.</summary>
    public Task<bool> KillBossAsync(Func<Monster, bool> isBoss, string name, CancellationToken cancellationToken = default) =>
        BossLoot.KillAsync(isBoss, name, watched => FightBossAsync(watched, name, cancellationToken), cancellationToken);

    /// <summary>Fights <paramref name="boss"/> for up to <paramref name="seconds"/>, and once he is dead picks up his drop where he fell; false while he lives.</summary>
    public async Task<bool> KillUnitAsync(Monster boss, string name, int seconds, CancellationToken cancellationToken = default)
    {
        var killed = new StrongBox<bool>();
        await Runner.RunAsync(KillUnit(boss, name, seconds, killed), cancellationToken: cancellationToken).ConfigureAwait(false);
        return killed.Value;
    }

    /// <summary><see cref="KillUnitAsync"/> as a routine: the fight and the pick-up of his drop nested.</summary>
    /// <param name="boss">The boss.</param>
    /// <param name="name">His name, as a player says it.</param>
    /// <param name="seconds">How long he is fought at most.</param>
    /// <param name="killed">Set true once he is dead.</param>
    public Routine KillUnit(Monster boss, string name, int seconds, StrongBox<bool> killed)
    {
        ArgumentNullException.ThrowIfNull(boss);
        return BossLoot.Kill(m => m.IsEnemy && m.Id == boss.Id, name, (alive, dead) =>
            Fights.With(Acts.MonsterFight, boss.Id, seconds).Then(Routines.Do("", _ =>
            {
                dead.Value = !ReadMonsters().Any(alive);
                return Task.CompletedTask;
            })), killed);
    }

    /// <summary>Leaves the game and starts a new one on the same difficulty.</summary>
    public Task NewGameAsync(CancellationToken cancellationToken = default) => Acts.NewGames.NewGameAsync(cancellationToken: cancellationToken);

    /// <summary>Leaves the game and starts a new one on <paramref name="difficulty"/>; false when none was.</summary>
    public Task<bool> NewGameOnAsync(Difficulty difficulty, CancellationToken cancellationToken = default) => Acts.NewGames.NewGameOnAsync(difficulty, cancellationToken);

    /// <summary>From the character selection, a game on <paramref name="difficulty"/> started; false when none was.</summary>
    public Task<bool> StartFromCharacterSelectionAsync(Difficulty difficulty, CancellationToken cancellationToken = default) =>
        Acts.NewGames.StartFromCharacterSelectionAsync(difficulty, cancellationToken);

    /// <summary>True when she has been in <paramref name="act"/> (a waypoint of it on record, or she stands in it).</summary>
    public bool HasBeenInAct(ActId act) => Acts.Waypoints.HasBeenInAct(act, CurrentAct);

    /// <summary>The waypoints of <paramref name="act"/>, in its order.</summary>
    public IReadOnlyList<AreaId> WaypointsOf(ActId act) => Acts.Waypoints.WaypointsOf(act);

    /// <summary>True when <paramref name="player"/> has the waypoint of <paramref name="area"/>.</summary>
    public bool HasWaypoint(MainPlayer player, AreaId area) => Acts.Waypoints.Has(player, area);

    /// <summary>The waypoint where she stands activated (<paramref name="force"/>: even when it is on record); false when it could not be.</summary>
    public Task<bool> ActivateWaypointAsync(bool force, CancellationToken cancellationToken = default) => Waypoints.ActivateWaypointAsync(force, cancellationToken);

    /// <summary>Waits up to <paramref name="seconds"/> through a cinematic until she stands in <paramref name="area"/>, skipping it; true when she does.</summary>
    public Task<bool> WaitThroughCinematicAsync(AreaId area, int seconds, CancellationToken cancellationToken = default) =>
        Acts.Cinematics.WaitThroughCinematicAsync(area, seconds, cancellationToken: cancellationToken);

    /// <summary>The cinematics on arrival in a new act skipped.</summary>
    public Task SkipArrivalAsync(CancellationToken cancellationToken = default) => Acts.Cinematics.SkipArrivalAsync(cancellationToken);

    /// <summary>The end cinematic skipped (Esc, out of the game), for up to <paramref name="limit"/>.</summary>
    public Task SkipEndCinematicAsync(TimeSpan limit, CancellationToken cancellationToken = default) => Acts.Cinematics.SkipEndAsync(limit, cancellationToken);

    /// <summary>Picks the NPC's menu row <paramref name="option"/>, by the keys, else by clicks, until <paramref name="done"/> holds; false when it never did.</summary>
    public Task<bool> ChooseOptionAsync(MonsterId npc, Func<CancellationToken, Task<bool>> done, double settle, int option, CancellationToken cancellationToken = default) =>
        Acts.Menu.ChooseOptionUntilAsync(npc, done, settle, option, cancellationToken);

    /// <summary>Picks the NPC's menu row <paramref name="option"/> (0 is the first) with the keys, until <paramref name="done"/> holds.</summary>
    public Task<bool> ChooseOptionByKeysAsync(MonsterId npc, Func<bool> done, double settle, int option, CancellationToken cancellationToken = default) =>
        Acts.Menu.ChooseOptionByKeysAsync(npc, done, settle, option, cancellationToken);

    /// <summary>Closes an NPC dialog and anything it opened (a speech, a shop) with Esc.</summary>
    public Task CloseDialogAsync(CancellationToken cancellationToken = default) => Acts.Dialog.CloseDialogAsync(cancellationToken);

    /// <summary>Presses the key <paramref name="virtualKey"/> (a window message to the game).</summary>
    public void PressKey(int virtualKey) => Acts.Input.PressKey(virtualKey);

    /// <summary>Logs a failure with a screenshot of it (in the trail when one runs).</summary>
    public void Failure(string message) => Trail.Failure(message);

    /// <summary>Opens the quest log, pictures it for the trail, and closes it.</summary>
    public void ProofQuestLog(string moment) => Acts.QuestLog.Take(moment);

    /// <summary>
    /// An item she can wear that <paramref name="fits"/> handed to <paramref name="giver"/>'s anvil and accepted for the
    /// reward of <paramref name="quest"/> (<paramref name="what"/>: Charsi's imbue, Larzuk's sockets, Anya's
    /// personalizing); false when it could not be.
    /// </summary>
    public Task<bool> AnvilAsync(QuestId quest, MonsterId giver, string what, Func<Item, bool> fits, CancellationToken cancellationToken = default) =>
        Acts.Anvil.AnvilAsync(quest, giver, what, fits, cancellationToken);

    /// <summary>Opens a town portal where she stands; false when none opened.</summary>
    public Task<bool> OpenPortalHereAsync(CancellationToken cancellationToken = default) => Acts.Portal.OpenPortalHereAsync(cancellationToken);

    /// <summary>From town, back through her portal to <paramref name="area"/> when it leads there; false when she did not go.</summary>
    public Task<bool> ReturnThroughPortalAsync(AreaId area, CancellationToken cancellationToken = default) => Acts.Portal.ReturnThroughPortalAsync(area, cancellationToken);

    /// <summary>Opens the inventory panel.</summary>
    public Task OpenInventoryAsync(CancellationToken cancellationToken = default) => Acts.Panels.OpenInventoryAsync(cancellationToken);

    /// <summary>Right-clicks <paramref name="item"/> in the inventory panel shown (a potion drunk).</summary>
    public void RightClickInInventory(Item item) => Acts.Panels.RightClickInInventory(item);

    /// <summary>Closes every panel open.</summary>
    public void ClosePanels() => Acts.Panels.ClosePanels();

    /// <summary>Puts down what is on the cursor (into the inventory, else at her feet).</summary>
    public Task ClearCursorAsync(CancellationToken cancellationToken = default) => Acts.Cursor.ClearCursorAsync(cancellationToken);

    /// <summary>True while the panel an object opens to take an item (the Horadric Orifice's) is shown.</summary>
    public bool ImbuePanelOpen() => Acts.Panels.ImbuePanelOpen();

    /// <summary>Picks <paramref name="item"/> up from the inventory shown with that panel (<paramref name="why"/>: the wait's name).</summary>
    public Task ImbuePickUpAsync(Item item, string why, CancellationToken cancellationToken = default) => Acts.Panels.ImbuePickUpAsync(item, why, cancellationToken);

    /// <summary>Drops the item on the cursor into that panel's region.</summary>
    public Task ImbueDropAsync(string why, CancellationToken cancellationToken = default) => Acts.Panels.ImbueDropAsync(why, cancellationToken);

    /// <summary>Presses that panel's button.</summary>
    public Task ImbueAcceptAsync(string why, CancellationToken cancellationToken = default) => Acts.Panels.ImbueAcceptAsync(why, cancellationToken);

    /// <summary>
    /// Mana up to <paramref name="percent"/> before something that needs a lot of it (the moat's teleports): potions
    /// drunk, else waited for; true when it got there.
    /// </summary>
    public Task<bool> TopUpManaAsync(int percent, CancellationToken cancellationToken = default) => Acts.Mana.TopUpManaAsync(percent, cancellationToken);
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
public abstract class QuestActivity : IQuestActivity, IActivitySteps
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

    /// <summary>The quest's id, for the log's lines ("Trying Act1DenOfEvil again."); an errand's own name ("Act4Waypoints").</summary>
    public virtual string LogName => Quest.ToString();

    /// <inheritdoc/>
    public virtual bool IsErrand => false;

    // (The way to Act 5's waypoints waited for the level Diablo is fought at.)
    /// <inheritdoc/>
    public virtual bool WaitsForGuideLevel => !IsErrand;

    /// <summary>
    /// True when the quest's fight is itself the best levelling there is (Baal's waves): a try that drives her out still
    /// levels her, so it never sends her to level elsewhere first.
    /// </summary>
    public virtual bool TriesLevelHer => false;

    /// <inheritdoc/>
    public virtual IReadOnlyList<MonsterId> RewardGivers => [];

    /// <summary>The quest items it fetches or carries: picked up wherever they lie, never sold or dropped.</summary>
    protected virtual IReadOnlyList<ItemId> QuestItems => [];

    // (The quest's own items, for the level policy's key: the quest log's line is made of the quest's flags and these.)
    internal IReadOnlyList<ItemId> ItemsOfQuest => QuestItems;

    /// <inheritdoc/>
    public virtual int MinimumLevel(ActivityContext context) => 1;

    /// <inheritdoc/>
    public virtual Readiness Readiness(ActivityContext context) => Activities.Readiness.Ready;

    /// <summary>True once the quest log says the goal is met (only the reward, if any, is left).</summary>
    public virtual bool IsDone(ActivityContext context) => !IsReopened && Services.QuestState(Quest).IsGoalMet();

    /// <summary>Shows the quest log's line <paramref name="line"/> of this quest on the panel until disposed (<see cref="QuestServices.ShowLogLine"/>).</summary>
    protected IDisposable LogLine(int line) => Services.ShowLogLine(Quest, line);

    /// <summary>
    /// The quest log's line this part of the quest is about, shown under it on the panel for its whole try (Khalim's Eye:
    /// line 1, "Search for his Eye in the Spider Cavern"); 0, none. Its steps may show a further line of their own.
    /// </summary>
    protected virtual int LogLineShown => 0;

    /// <summary>Whether the quest was taken up again (<see cref="QuestServices.Reopened"/>): not done whatever the log says.</summary>
    protected bool IsReopened => !IsErrand && Services.Reopened.Contains(Quest);

    /// <summary>Keeps the quest's items, then runs its steps.</summary>
    public Task RunAsync(ActivityContext context, CancellationToken cancellationToken = default) =>
        Services.Runner.RunAsync(Run(context), cancellationToken: cancellationToken);

    /// <summary>
    /// The quest as a routine (<see cref="IActivitySteps"/>): its items kept, its log line shown, and <see cref="Steps"/>
    /// nested, so the goal's panel shows each journey, walk, fight and talk under the quest.
    /// </summary>
    /// <param name="context">The run's context.</param>
    public Routine Run(ActivityContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return cancellationToken => RunCore(context, cancellationToken);
    }

    private async IAsyncEnumerable<RoutineMark> RunCore(ActivityContext context, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var item in QuestItems)
            Services.KeepQuestItem(item);
        using (LogLine(LogLineShown))
        {
            await foreach (var mark in Steps(new QuestContext(this, context, Services), cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }

        // (A try of a quest taken up again that ran to its end: what the guide waited for is done now.)
        if (!IsErrand)
            Services.Reopened.Remove(Quest);
    }

    /// <summary>Waits until the quest log counts what was just done (<see cref="IsDone"/>), up to 3 s.</summary>
    protected async Task WaitUntilCountedAsync(ActivityContext context, CancellationToken cancellationToken = default) =>
        await Services.Clock.UntilAsync(() => IsDone(context), TimeSpan.FromSeconds(3), "Quest.Counted", cancellationToken).ConfigureAwait(false);

    /// <summary>The quest's own steps. May throw an <see cref="AutomationInterruptedException"/>.</summary>
    protected abstract Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken);

    /// <summary>
    /// The quest as a routine (docs/architecture/supervisor.md 7.4): its journeys, walks, fights, clicks and talks nested, so
    /// the panel's tree shows each under the quest. A quest written as one overrides it and runs it from
    /// <see cref="RunQuestAsync"/> with <see cref="RunStepsAsync"/>; by default, one step that awaits <see cref="RunQuestAsync"/>.
    /// </summary>
    /// <param name="q">The quest's context.</param>
    /// <param name="cancellationToken">The host's token.</param>
    protected virtual IAsyncEnumerable<RoutineMark> Steps(QuestContext q, CancellationToken cancellationToken) =>
        Routines.Do("", ct => RunQuestAsync(q, ct))(cancellationToken);

    /// <summary>Runs <see cref="Steps"/> on the quests' runner: <see cref="RunQuestAsync"/> of a quest written as a routine.</summary>
    /// <param name="q">The quest's context.</param>
    /// <param name="cancellationToken">The host's token.</param>
    protected Task RunStepsAsync(QuestContext q, CancellationToken cancellationToken) =>
        Services.Runner.RunAsync(ct => Steps(q, ct), cancellationToken: cancellationToken);
}
