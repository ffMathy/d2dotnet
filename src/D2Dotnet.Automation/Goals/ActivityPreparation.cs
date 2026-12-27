using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Build;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Farming;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Wolverine;

namespace D2Dotnet.Automation.Goals;

// Stage 69 (step 20) of the architecture's migration: the SampleBot's QuestRunner's ILegacyGoalRunner members (QuestRunner.Run's
// loop body round each try, Quests.cs, behind the seam since stage 51), with ReadBooksAsync, CollectRewardsAsync and their
// state, moved verbatim with their comments. What it asked of the Bot is the ActivityPreparationRoles; Bot.Log is the
// logger, in the same words; the waits keep their names. Departure, and why: the town visit is sent as VisitTown,
// which clicks through a GameUi of its own (as the town trips' visit does since step 18), not through this one's: the
// calibration of the window's size, all a GameUi keeps, is read from the same store.

/// <summary>The roles the <see cref="ActivityPreparation"/> asks: them and the game's reads, the town's people and visit, the ways out, the proofs.</summary>
public sealed class ActivityPreparationRoles
{
    /// <summary>The game's reads (their level without a safe point, the quest log, the inventory, the monsters).</summary>
    public required GameReader Reader { get; init; }

    /// <summary>Them, read anew (a safe point: the heartbeat's guards run).</summary>
    public required HeartbeatPlayer Player { get; init; }

    /// <summary>The act the character is in.</summary>
    public required IActMap Act { get; init; }

    /// <summary>The grid of their level, its blocked spots forgotten when the character was stuck.</summary>
    public required IPlayerGrid Grid { get; init; }

    /// <summary>The wait after a book read.</summary>
    public required IGameClock Clock { get; init; }

    /// <summary>The aim checked once a run.</summary>
    public required IAimCalibration Aim { get; init; }

    /// <summary>A dialog or shop left open by an earlier run, closed.</summary>
    public required INpcDialogOpener Dialogs { get; init; }

    /// <summary>The act's town, and the way there by waypoint or on foot.</summary>
    public required ITraveler Traveler { get; init; }

    /// <summary>
    /// The commands' bus: the way to town by town portal (<see cref="TakePortalHome"/>), the healing
    /// (<see cref="HealInTown"/>) and the town visit (<see cref="VisitTown"/>).
    /// </summary>
    public required IMessageBus Bus { get; init; }

    /// <summary>Their corpse, picked up in town.</summary>
    public required ICorpsePickup Corpse { get; init; }

    /// <summary>The waypoints the character has, and the towns the character has been in.</summary>
    public required IWaypointRegistry Waypoints { get; init; }

    /// <summary>Their stat and skill points spent.</summary>
    public required IPointSpender Points { get; init; }

    /// <summary>The skills the character casts bound to the game's hotkeys.</summary>
    public required ISkillHotkeys Hotkeys { get; init; }

    /// <summary>The profile the character plays with, read at each ask.</summary>
    public required Func<CharacterProfile> Profile { get; init; }

    /// <summary>Their movement: the skills their ways of moving cast.</summary>
    public required IMovement Movement { get; init; }

    /// <summary>The quest items the pick-up takes too.</summary>
    public required IQuestLoot Loot { get; init; }

    /// <summary>The inventory, where a book is read.</summary>
    public required InventoryPanel Inventory { get; init; }

    /// <summary>The panels' clicks, the preparation's own.</summary>
    public required GameUi Ui { get; init; }

    /// <summary>Their own weapon, taken off for a quest's: worn again before anything else is begun.</summary>
    public required EquipmentService Equipment { get; init; }

    /// <summary>The drop of a boss the character had to leave behind, gone back for; null: none is.</summary>
    public BossLoot? BossLoot { get; init; }

    /// <summary>The rewards' talks, and which still wait.</summary>
    public required QuestRewards Rewards { get; init; }

    /// <summary>The field's mode: no potions while gold is farmed.</summary>
    public required FieldMode FieldMode { get; init; }

