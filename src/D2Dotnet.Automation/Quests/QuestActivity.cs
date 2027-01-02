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

// Stage 53 of the architecture's migration (.claude/rules/roles-and-registration.md): the quest as an activity, by template method. The SampleBot's IQuest
// (Quests.cs) had an Id, a MinimumLevel, IsDone, RewardGivers, Title and Run, and each quest added its quest items to
// bot.QuestItems at the start of Run; QuestActivity keeps the same defaults (level 1, no reward givers, done once the quest
// log says the goal is met as ClearAreaQuest asked it) and does the quest items itself before the quest's own steps.
// Departures from section 4.3's sketch, and why: the context carries no token (RunQuestAsync takes it beside the context);
// asynchronous since stage 64 (RunAsync, RunQuestAsync), as IActivity is;
// the context carries the steps' services through QuestServices (the ILegacyQuestSteps seam then, the clock, the
// equipment). Act 1's quests are on it since stage 54 (Quests.Act1). Stage 69 (step 15):
// QuestServices holds the library's roles in the seam's place.

/// <summary>
/// What a quest's steps are taken with (section 4.3's one parameter object): them and the game's reads, the travel, the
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
    /// The quests taken up again although the quest log counts their goal met: the next act's guide would not take them on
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
    /// <param name="reader">The game's reads without a safe point (them, the items, the objects, the monsters, the quest log).</param>
    /// <param name="player">Them, read afresh at a safe point (the heartbeat's guards run).</param>
    /// <param name="traveler">The travel to a level and to a spot as a traveller, and the act's town.</param>
    /// <param name="walker">The walk with the fight on the way.</param>
    /// <param name="grid">The walkable grid of their level.</param>
    /// <param name="explorer">The level explored.</param>
    /// <param name="fight">The monsters about them fought (the AreaClearer's).</param>
    /// <param name="bosses">A boss fought until dead.</param>
    /// <param name="objects">An object clicked (the ObjectInteractor's).</param>
    /// <param name="presets">Where the levels place objects and monsters (the act's map).</param>
    /// <param name="loot">The pick-up and the quest items kept (the LootCollector's).</param>
    /// <param name="carried">What the character carries (the InventoryKeeper's).</param>
    /// <param name="npcs">An NPC talked to.</param>
    /// <param name="transitions">The wait for them to be in a level.</param>
    /// <param name="waypoints">The waypoint where the character stands taken.</param>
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

    /// <summary>Them, read afresh at a safe point.</summary>
    public HeartbeatPlayer PlayerRead { get; }

    /// <summary>The travel (to a level, to a spot as a traveller) and the act's town.</summary>
    public ITraveler Traveler { get; }

    /// <summary>The walk with the fight on the way.</summary>
    public IWalker Walker { get; }

    /// <summary>The walkable grid of their level.</summary>
    public IPlayerGrid Grid { get; }

    /// <summary>The level explored.</summary>
    public ILevelExplorer Explorer { get; }

    /// <summary>The monsters about them fought.</summary>
    public INearbyFight Fight { get; }

    /// <summary>A boss fought until dead.</summary>
    public IBossFight Bosses { get; }

    /// <summary>An object clicked.</summary>
    public IObjectUse Objects { get; }

    /// <summary>Where the levels place objects and monsters.</summary>
    public ILevelPresets Presets { get; }

    /// <summary>The pick-up and the quest items kept.</summary>
    public IQuestLoot Loot { get; }

    /// <summary>What the character carries.</summary>
    public ICarriedItems Carried { get; }

    /// <summary>An NPC talked to.</summary>
    public INpcTalk Npcs { get; }

    /// <summary>The wait for them to be in a level.</summary>
    public IAreaTransitionWaiter Transitions { get; }

    /// <summary>The waypoint where the character stands taken.</summary>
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

    /// <summary>The town of the act the character is in.</summary>
    public AreaId Town => Traveler.Town;

    /// <summary>
    /// The commands' bus: what the quests do is sent on it (<see cref="TravelTo"/>, <see cref="WalkTo"/>, <see cref="TalkTo"/>,
    /// <see cref="UseObject"/>, <see cref="PickUpNearby"/>...).
    /// </summary>
    public Wolverine.IMessageBus Bus => Acts.Bus ?? throw new InvalidOperationException("The quests were made without the commands' bus.");

    /// <summary>Them, read anew (a safe point: the heartbeat's guards run).</summary>
    public MainPlayer Player() => PlayerRead.Player();

    /// <summary>Them as the memory has it (no safe point), or null when the character is not read.</summary>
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

    // How long a quest's item is fought over before it is let go: a cap, the fight and the pick-up end on their own.
    private static readonly TimeSpan FoughtOver = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Picks up <paramref name="item"/> once it lies on the ground (out of a chest, a tree): what is about is fought first, and
    /// again when it breaks the pick-up off, for as long as the item lies there; a fight that led the character out of sight of it is gone back from,
    /// with the monsters led off it where the character can. True once the character carries it.
    /// </summary>
    /// <param name="item">The quest's item.</param>
    /// <param name="range">How near what is fought and picked up lies.</param>
    /// <param name="cancellationToken">Stops it.</param>
    // (Picked up once, whatever came of it: Treehead's pack about the Tree of Inifuss broke Osmund's pick-up off, the quest stopped with
    // the scroll 3 steps away, and the bot's end left the character to die there; run3895 08:06:13, 23 December 2026.)
    public async Task<bool> PickUpQuestItemAsync(ItemId item, int range = 15, CancellationToken cancellationToken = default)
    {
        await UntilLandedAsync(cancellationToken).ConfigureAwait(false);
        var until = Clock.Time.GetUtcNow() + FoughtOver;
        Point? lies = null;
        Item? OnTheGround() => ReadItems().FirstOrDefault(i => i.Class == item && i.Location is ItemLocation.Ground);
        while (true)
        {
            if (HasItem(item))
                return true;
            lies = OnTheGround()?.Position ?? lies;
            await TakeAtTheirFeetAsync(item, cancellationToken).ConfigureAwait(false);
            if (HasItem(item))
                return true;
            await FightNearbyAsync(range, cancellationToken: cancellationToken).ConfigureAwait(false);
            await PickUpAsync(range, cancellationToken).ConfigureAwait(false);
            if (HasItem(item))
                return true;
            var there = OnTheGround();
            lies = there?.Position ?? lies;
            // (The game tells of no item so far off: the Scroll of Inifuss, a step away as Treehead's blows broke the pick-up off, was taken for gone once the fight had
            // led the character 50 from it, and the bot stopped; run4189 22:31:45-22:32:01, 26 December 2026.)
            if (Clock.Time.GetUtcNow() >= until || lies is not { } at || (there is null && Player().Position.DistanceTo(at) <= range))
                return false;
            if (Player().Position.DistanceTo(at) > range || Acts.LeadOff?.Can() == true)
                await BackToAsync(at, NameOf(item), cancellationToken).ConfigureAwait(false);
            await Clock.DelayAsync(GameFrames.One, "Quest.PickUpQuestItem", cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }

    // From so near a quest's item is taken before anything is fought, in subtiles: under a second, and a fight may lead the character away from it, or out of the game.
    private const int AtTheirFeet = 8;

    // From so near it is clicked where the character stands, as the pick-up has it.
    private const int Reached = 3;

    /// <summary>
    /// Picks up <paramref name="item"/> at once when it lies within a few steps of the character, whatever is about: what the quest is for is theirs then, however the
    /// fight goes.
    /// </summary>
    /// <param name="item">The quest's item.</param>
    /// <param name="cancellationToken">Stops it.</param>
    // (Lam Esen's Tome a step away as it fell out of its stand in Hell's Ruined Temple: the character went for a mage 20 off instead, met a vampire's pack there and
    // left the game six seconds later at 31 %, the whole temple to be done again; run4349 13:44:23-13:44:29, 28 December 2026.)
    internal async Task TakeAtTheirFeetAsync(ItemId item, CancellationToken cancellationToken)
    {
        if (ReadItems().FirstOrDefault(i => i.Class == item && (i.Location is ItemLocation.Ground || i.IsDropping) && i.Position.DistanceTo(Player().Position) <= AtTheirFeet) is not { } lies)
            return;
        // (To it while it falls: where it comes down is known from the first. Stood for 1.3 s from the click on Lam Esen's stand to the first step to the tome, half a second of it until the tome
        // lay, among 28: 88 % of their life to 26 % and out of the game a step short of it; run4657 07:43:16-07:43:18, 2 January 2027.)
        if (lies.Position.DistanceTo(Player().Position) > Reached)
            await Bus.InvokeAsync(new WalkTo(Grid.GridHere(), lies.Position, ArriveWithin: 2, Fight: false, What: $"the {NameOf(item)}"), cancellationToken).ConfigureAwait(false);
        await UntilLandedAsync(cancellationToken).ConfigureAwait(false);
        await PickUpAsync(AtTheirFeet, cancellationToken).ConfigureAwait(false);
    }

    // Back to what lies there, picked up at once: with those about it led off by who has the hop for it, else fighting on the way.
    private async Task BackToAsync(Point at, string what, CancellationToken cancellationToken)
    {
        var leads = Acts.LeadOff?.Can() == true;
        if (leads)
            await GoAmongAsync(at, what, cancellationToken).ConfigureAwait(false);
        else
            await WalkAsync(at, arriveWithin: 4, what: $"the {what}", cancellationToken: cancellationToken).ConfigureAwait(false);
        await PickUpAsync(10, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>How far Baal's waves have come in this game.</summary>
    public Act5.BaalWavesProgress BaalWaves { get; } = new();

    /// <summary>The objects about them (no safe point).</summary>
    public IReadOnlyList<GameObject> ReadObjects() => _reader.ReadObjects();

    /// <summary>What flies or lies burning about the character.</summary>
    internal IReadOnlyList<Missile> ReadMissiles() => _reader.ReadMissiles();

    /// <summary>The monsters about them (no safe point).</summary>
    public IReadOnlyList<Monster> ReadMonsters()
    {
        var read = _reader.ReadMonsters();
        Sightings.Read(read);
        return read;
    }

    /// <summary>Where each enemy was last seen alive in this game.</summary>
    public MonsterSightings Sightings { get; init; } = new();

    /// <summary>The dead monsters about them (no safe point).</summary>
    public IReadOnlyList<Monster> ReadCorpses() => _reader.ReadCorpses();

    /// <summary>
    /// Where the nearest unit of <paramref name="monster"/> stands, read from every unit of the game's monster table, also
    /// those <see cref="ReadMonsters"/> leaves out as never fought (Baal on their throne gives no experience); null when none is
    /// in sight (no safe point).
    /// </summary>
    // (Baal on their throne was looked for in ReadMonsters, which never holds them: their portal was taken for open at once, and
    // the character clicked it for minutes before their waves were over, run3648 17:59-18:00, 19 December 2026.)
    public Point? UnitOf(MonsterId monster)
    {
        var me = Player().Position;
        return _reader.ReadMonsterUnits().Where(u => u.Class == (int)monster).Select(u => (Point?)u.Position).MinBy(p => me.DistanceTo(p!.Value));
    }

    /// <summary>What the quest log says of <paramref name="quest"/> (none when it says nothing).</summary>
    public QuestStatus QuestState(QuestId quest) => _reader.ReadQuests().GetValueOrDefault(quest);

    /// <summary>Where the level the character is in (or <paramref name="area"/>) places an object of <paramref name="objectClass"/>, or null.</summary>
    public Point? PresetPosition(ObjectId objectClass, AreaId? area = null) => Presets.PresetPosition(area ?? Player().Area, objectClass);

    /// <summary>Where the level the character is in places <paramref name="monster"/>, or null.</summary>
    public Point? PresetMonster(MonsterId monster) => Presets.PresetMonster(Player().Area, monster);

    /// <summary>True when an item of <paramref name="item"/>'s class is carried, worn or on the cursor.</summary>
    public bool HasItem(ItemId item) => Carried.HasItem(item);

    /// <summary>Keeps <paramref name="item"/> as a quest item: picked up wherever it lies, never sold or dropped.</summary>
    public void KeepQuestItem(ItemId item) => Loot.KeepQuestItem(item);

    /// <summary>
    /// A talk (<see cref="TalkTo"/>) the quest cannot go on without: throws a <see cref="NavigationStuckException"/>
    /// when it did not take place, so the try is made again instead of ending as if it had (Jerhyn not found after Duriel,
    /// and the Seven Tombs counted as over, 17 December 2026).
    /// </summary>
    public async Task MustTalkToAsync(MonsterId npc, int speech, CancellationToken cancellationToken = default)
    {
        if (!await Bus.InvokeAsync<bool>(new TalkTo(npc, speech), cancellationToken).ConfigureAwait(false))
            throw new NavigationStuckException($"Could not talk to {npc}.");
    }

    /// <summary>Waits up to <paramref name="seconds"/> for them to be in <paramref name="area"/>; false when the character is not.</summary>
    public Task<bool> WaitForAreaAsync(AreaId area, int seconds, CancellationToken cancellationToken = default) =>
        Transitions.WaitForAreaAsync(area, seconds, cancellationToken);

    /// <summary>The items of <paramref name="inputs"/> (from the inventory) transmuted in the Horadric Cube into <paramref name="output"/>, which ends in the inventory.</summary>
    public Task TransmuteAsync(IReadOnlyList<ItemId> inputs, ItemId output, CancellationToken cancellationToken = default) =>
        Cube.TransmuteAsync(inputs, output, cancellationToken: cancellationToken);

    /// <summary>A screenshot of the moment for the trail, named <paramref name="moment"/>.</summary>
    public void Proof(string moment) => Trail.Proof(moment);

    // ---- What the acts' quests ask beyond them (were the ILegacyActQuests seam's members, as the bot answered them) ----

    /// <summary>The game's data (levels, monsters, super uniques).</summary>
    public GameDatabase Data => Acts.Data;

    /// <summary>The difficulty of the game the character is in.</summary>
    public Difficulty Difficulty => Acts.Act.Act.Difficulty;

    /// <summary>The act whose map the character is in.</summary>
    public ActId CurrentAct => Acts.Act.Act.Act;

    /// <summary>Their profile (their build, its respec rule).</summary>
    public CharacterProfile Profile => Acts.Profile();

    /// <summary>The inputs sent to the game so far (one more each click or key).</summary>
    public int InputCount => Acts.Inputs.Count;

    /// <summary>The menus and panels open (no safe point).</summary>
    public OpenMenus ReadMenus() => _reader.ReadMenus();

    /// <summary>True while the character is in a game.</summary>
    public bool IsInGame() => _reader.IsInGame();

    /// <summary>True while the character selection is shown.</summary>
    public bool IsInCharacterSelection() => _reader.IsInCharacterSelection();

    /// <summary>The NPC presets of the level the character is in: monstats.txt's row (or its row count plus a super unique's) and where, in the world.</summary>
    public IReadOnlyList<(int ClassId, Point Position)> NpcPresets() => Presets.NpcPresets(Player().Area);

    /// <summary>True when <paramref name="area"/>, a level of the act the character is in, places an object of <paramref name="objectClass"/>.</summary>
    public bool LevelPlaces(AreaId area, ObjectId objectClass) => Presets.LevelPlaces(area, objectClass);

    /// <summary>Every place <paramref name="area"/> (a level of the act the character is in) puts an object of <paramref name="objectClass"/>, in the world.</summary>
    public IReadOnlyList<Point> PresetPositions(AreaId area, ObjectId objectClass) => Presets.PresetPositions(area, objectClass);

    /// <summary>The open ground of the level the character is in nearest <paramref name="target"/>, within <paramref name="within"/>; null when none.</summary>
    public Point? NearestWalkable(Point target, int within) => Acts.Ground.NearestWalkable(Player().Area, target, within);

    /// <summary>The enemies within <paramref name="range"/> of <paramref name="from"/>, the nearest first (no safe point).</summary>
    public IReadOnlyList<Monster> Enemies(Point from, int range) => Acts.Monsters.Enemies(from, range).ToList();

    // An object that calls a boss (Diablo's seals, the Ancients' altar) is opened only once every monster about it is
    // dead: whatever is still there when the boss and their group come out joins the fight. (2026-12-15, run2782: Lord De
    // Seis's seal opened with Doom and Oblivion Knights standing by it, fought past and left; the character met their group with them.)
    // "About" is within OncomingRange of the object and of where what it calls comes out: those come at them as soon as a
    // fight starts there. A few rounds at most, as each round walks to what is left.
    private const int MostCallClearRounds = 3;

    /// <summary>
    /// Before an object that calls a boss is opened: fights every enemy within <see cref="ThreatTracker.OncomingRange"/> of
    /// <paramref name="spots"/> (the object, and where what it calls comes out) until none is left, apart from what
    /// <paramref name="called"/> says the object calls itself; true when none is left that the character could fight. Those that are left are
    /// led off the first of the spots (<see cref="Combat.LeadOff"/>). <paramref name="what"/> names the object.
    /// </summary>
    public async Task<bool> ClearBeforeCallingAsync(IReadOnlyList<Point> spots, string what, Func<Monster, bool>? called = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(spots);
        bool About(Monster m) => LeftAbout([m], spots, called).Count > 0;
        for (var round = 0; ; round++)
        {
            var me = Player();
            var left = LeftAbout(spots.SelectMany(s => Enemies(s, ThreatTracker.OncomingRange)), spots, called);
            var fightable = left.Where(m => !Acts.Monsters.IsImmune(me, m)).ToList();
            // Those none of their skills hurt, left to their mercenary one by one while they live (Doom Knights by a Lord De Seis's seal,
            // run 2794: opened beside them, and they joined their fight).
            // (Only a few: in among thirteen of them the mercenary was dead in 8 s with one Doom Knight at 8 %, 17,000 gold to bring them back, and the seal
            // opened a second later all the same; run4042 00:20:49-00:20:59, 25 December 2026. More are led off below.)
            // (Nor by one who can lead them off: the mercenary died to five in 20 s with 15 % off one of them, and right after all five were led off in 5 s, the seal
            // of the Grand Vizier waiting, whom only the mercenary could hurt; run4045 00:49:29-00:49:54, 25 December 2026.)
            var leads = Acts.LeadOff?.Can() == true;
            if (fightable.Count == 0 && !leads && ForTheMercenary(left.Count) && Acts.ByMercenary is { } them && them.CanFight(me))
            {
                foreach (var immune in left.OrderBy(m => me.Position.DistanceTo(m.Position)).Take(MostCallClearRounds))
                {
                    // (Their mercenary's fight: the character only stands by, so one step.)
                    await Steps.MarkAsync($"their mercenary at the {NameOf(immune.Class)} by the seal", cancellationToken).ConfigureAwait(false);
                    if (!await them.FightAsync(m => m.Id == immune.Id, $"{immune.Class} by the seal", cancellationToken).ConfigureAwait(false))
                        break;
                }

                left = LeftAbout(spots.SelectMany(s => Enemies(s, ThreatTracker.OncomingRange)), spots, called);
            }

            if (fightable.Count == 0 || round >= MostCallClearRounds)
            {
                if (left.Count > 0)
                    QuestSteps.Log(Logger, $"Still about it before it is opened: {string.Join(", ", left.Select(m => m.Class))}"
                                           + (fightable.Count == 0 ? " (none the character can hurt)." : " after what fighting got to them."));
                // (Not opened among them: led off first, by whoever has the hop for it.)
                if (Acts.LeadOff is { } lead && spots.Count > 0)
                    await lead.OffAsync(spots[0], what, atLeast: 1, cancellationToken).ConfigureAwait(false);
                return fightable.Count == 0;
            }

            QuestSteps.Log(Logger, $"{fightable.Count} monsters about it before it is opened: clearing them first.");
            var reach = (int)Math.Ceiling(fightable.Max(m => me.Position.DistanceTo(m.Position))) + 1;
            await FightNearbyAsync(reach, About, cancellationToken).ConfigureAwait(false);
            // One the fight passed over (given up on a moment ago, no clear shot from where the character stood): at it by itself, the
            // nearest first. (Run 2794: three rounds within a second, a Storm Caster just given up on, the seal opened by it.)
            var me2 = Player();
            if (fightable.Where(m => ReadMonsters().Any(n => n.Id == m.Id && n.LifePercent > 0)).MinBy(m => me2.Position.DistanceTo(m.Position)) is { } passed)
            {
                await Bus.InvokeAsync(new Combat.FightMonster(passed.Id, Seconds: 8), cancellationToken).ConfigureAwait(false);
            }

            // Not one hurt, and the character where they were: no other round comes to more. (A Storm Caster no spot had a shot at, three rounds and
            // 360 ms at each of two seals, run4143 03:43:46 and 03:43:52, 26 December 2026.)
            if (NothingCameOfIt(fightable, ReadMonsters(), me.Position.DistanceTo(Player().Position)))
                round = MostCallClearRounds;
        }
    }

    /// <summary>Whether a round against <paramref name="fought"/> did nothing: all alive with as much life as before, the character having walked <paramref name="walked"/> for it.</summary>
    internal static bool NothingCameOfIt(IReadOnlyList<Monster> fought, IReadOnlyList<Monster> now, double walked) =>
        walked < 1 && fought.All(m => now.Any(n => n.Id == m.Id && n.LifePercent >= m.LifePercent));

    /// <summary>Whether so many that none of the character's skills hurt are left to the mercenary before an object that calls a boss is opened.</summary>
    internal static bool ForTheMercenary(int left) => left is > 0 and <= MostCallClearRounds;

    /// <summary>The enemies alive within <see cref="ThreatTracker.OncomingRange"/> of any of <paramref name="spots"/>, but those <paramref name="called"/> picks.</summary>
    internal static IReadOnlyList<Monster> LeftAbout(IEnumerable<Monster> monsters, IReadOnlyList<Point> spots, Func<Monster, bool>? called) =>
        monsters.Where(m => m.IsEnemy && m.LifePercent > 0 && called?.Invoke(m) != true
                            && spots.Any(s => s.DistanceTo(m.Position) <= ThreatTracker.OncomingRange))
            .DistinctBy(m => m.Id).ToList();

    /// <summary>The drops of the quests' bosses: picked up where they fell, gone back for when the character had to leave.</summary>
    public BossLoot BossLoot => new(this);

    /// <summary>The quests' rewards: the talks they are given in, and which still wait.</summary>
    public QuestRewards Rewards => new(this, Acts.Rewards);

    /// <summary>The boss fought (<see cref="Combat.FightBoss"/>), and once they are dead their drop picked up where they fell.</summary>
    public Task<bool> KillBossAsync(Func<Monster, bool> isBoss, string name, CancellationToken cancellationToken = default) =>
        BossLoot.KillAsync(isBoss, name, watched => Bus.InvokeAsync<bool>(new Combat.FightBoss(watched, name), cancellationToken), cancellationToken);

    /// <summary>Fights <paramref name="boss"/> for up to <paramref name="seconds"/>, and once they are dead picks up their drop where they fell; false while they live.</summary>
    public async Task<bool> KillUnitAsync(Monster boss, string name, int seconds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(boss);
        return await BossLoot.KillAsync(m => m.IsEnemy && m.Id == boss.Id, name, async alive =>
        {
            await Bus.InvokeAsync(new Combat.FightMonster(boss.Id, seconds), cancellationToken).ConfigureAwait(false);
            return !ReadMonsters().Any(alive);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Leaves the game and starts a new one on the same difficulty.</summary>
    public Task NewGameAsync(CancellationToken cancellationToken = default) => Acts.NewGames.NewGameAsync(cancellationToken: cancellationToken);

    /// <summary>Leaves the game and starts a new one on <paramref name="difficulty"/>; false when none was.</summary>
    public Task<bool> NewGameOnAsync(Difficulty difficulty, CancellationToken cancellationToken = default) => Acts.NewGames.NewGameOnAsync(difficulty, cancellationToken);

    /// <summary>From the character selection, a game on <paramref name="difficulty"/> started; false when none was.</summary>
    public Task<bool> StartFromCharacterSelectionAsync(Difficulty difficulty, CancellationToken cancellationToken = default) =>
        Acts.NewGames.StartFromCharacterSelectionAsync(difficulty, cancellationToken);

    /// <summary>True when the character has been in <paramref name="act"/> (a waypoint of it on record, or the character stands in it).</summary>
    public bool HasBeenInAct(ActId act) => Acts.Waypoints.HasBeenInAct(act, CurrentAct);

    /// <summary>The waypoints of <paramref name="act"/>, in its order.</summary>
    public IReadOnlyList<AreaId> WaypointsOf(ActId act) => Acts.Waypoints.WaypointsOf(act);

    /// <summary>True when <paramref name="player"/> has the waypoint of <paramref name="area"/>.</summary>
    public bool HasWaypoint(MainPlayer player, AreaId area) => Acts.Waypoints.Has(player, area);

    /// <summary>Waits up to <paramref name="seconds"/> through a cinematic until the character stands in <paramref name="area"/>, skipping it; true when the character does.</summary>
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
    public Task ProofQuestLogAsync(string moment, CancellationToken cancellationToken = default) => Acts.QuestLog.TakeAsync(moment, cancellationToken);

    /// <summary>
    /// An item the character can wear that <paramref name="fits"/> handed to <paramref name="giver"/>'s anvil and accepted for the
    /// reward of <paramref name="quest"/> (<paramref name="what"/>: Charsi's imbue, Larzuk's sockets, Anya's
    /// personalizing); false when it could not be.
    /// </summary>
    public Task<bool> AnvilAsync(QuestId quest, MonsterId giver, string what, Func<Item, bool> fits, CancellationToken cancellationToken = default) =>
        Acts.Anvil.AnvilAsync(quest, giver, what, fits, cancellationToken);

    /// <summary>Opens a town portal where the character stands; false when none opened.</summary>
    public Task<bool> OpenPortalHereAsync(CancellationToken cancellationToken = default) => Acts.Portal.OpenPortalHereAsync(cancellationToken);

    /// <summary>From town, back through their portal to <paramref name="area"/> when it leads there; false when the character did not go.</summary>
    public Task<bool> ReturnThroughPortalAsync(AreaId area, CancellationToken cancellationToken = default) => Acts.Portal.ReturnThroughPortalAsync(area, cancellationToken);

    /// <summary>Opens the inventory panel.</summary>
    public Task OpenInventoryAsync(CancellationToken cancellationToken = default) => Acts.Panels.OpenInventoryAsync(cancellationToken);

    /// <summary>Right-clicks <paramref name="item"/> in the inventory panel shown (a potion drunk).</summary>
    public void RightClickInInventory(Item item) => Acts.Panels.RightClickInInventory(item);

    /// <summary>Closes every panel open.</summary>
    public void ClosePanels() => Acts.Panels.ClosePanels();

    /// <summary>Puts down what is on the cursor (into the inventory, else at their feet).</summary>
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

    /// <summary>The mana (percent) wanted before a boss, and the least a build that lives on mana goes to one with when no mana potion is left.</summary>
    public const int ManaForABoss = 70, LeastManaForABoss = 50;

    /// <summary>
    /// The casts of its main attack a build that fights from afar goes to a boss and their pack with, in its mana and its potions.
    /// </summary>
    // (The Infector of Souls called with some ten in hand, twice in ten minutes: out of mana 5 and 8 s into the fight with their nine Venom Lords,
    // dead once and driven out once; run4003 13:48:56 and run4004 13:56:36, 24 December 2026. A Venom Lord took 2.5 casts, of 50 killed that day.)
    public const int CastsForABoss = 25;

    /// <summary>The casts of its main attack any build that lives on mana goes to the Ancients with, who are whole again after a trip for more.</summary>
    // (Brakka's War Cries, all three in reach of most: 46 with one dead and one at 21 %, 88 with one dead and one at 7 %, both times out of mana;
    // run4151 08:05:10-08:08:54, 26 December 2026. As many as a full stock pays for, with what comes back by itself.)
    internal const int CastsForTheAncients = 60;

    /// <summary>The gold, carried and in the stash, under which no trip is made for healing potions: some five of them.</summary>
    public const int GoldForPotions = Automation.Town.TownTripCheck.GoldForPotions;

    /// <summary>The least time between two trips to town for mana before a boss: one that brought none is not made again at once.</summary>
    public static readonly TimeSpan ManaTripEvery = TimeSpan.FromMinutes(5);

    private DateTimeOffset _manaTrip = DateTimeOffset.MinValue;

    private DateTimeOffset _healingTrip = DateTimeOffset.MinValue;

    // Whom the last such trips were for: another boss is another fight, whose potions are not those already drunk.
    // (To town for the Infector at 23:44:40, and the Grand Vizier called at 23:49:32 with one healing potion left, eight seconds short of the five
    // minutes: none for the mercenary, dead with the Vizier at 85 %; run4040, 24 December 2026.)
    private string? _healingTripFor, _manaTripFor;

    /// <summary>Whether a trip to town for potions is made before <paramref name="boss"/>: not again for the same one before <paramref name="every"/> is over.</summary>
    internal static bool TripDue(string boss, string? lastFor, TimeSpan since, TimeSpan every) => boss != lastFor || since >= every;

    /// <summary>
    /// Mana up before a boss is met; a build that lives on mana, with little of it and no mana potion left, goes to town for more first
    /// (a <see cref="NeedTownException"/>), while the boss is not there yet to strike at them. So does any build with too few healing potions left.
    /// </summary>
    // (Osmund went down to Duriel with 15 % mana and no potion, and with 7 % before it: one golem, one curse, home a second later under
    // Duriel's blows, and it counted as beaten; run3909 10:49:33 and run3910 11:00:08, 23 December 2026.)
    public Task ManaUpForAsync(string boss, CancellationToken cancellationToken = default) => ManaUpForAsync(boss, CastsForABoss, cancellationToken);

    /// <summary>As above, with the mana for <paramref name="casts"/> of the main attack; past <see cref="CastsForABoss"/> it is asked of every build that lives on mana.</summary>
    internal async Task ManaUpForAsync(string boss, int casts, CancellationToken cancellationToken)
    {
        // (The town asked first, before the wait for mana to come back, which drinks what is left: that potion is the fight's.)
        StockUpFor(boss, ManaTripEvery, casts);
        if (await TopUpManaAsync(ManaForABoss, cancellationToken).ConfigureAwait(false) || !Profile.UsesMana)
            return;
        var now = Clock.Time.GetUtcNow();
        if (!WantsManaFirst(Player().ManaPercent ?? 100, _reader.ReadInventory()) || !TripDue(boss, _manaTripFor, now - _manaTrip, ManaTripEvery))
            return;
        (_manaTrip, _manaTripFor) = (now, boss);
        throw new NeedTownException($"{Player().ManaPercent}% mana and no mana potion left, too little for {boss}: to town for more first.");
    }

    /// <summary>
    /// To town (a <see cref="NeedTownException"/>) with too few healing potions for <paramref name="boss"/>, or, a build that fights from afar with
    /// its mana, too little mana in the pool and the potions; nothing with enough of both, or with no gold for more.
    /// </summary>
    /// <param name="boss">Who comes next, for the log.</param>
    /// <param name="every">The least time since the last such trip.</param>
    public void StockUpFor(string boss, TimeSpan every) => StockUpFor(boss, every, CastsForABoss);

    private void StockUpFor(string boss, TimeSpan every, int casts)
    {
        // (Aldren went down to Duriel with two healing potions and no rejuvenation, 10,000 gold in the stash: none for the mercenary, dead a second
        // later, and home after 6 s; run3954 21:26:41, 23 December 2026.)
        var began = Clock.Time.GetUtcNow();
        if (Player() is var player && (player.GetStat(StatId.Gold) ?? 0) + (player.GetStat(StatId.StashGold) ?? 0) >= GoldForPotions
            && WantsHealingFirst(Profile, _reader.ReadInventory()) && TripDue(boss, _healingTripFor, began - _healingTrip, every))
        {
            (_healingTrip, _healingTripFor) = (began, boss);
            throw new NeedTownException($"Too few healing potions left for {boss}: to town for more first.");
        }

        if (Profile.UsesMana && (Profile.Style.FightsFromAfar || casts > CastsForABoss) && Acts.Costs?.MainAttackCost(player) is > 0 and var cost
            && (player.GetStat(StatId.Gold) ?? 0) + (player.GetStat(StatId.StashGold) ?? 0) >= GoldForPotions && TripDue(boss, _manaTripFor, began - _manaTrip, every)
            && ManaInHand(player, _reader.ReadInventory(), new Survival.PotionEffects(Data)) is var inHand && inHand < casts * cost
            // (Not with no place for more: back from the summit for 59 casts of the 60 asked, 16 potions in the belt; run4264 16:03:42, 27 December 2026. By the belt as it
            // is laid out now, not the profile's: a column of rejuvenations had taken one of the two of mana, and the trip was made again, run4266 16:22:07.)
            && Acts.TownHasMana?.Invoke() != false)
        {
            (_manaTrip, _manaTripFor) = (began, boss);
            throw new NeedTownException($"Mana for {inHand / cost:0} casts in the pool and the potions, too little for {boss} and their pack: to town for more first.");
        }
    }

    /// <summary>
    /// True with fewer healing and rejuvenation potions, in the belt and the bag, than half of what the profile's healing columns hold, and
    /// for a build that takes a boss's blows at arm's length a column more.
    /// </summary>
    public static bool WantsHealingFirst(CharacterProfile profile, Inventory inventory)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(inventory);
        var least = profile.Belt.HealingColumns * inventory.Belt.Rows / 2 + (profile.Style.FightsFromAfar ? 0 : inventory.Belt.Rows);
        return Automation.Town.TownTripCheck.HealingCarried(inventory) < least;
    }

    /// <summary>The mana they have, with what the mana potions in the belt and the bag give them.</summary>
    internal static double ManaInHand(MainPlayer player, Inventory inventory, Survival.PotionEffects effects) =>
        (player.GetStat(StatId.Mana) ?? 0) + inventory.Belt.Items.Concat(inventory.Items.Where(i => i.Location == ItemLocation.Inventory))
            .Where(i => i.IsManaPotion).Sum(i => effects.Of(i.Class, player.Class)?.Amount ?? 0);

    /// <summary>True with less mana than <see cref="LeastManaForABoss"/> and no potion that gives any, in the belt or the bag.</summary>
    public static bool WantsManaFirst(int mana, Inventory inventory)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        return mana < LeastManaForABoss
            && !inventory.Belt.Items.Concat(inventory.Items.Where(i => i.Location == ItemLocation.Inventory)).Any(i => i.IsManaPotion);
    }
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
public abstract class QuestActivity : IQuestActivity, Goals.INeedsFromTown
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

    /// <summary>Whether the quest ends in a fight with a boss: the town visit before it brings a dead mercenary back for that, when they are paid for.</summary>
    public virtual bool HasBoss => false;

    /// <summary>The level that boss is in, or the last one a waypoint leads towards; null: not said. A dear mercenary who keeps dying is not brought back for one a long walk off.</summary>
    public virtual AreaId? BossLevel => null;

    // (Left dead in town, "they lived less than 10 minutes the last time", and fetched from the Countess's door 85 s later, "their resurrection is paid for": the
    // tower gone down twice; run4191 22:47:22 and 22:48:48, 26 December 2026.)
    /// <inheritdoc/>
    public virtual void BeforeTown()
    {
        if (HasBoss && !Services.QuestState(Quest).IsGoalMet())
            Services.Acts.BossNext?.Invoke(BossLevel);
    }

    // (The way to Act 5's waypoints waited for the level Diablo is fought at.)
    /// <inheritdoc/>
    public virtual bool WaitsForGuideLevel => !IsErrand;

    /// <summary>
    /// True when the quest's fight is itself the best levelling there is (Baal's waves): a try that drives them out still
    /// levels them, so it never sends them to level elsewhere first.
    /// </summary>
    public virtual bool TriesLevelCharacter => false;

    /// <summary>
    /// Whether it can be done whatever the others of its act stand at (the Tainted Sun, not the Seven Tombs, which want the staff first): such a one comes
    /// before levelling for another that proved too hard.
    /// </summary>
    public virtual bool NeedsNoOther => false;

    /// <summary>
    /// Whether all that is left of it is handing something over in the town the character stands in (the jade figurine in their bag, on the docks of Kurast):
    /// such a one comes before every other, a few steps for a reward that would else wait for its turn.
    /// </summary>
    public virtual bool OnlyHandsOver => false;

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
    /// line 1, "Search for their Eye in the Spider Cavern"); 0, none. Its steps may show a further line of their own.
    /// </summary>
    protected virtual int LogLineShown => 0;

    /// <summary>Whether the quest was taken up again (<see cref="QuestServices.Reopened"/>): not done whatever the log says.</summary>
    protected bool IsReopened => !IsErrand && Services.Reopened.Contains(Quest);

    /// <summary>
    /// Keeps the quest's items, then runs its steps: its log line shown, and <see cref="Steps"/> nested, so the goal's panel
    /// shows each journey, walk, fight and talk under the quest.
    /// </summary>
    public async Task RunAsync(ActivityContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        foreach (var item in QuestItems)
            Services.KeepQuestItem(item);
        using (LogLine(LogLineShown))
        {
            await Steps(new QuestContext(this, context, Services), cancellationToken).ConfigureAwait(false);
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
    /// The quest's steps (.claude/rules/flow-and-interrupts.md): its journeys, walks, fights, clicks and talks nested, so
    /// the panel's tree shows each under the quest. A quest written as one overrides it and runs it from
    /// <see cref="RunQuestAsync"/> with <see cref="RunStepsAsync"/>; by default, one step that awaits <see cref="RunQuestAsync"/>.
    /// </summary>
    /// <param name="q">The quest's context.</param>
    /// <param name="cancellationToken">The host's token.</param>
    protected virtual Task Steps(QuestContext q, CancellationToken cancellationToken) => RunQuestAsync(q, cancellationToken);

    /// <summary>Runs <see cref="Steps"/> in a run of the quests' step scope (or the run it is already in): <see cref="RunQuestAsync"/> of a quest written as steps.</summary>
    /// <param name="q">The quest's context.</param>
    /// <param name="cancellationToken">The host's token.</param>
    protected Task RunStepsAsync(QuestContext q, CancellationToken cancellationToken) =>
        Services.Steps.InRun ? Steps(q, cancellationToken) : Services.Steps.RunAsync(ct => Steps(q, ct), cancellationToken: cancellationToken);
}