    /// <summary>The hook in the game, whose blocked calls are logged; null without one.</summary>
    public IInputHook? Hook { get; init; }

    /// <summary>The retreat to town, and whether the next visit is a quick one.</summary>
    public required Retreat Retreat { get; init; }

    /// <summary>Out of the game and into a new one.</summary>
    public required GameSessionManager Session { get; init; }

    /// <summary>Back to life after a death.</summary>
    public required DeathRecovery Death { get; init; }

    /// <summary>The levelling below the level an activity wants.</summary>
    public required LevellingActivity Levelling { get; init; }

    /// <summary>The run's key moments, pictured.</summary>
    public required ProofTrail Proof { get; init; }

    /// <summary>The quest log, pictured.</summary>
    public required IQuestLogProof QuestLog { get; init; }

    /// <summary>The screenshots of an error.</summary>
    public required IScreenshots Screenshots { get; init; }

    /// <summary>Where an activity's start is told (the panel's title).</summary>
    public required IAutomationEvents Events { get; init; }
}

/// <summary>
/// What comes before each try of an activity, and the ways out of it: the first look at the game, the town chores, the
/// rewards and books, the proofs, the new game, the retreat and the way back to life.
/// </summary>
public sealed partial class ActivityPreparation : IActivityPreparation, ILifeExit
{
    private readonly ActivityPreparationRoles _roles;
    private readonly IReadOnlyList<IActivity> _activities;
    private readonly ILogger _logger;

    /// <summary>A preparation through <paramref name="roles"/>.</summary>
    /// <param name="roles">The roles it asks.</param>
    /// <param name="activities">The run's activities: the quests whose rewards are asked for.</param>
    /// <param name="logger">The log lines.</param>
    public ActivityPreparation(ActivityPreparationRoles roles, IReadOnlyList<IActivity> activities, ILogger<ActivityPreparation>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(roles);
        ArgumentNullException.ThrowIfNull(activities);
        (_roles, _activities) = (roles, activities);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    private MainPlayer Player() => _roles.Player.Player();

    private AreaId Town => _roles.Traveler.Town;

    // The town of a later act the quest is in, whose waypoint the character has (every town's is theirs once the character has been in its act).
    private AreaId? TownAhead(IActivity activity)
    {
        if (activity is not IQuestActivity quest || quest.Quest.Act() is var act && act <= _roles.Act.Act.Act
            || !_roles.Waypoints.HasBeenInAct(act, _roles.Act.Act.Act))
            return null;
        var quests = _roles.Reader.ReadQuests();
        return ChoresTown(act, a => _roles.Waypoints.HasBeenInAct(a, _roles.Act.Act.Act), npc => _roles.Reader.Database.ShopPrices.Asks(npc, quests) ?? 1);
    }

    /// <summary>
    /// Where the chores before a quest of <paramref name="act"/> are done: in its town, or, while the shops there ask more than
    /// the usual price, in the last town before it that the character has been in and whose shops do not.
    /// </summary>
    // (Harrogath asks double until its siege is lifted (npc.txt): 8,800 gold went there on sixteen portals and twenty potions worth half of it,
    // and the character went off to farm for the sword they had come home with the gold for; run4009 15:10:07-24, 24 December 2026.)
    internal static AreaId? ChoresTown(ActId act, Func<ActId, bool> beenIn, Func<MonsterId, double> asks)
    {
        var towns = TownNpcs.All.Where(t => t.Act == act || t.Act < act && beenIn(t.Act)).OrderByDescending(t => t.Act).ToList();
        return (towns.FirstOrDefault(t => asks(t.Potions) <= 1) ?? towns.FirstOrDefault())?.Town;
    }

    // A Book of Skill (Radament's) carried: read (a right click in the inventory), for its skill point.
    private async Task ReadBooksAsync(CancellationToken cancellationToken)
    {
        foreach (var item in (ReadOnlySpan<ItemId>)[ItemId.BookOfSkill, ItemId.HoradricCube, ItemId.StaffOfKings, ItemId.AmuletOfTheViper, ItemId.HoradricStaff,
            ItemId.KhalimsEye, ItemId.KhalimsBrain, ItemId.KhalimsHeart, ItemId.KhalimsFlail, ItemId.KhalimsWill, ItemId.ScrollOfResistance])
            _roles.Loot.KeepQuestItem(item);
        // (And Malah's Scroll of Resistance: +10 to every resistance.)
        if (_roles.Reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Inventory
                && i.Class is ItemId.BookOfSkill or ItemId.ScrollOfResistance) is not { } book)
            return;
        Log($"Reading the {book.Class}.");
        await _roles.Inventory.OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        _roles.Ui.ClickRightPanel(_roles.Inventory.CentreOf(book), right: true);
        // (Until the book is gone, read; 800 ms, the fixed wait it was, caps a click the game did not take.)
        await _roles.Clock.UntilAsync(() => _roles.Reader.ReadInventory().Items.All(i => i.Id != book.Id), TimeSpan.FromMilliseconds(800),
            "QuestRunner.ReadBooks", cancellationToken).ConfigureAwait(false);
        await _roles.Inventory.CloseAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private bool _statesLogged;

    // What the input hook had blocked when last logged.
    private BlockedCalls _blockedLogged;

    // Rewards already asked for in this run: each is asked for once.
    private readonly HashSet<QuestId> _rewardsAsked = [];

    /// <inheritdoc />
    public Task CollectRewardsAsync(CancellationToken cancellationToken = default) => CollectRewards(cancellationToken);

    // The rewards waiting asked for: each talk awaited.
    private async Task CollectRewards(CancellationToken cancellationToken)
    {
        if (Player().Area != Town)
            return;
        // (Stage 69: the activities that count by a quest, as the old list's quests all did.)
        foreach (var quest in _activities.OfType<IQuestActivity>())
        {
            var status = _roles.Reader.ReadQuests().GetValueOrDefault(quest.Quest);
            // (Only the givers of this town: a reward left in an earlier act waits for a trip back there.)
            // (Nor one given on an anvil: run 1059 talked to Larzuk and Anya eleven times for nothing.)
            if (quest.RewardGivers.Count == 0 || QuestRewards.IsGivenOnAnAnvil(quest.Quest) || QuestRewards.IsGivenByTheJourney(quest.Quest) || (status & QuestStatus.RewardPending) == 0 || quest.Quest.Act() != _roles.Act.Act.Act
                || !_rewardsAsked.Add(quest.Quest))
                continue;
            Log($"{quest.Quest}: the reward is waiting ({status}); talking to {string.Join(", ", quest.RewardGivers)}.");
            foreach (var giver in quest.RewardGivers)
            {
                await _roles.Rewards.TalkAsync(giver, cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            await _roles.QuestLog.TakeAsync($"{quest.Quest} reward", cancellationToken).ConfigureAwait(false);
        }
    }

    // (Stage 59: by the activity, not the old quest it adapts, so the GameAgent's library activities run through the same
    // runner: the same title, the same gold farming, the same id in the pictures' names for every adapted quest.)

    /// <inheritdoc />
    public int? ReadLevel() => _roles.Reader.ReadMainPlayer()?.Level;

    /// <inheritdoc />
    public int Level() => Player().Level;

    /// <inheritdoc />
    public void Trying(IActivity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);
        // (The overlay's panel names it at its top: stage 68, the ActivityStarted its CharacterPanel takes, was Overlay.Quest.)
        _roles.Events.Publish(new ActivityStarted(activity.Title));
        // Gold farming: no potions bought or drunk, its town chores included.
        _roles.FieldMode.NoPotions = activity is IFundsActivity;
        // Begun before and not done: the same way once more, past the plain chests on it. A gold hunt opens them all.
        // (Eight tries' ways through the Durance of Hate, 26 December 2026: 1 to 5 s a chest, one in three empty, and five times a pack that came
        // for the character at one; run4132-run4134, driven out four times before its third level.)
        _roles.FieldMode.LeavesPlainChests = !_begun.Add(activity) && activity is not IFundsActivity;
        if (_roles.Hook?.Blocked is { } blocked && blocked != _blockedLogged)
        {
            _blockedLogged = blocked;
            Log($"Input hook: the game asked {blocked.CursorMoves} times to move the cursor, {blocked.CursorClips} to clip it, {blocked.FocusGrabs} to take the focus; all blocked.");
        }
    }

    /// <inheritdoc />
    public Task PrepareAsync(IActivity activity, bool choresDone, CancellationToken cancellationToken = default) =>
        PrepareCore(activity, choresDone, cancellationToken);

    /// <summary>Its checkpoints (.claude/rules/flow-and-interrupts.md): the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(); init => _steps = value; }

    private StepScope? _steps;

    // What was tried since the bot started.
    private readonly HashSet<IActivity> _begun = [];

    private async Task PrepareCore(IActivity activity, bool choresDone, CancellationToken cancellationToken)
    {
        if (!_calibrated)
        {
            await _roles.Dialogs.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false); // a dialog or shop left open by an earlier run
            _roles.Aim.Calibrate();
            _calibrated = true;
        }

        // (Hurt out in the field, a stopped run, is no case of its own: home by portal as any start out of town, the survival
        // check deciding on the way whether what is about leaves the time for it.)
        // A run that starts out in the field (the bot started again mid-game): to town first, so the town chores
        // look at what any quest needs before it, as they do in a new game (which starts in town) and on every
        // later quest. Run2592, started again in the Pit mid gold farming, went from there straight to Khalim's
        // Will with no mercenary (the chores' "Gold farming first: a mercenary" went with the old process) and
        // died at the High Council 8 s into Travincal.
        // With no tome or scroll, or a portal that does not take them, the way the act gives (a waypoint, the walk,
        // else a new game, which starts in town); checked done only once the character is there, so a retreat or a death on
        // the way checks again.
        if (!_startChecked)
        {
            var startArea = Player().Area;
            bool home = default;
            if (startArea != Town)
            {
                home = await _roles.Bus.InvokeAsync<bool>(new TakePortalHome("started out of town: to town for the chores first"), cancellationToken).ConfigureAwait(false);
            }

            if (startArea != Town && !home)
            {
                Log($"Started out of town in {startArea}, and no town portal took them: to {Town} by waypoint or on foot for the town chores first.");
                await _roles.Bus.InvokeAsync(new Navigation.TravelTo(Town), cancellationToken).ConfigureAwait(false);
            }
            if (Player().Area != startArea)
                Log($"Started out of town: in {Player().Area} for the town chores first.");
            _startChecked = Player().Area == Town;
        }
        if (Player().Area == Town)
        {
            await _roles.Corpse.PickUpCorpseAsync(cancellationToken: cancellationToken).ConfigureAwait(false); // a corpse a new game brought to town
            RememberTown();
        }

        if (!_statesLogged)
        {
            _statesLogged = true;
            var states = _roles.Reader.ReadQuests();
            Log("Quest log: " + string.Join(", ", Enum.GetValues<QuestId>().Select(q => $"{q} {states.GetValueOrDefault(q)}")) + ".");
            Log(_roles.Rewards.Line());
            // How long the reads the fight repeats take (a slow one delays every reaction).
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < 20; i++)
                _roles.Reader.ReadMonsters();
            var monstersMs = watch.Elapsed.TotalMilliseconds / 20;
            watch.Restart();
            for (var i = 0; i < 20; i++)
                _roles.Grid.GridHere();
            var gridMs = watch.Elapsed.TotalMilliseconds / 20;
            watch.Restart();
            for (var i = 0; i < 20; i++)
                Player();
            var playerMs = watch.Elapsed.TotalMilliseconds / 20;
            watch.Restart();
            // (The inventory with the stash: a town visit's decisions read it again and again, 0.4 s of "deciding" at Ormus.)
            for (var i = 0; i < 5; i++)
                _roles.Reader.ReadInventory();
            var inventoryMs = watch.Elapsed.TotalMilliseconds / 5;
            watch.Restart();
            _roles.Proof.Proof("timing", log: false);
            var proofMs = watch.Elapsed.TotalMilliseconds;
            Log($"Timings: ReadMonsters {monstersMs:F1} ms, GridHere {gridMs:F1} ms, Player {playerMs:F1} ms, ReadInventory {inventoryMs:F1} ms ({_roles.Reader.ReadInventory().Items.Count} items), a screenshot {proofMs:F0} ms ({_roles.Reader.ReadMonsters().Count} monsters).");
            var me = Player();
            Log($"Level {me.Level}: strength {me.BaseStats.GetValue(StatId.Strength)}, dexterity {me.BaseStats.GetValue(StatId.Dexterity)}, "
                + $"vitality {me.BaseStats.GetValue(StatId.Vitality)}, energy {me.BaseStats.GetValue(StatId.Energy)}; life {me.GetStat(StatId.MaxLife)}, "
                + $"mana {me.GetStat(StatId.MaxMana)}; resistances fire {me.GetStat(StatId.FireResist) ?? 0}, cold {me.GetStat(StatId.ColdResist) ?? 0}, "
                + $"lightning {me.GetStat(StatId.LightningResist) ?? 0}, poison {me.GetStat(StatId.PoisonResist) ?? 0}; "
                + $"faster cast rate {me.GetStat(StatId.FasterCastRate) ?? 0}.");
            Log("Skills: " + string.Join(", ", Player().Skills.Where(k => k.Value.Learned > 0)
                .OrderByDescending(k => k.Value.Level).Select(k => $"{k.Key} {k.Value.Level}")) + ".");
            Log("Waypoints missing: " + string.Join(", ", Enum.GetValues<ActId>().Where(a => _roles.Waypoints.HasBeenInAct(a, _roles.Act.Act.Act))
                .SelectMany(a => _roles.Waypoints.WaypointsOf(a)).Where(w => !_roles.Waypoints.Has(Player(), w))) + ".");
        }
        // Their own weapon first: whatever comes next is walked and fought with it (a quest that wants Khalim's Will or the
        // hammer takes it up again at the orb or the forge).
        if (_roles.Equipment.HasOldWeapon)
            await _roles.Equipment.PutBackAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        // Healed after the town visit when one follows: its shop trip talks to the healer anyway (the potion seller in four
        // towns of five), and a talk before it was a second walk to the same one (Jamella at 06:00:01 to heal, again at
        // 06:00:12 for potions, 4 s, run2737).
        var visitFollows = Player().Area == Town && !choresDone;
        if (visitFollows)
            (activity as INeedsFromTown)?.BeforeTown();
        if (!visitFollows)
        {
            await _roles.Bus.InvokeAsync(new HealInTown(), cancellationToken).ConfigureAwait(false);
        }
        await _roles.Points.SpendPointsAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        await _roles.Hotkeys.EnsureBoundAsync(SkillTableAttack.SkillsToBind(_roles.Profile(), _roles.Movement.RequiredSkills, Player()), cancellationToken: cancellationToken).ConfigureAwait(false);
        await CollectRewards(cancellationToken).ConfigureAwait(false);
        await ReadBooksAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        _roles.Events.Publish(new RewardsWaiting([.. _roles.Rewards.Waiting().Select(QuestRewards.NameOf)]));
        if (Player().Area == Town && !choresDone && TownAhead(activity) is { } ahead)
        {
            // The visit in the town of the act the quest is in, when the character has been there: its shops sell what that act
            // needs. (A new game put Sereth in the Rogue Encampment on their way to Diablo: Akara sells Minor potions only
            // (misc.txt: Greater ones from Jamella and Malah), their six mana potions were gone two minutes into the River
            // of Flame, and the character fought on at 0 mana; run3766, 21 December 2026.)
            // (The act's own shops, or those of the act before it where they ask less.)
            Log(ahead == Town ? $"The town chores here in {Town}: the shops where the quest is ask more."
                : $"The town chores in {ahead}, not in {Town}: its shops have what the quest's act needs.");
            if (ahead != Town)
                await _roles.Bus.InvokeAsync(new Navigation.TravelTo(ahead), cancellationToken).ConfigureAwait(false);
        }

        if (Player().Area == Town && !choresDone)
        {
            await _roles.Bus.InvokeAsync(new VisitTown(_roles.Retreat.QuickReturn ? TownVisitProfile.Quick : TownVisitProfile.Full), cancellationToken).ConfigureAwait(false);
        }
        _roles.Retreat.QuickReturn = false;
        if (visitFollows)
        {
            await _roles.Bus.InvokeAsync(new HealInTown(), cancellationToken).ConfigureAwait(false);
        }
        // A boss dead, their drop not yet picked up when the character had to go: back for it, healed, before anything else (and before
        // another portal or another game takes it from them).
        if (_roles.BossLoot is { } loot)
        {
            await loot.GoBackAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    // Records the town the character stands in (a town's waypoint is always active): the character has been in its act. (Bot.RememberTown.)
    private void RememberTown()
    {
        if (Player().Area is var area && area.IsTown())
            _roles.Waypoints.Remember(area);
    }

    /// <inheritdoc />
    public Task LevelUpAsync(int level, CancellationToken cancellationToken = default) => _roles.Levelling.LevelUpAsync(level, cancellationToken);

    /// <inheritdoc />
    public void Starting(IActivity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);
        _roles.Proof.Proof($"{QuestRunner.IdOf(activity)} start");
        // (The overlay's panel names it at its top: stage 68, the ActivityStarted its CharacterPanel takes, was Overlay.Quest.)
        _roles.Events.Publish(new ActivityStarted(activity.Title));
        _roles.Levelling.ActivityStarting();
    }

    /// <inheritdoc />
    public Task CompletedAsync(IActivity activity, CancellationToken cancellationToken = default) => _roles.QuestLog.TakeAsync($"{QuestRunner.IdOf(activity)} done", cancellationToken);

    /// <inheritdoc />
    public Task ExitAndRetryAsync(string reason, CancellationToken cancellationToken = default) => _roles.Session.ExitAndRetryAsync(reason, cancellationToken: cancellationToken);

    /// <inheritdoc />
    public Task<bool> ExitForLifeAsync(string reason, CancellationToken cancellationToken = default) => _roles.Session.ExitForLifeAsync(reason, cancellationToken: cancellationToken);

    /// <inheritdoc />
    public Task RetreatAsync(string reason, CancellationToken cancellationToken = default) => _roles.Retreat.ToTownAsync(reason, cancellationToken: cancellationToken);

    /// <inheritdoc />
    public Task GoOnErrandAsync(string reason, CancellationToken cancellationToken = default) => _roles.Retreat.GoOnErrandAsync(reason, cancellationToken);

    /// <inheritdoc />
    public Task RespawnAsync(CharacterDiedException death, CancellationToken cancellationToken = default) => _roles.Death.RespawnAsync(death, cancellationToken: cancellationToken);

    /// <inheritdoc />
    public void ClearWalkBlocks() => _roles.Grid.GridHere().ClearBlocks();

    /// <inheritdoc />
    public void Screenshot(string reason) => _roles.Screenshots.ScreenshotLater(reason);

    // Whether the bot's place on the screen was measured in this run (a difficulty's), and whether the run's start out of
    // town was looked at (Prepare): QuestRunner.Run's locals, set again at each difficulty's run.
    private bool _calibrated;
    private bool _startChecked;

    /// <inheritdoc />
    public void BeginRun()
    {
        _calibrated = false;
        _startChecked = false;
    }

    private void Log(string line) => Log(_logger, line);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
