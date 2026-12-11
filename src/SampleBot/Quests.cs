using D2Dotnet;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Farming;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Game;

/// <summary>One quest the bot can do.</summary>
internal interface IQuest
{
    QuestId Id { get; }

    /// <summary>The character level the bot wants before trying the quest; below it, it levels in the act's wilderness first.</summary>
    int MinimumLevel { get; }

    /// <summary>True when there is nothing left for the bot to do: the quest is done, or its goal is (and only the reward is left).</summary>
    bool IsDone(Bot bot);

    /// <summary>Who gives the reward once the goal is met (talked to while the log says it is pending), or null.</summary>
    MonsterId[] RewardGivers => [];

    /// <summary>What the task is, for the log and the overlay (the bot's own tasks borrow a quest's id).</summary>
    string Title => Id.ToString();

    void Run(Bot bot);
}

/// <summary>
/// A quest whose goal is to clear a level (the Den of Evil) or to kill one monster in it (Blood Raven in the Burial
/// Grounds): travel there, explore the level until the goal is met, and go back to the quest giver, whose talk moves the
/// quest log on (the game shows a kill in the log only after that, or after a new game).
/// </summary>
internal sealed class ClearAreaQuest(QuestId id, AreaId area, int minimumLevel, MonsterId giver, MonsterId? boss = null, string? superUnique = null) : IQuest
{
    public QuestId Id => id;

    public int MinimumLevel => minimumLevel;

    public bool IsDone(Bot bot) => GoalMet(bot.Reader.ReadQuests().GetValueOrDefault(id));

    // The giver has the reward once the goal is met (Tyrael's two skill points for Izual, Atma's for Radament).
    public MonsterId[] RewardGivers => [giver];

    // The goal is met once the quest log has moved on to the reward (or the quest is done).
    // (The rule moved to D2Dotnet.Game.QuestStatusExtensions.IsGoalMet, stage 11.)
    private static bool GoalMet(QuestStatus status) => status.IsGoalMet();

    public void Run(Bot bot)
    {
        var name = boss?.ToString() ?? superUnique;
        Bot.Log($"{id}: to {area}{(name is not null ? $" for {name}" : "")}.");
        bot.TravelTo(area);
        if (name is not null)
        {
            // Explore until the boss is in sight, then fight it. A super unique of a common class (the Countess, a Dark
            // Stalker) is the level's only super unique.
            // A super unique named: that one, by its superuniques.txt name (Shenk, not Dac Farren in the same level);
            // else, or when the table does not know the name, the level's super unique.
            bool Named(Monster m) => m.SuperUniqueId is { } su && bot.Data.SuperUniques.Find(su) is { } info
                && string.Equals(info.Code.Replace(" ", ""), superUnique!.Replace(" ", ""), StringComparison.OrdinalIgnoreCase);
            var known = superUnique is not null && bot.Data.SuperUniques.Any(s => string.Equals(s.Code.Replace(" ", ""),
                superUnique.Replace(" ", ""), StringComparison.OrdinalIgnoreCase));
            if (superUnique is not null && !known)
                Bot.Log($"Warning: no super unique named {superUnique} in superuniques.txt: any super unique counts as the boss.");
            bool IsBoss(Monster m) => m.IsEnemy && (boss is { } target ? m.Class == target
                : m.Type == MonsterType.SuperUnique && (!known || Named(m)));
            // Where the level places the boss (Izual): straight there, by teleport past the packs, not room by room.
            if (boss is { } placed && bot.PresetMonster(placed) is { } lair)
            {
                Bot.Log($"{name} is placed at {lair}: going there.");
                bot.GoTo(lair, arriveWithin: 20, until: () => bot.Reader.ReadMonsters().Any(IsBoss));
            }

            // A super unique the level places (Shenk at the Bloody Foothills' far end, never seen in two explorations of
            // all its rooms): straight there too. Presets name one as monstats.txt's row count plus its row.
            if (superUnique is not null && known
                && bot.Data.SuperUniques.FirstOrDefault(s => string.Equals(s.Code.Replace(" ", ""), superUnique.Replace(" ", ""), StringComparison.OrdinalIgnoreCase)) is { } su
                && bot.Act[bot.Player().Area] is { } here
                && here.Presets.FirstOrDefault(p => p.Kind == D2Dotnet.Maps.PresetKind.Npc && p.ClassId == bot.Data.Monsters.Count + su.Index) is { } spot
                && spot != default)
            {
                var at = here.ToWorld(spot.Position);
                Bot.Log($"{name} is placed at {at}: going there.");
                bot.GoTo(at, arriveWithin: 20, until: () => bot.Reader.ReadMonsters().Any(IsBoss));
            }
            else if (superUnique is not null)
            {
                Bot.Log($"{name}: no preset places it (super unique presets here: {string.Join(", ", bot.Act[bot.Player().Area].Presets.Where(p => p.Kind == D2Dotnet.Maps.PresetKind.Npc && p.ClassId >= bot.Data.Monsters.Count).Select(p => p.ClassId - bot.Data.Monsters.Count))}).");
            }

            bot.ExploreLevel(until: () => bot.Reader.ReadMonsters().Any(IsBoss));
            Boss.Fight(bot, IsBoss, name);
        }
        else
        {
            bot.ExploreLevel();
        }

        if (!IsDone(bot))
        {
            Bot.Log($"{id}: explored {area}; back to {giver} for the quest log.");
            bot.TravelTo(bot.Town, fight: true);
            bot.TalkTo(giver, speech: 6);
            bot.Proof($"talked to {giver}");
        }

        Bot.Log(IsDone(bot) ? $"{id}: the goal is met." : $"{id}: the quest log has not moved on.");
        bot.Proof(IsDone(bot) ? $"{id} goal met" : $"{id} not done");
    }
}

/// <summary>
/// The Search for Cain: the Scroll of Inifuss from the tree in the Dark Wood, Akara reads it (it becomes the Key to the
/// Cairn Stones), the five stones in the Stony Field open a portal to Tristram, and Cain's cage there is opened.
/// </summary>
internal sealed class SearchForCainQuest : IQuest
{
    private static readonly ObjectId[] Stones =
    [
        ObjectId.CairnStoneAlpha, ObjectId.CairnStoneBeta, ObjectId.CairnStoneGamma,
        ObjectId.CairnStoneDelta, ObjectId.CairnStoneLambda, ObjectId.CairnStoneTheta,
    ];

    public QuestId Id => QuestId.Act1TheSearchForCain;

    // "Visit Cain and Akara in the Rogue Encampment": Akara gives the reward.
    public MonsterId[] RewardGivers => [MonsterId.Akara];

    // Rakanishu, lightning enchanted, guards the Cairn Stones: the bot leaves him alone below Bot.DeadlyBelowLevel. The
    // levelling guides send characters to Tristram from about level 5, so the quest comes as early as that allows.
    public int MinimumLevel => Bot.DeadlyBelowLevel;

    // Done once Cain is free: the quest log moves on to the reward (Cain is then in the camp).
    public bool IsDone(Bot bot) =>
        bot.Reader.ReadQuests().GetValueOrDefault(Id) is var status
        && (status.IsCompleted() || (status & (QuestStatus.RewardGranted | QuestStatus.RewardPending)) != 0);

    public void Run(Bot bot)
    {
        bot.QuestItems.Add(ItemId.ScrollOfInifuss);
        Bot.Log($"{Id}: status {bot.Reader.ReadQuests().GetValueOrDefault(Id)} ({(ushort)bot.Reader.ReadQuests().GetValueOrDefault(Id):X4}).");
        if (bot.Player().Area != AreaId.Tristram)
        {
            // Once the stones opened, the key is gone and the stones open again without it (in any later game).
            if (!bot.HasItem(ItemId.ScrollOfInifuss) && !bot.HasItem(ItemId.KeyToTheCairnStones) && !StonesOpened(bot))
            {
                // Neither the scroll nor its key, the stones perhaps opened before unnoticed (in Nightmare the key was
                // gone after a try the bot took for failed, and the tree gave nothing in any later game): the stones
                // first, the tree only when they stay shut.
                try
                {
                    Bot.Log("Neither the scroll nor the key: trying the Cairn Stones without them first.");
                    OpenThePortal(bot);
                    FreeCain(bot);
                    return;
                }
                catch (BotStopped shut)
                {
                    Bot.Log($"{shut.Message} The scroll, then.");
                }

                FetchTheScroll(bot);
            }
            if (bot.HasItem(ItemId.ScrollOfInifuss))
            {
                Bot.Log("Taking the Scroll of Inifuss to Akara.");
                bot.TravelTo(AreaId.RogueEncampment);
                bot.TalkTo(MonsterId.Akara, speech: 4);
            }

            OpenThePortal(bot);
        }

        FreeCain(bot);
    }

    private static void FetchTheScroll(Bot bot, bool retried = false)
    {
        Bot.Log("Fetching the Scroll of Inifuss from the tree in the Dark Wood.");
        bot.TravelTo(AreaId.DarkWood);
        var tree = bot.PresetPosition(ObjectId.InifussTree) ?? throw new BotStopped("The Dark Wood has no Tree of Inifuss.");
        bot.WalkTo(bot.GridHere(), tree, arriveWithin: 8, fight: true);
        bot.FightNearby(Bot.FightRange);
        if (!bot.UseObject(ObjectId.InifussTree, until: () => bot.Reader.ReadInventory().Items.Any(i => i.Class == ItemId.ScrollOfInifuss)))
        {
            // The tree gives its scroll once a game (in Nightmare the scroll was gone after a try at the stones, and the
            // tree gave nothing more in that game): a new game, and the tree again.
            if (retried)
                throw new BotStopped("Could not use the Tree of Inifuss, in a new game too.");
            Bot.Log("The Tree of Inifuss gave nothing (used in this game): a new game, and the tree again.");
            bot.Session.NewGame();
            FetchTheScroll(bot, retried: true);
            return;
        }
        Clock.Sleep(TimeSpan.FromMilliseconds(500), "SearchForCainQuest.FetchTheScroll");
        bot.PickUpNearby();
        if (!bot.HasItem(ItemId.ScrollOfInifuss))
            throw new BotStopped("The Scroll of Inifuss is not in the inventory.");
    }

    // The character opened the Cairn Stones once: a file per character and difficulty, as the quest status bits for it are
    // not known. (Per difficulty: in Nightmare the stones stayed shut for a key the file said was spent in Normal.)
    // (cairn-stones-<character>[-<difficulty>].txt, BotStores.QuestProgress.)
    private static bool StonesOpened(Bot bot) => BotStores.QuestProgress.CairnStonesOpened(bot.Player().Name, bot.Act.Difficulty);

    private static void MarkStonesOpened(Bot bot) =>
        BotStores.QuestProgress.MarkCairnStonesOpened(bot.Player().Name, bot.Act.Difficulty,
            $"{bot.Reader.ReadQuests().GetValueOrDefault(QuestId.Act1TheSearchForCain)}");

    /// <summary>Goes to Tristram through the Cairn Stones' portal (opening it when it is not open): for Tristram runs.</summary>
    public static void EnterTristram(Bot bot)
    {
        if (bot.Player().Area != AreaId.Tristram)
            OpenThePortal(bot);
    }

    private static void OpenThePortal(Bot bot)
    {
        Bot.Log("Opening the portal at the Cairn Stones.");
        bot.TravelTo(AreaId.StonyField);
        var stones = bot.PresetPosition(ObjectId.CairnStoneAlpha) ?? throw new BotStopped("The Stony Field has no Cairn Stones.");
        bot.WalkTo(bot.GridHere(), stones, arriveWithin: 8, fight: true);
        bot.FightNearby(25); // Rakanishu and his pack guard the stones

        // Touch every stone, in rounds, until the red portal stands among them.
        for (var round = 0; round < 3 && !bot.Reader.ReadObjects().Any(o => o.IsRedPortal); round++)
        {
            // (Only the stones not lit yet: in Nightmare three stayed dark through three rounds of every stone, a lit
            // one touched again perhaps going dark.)
            var modes = Stones.ToDictionary(c => c, c => bot.Reader.ReadObjects().FirstOrDefault(o => o.Class == c)?.Mode);
            Bot.Log($"Cairn Stones, round {round + 1}: {string.Join(", ", modes.Select(m => $"{m.Key} {m.Value?.ToString() ?? "unseen"}"))}.");
            foreach (var stone in Stones.Where(c => modes[c] is null or 0))
            {
                bot.UseObject(stone, until: () => bot.Reader.ReadObjects().FirstOrDefault(o => o.Class == stone) is { Mode: not 0 });
                Clock.Sleep(TimeSpan.FromMilliseconds(300), "SearchForCainQuest.OpenThePortal");
            }

            Clock.Sleep(TimeSpan.FromMilliseconds(1500), "SearchForCainQuest.OpenThePortal");
        }

        if (!bot.Reader.ReadObjects().Any(o => o.IsRedPortal))
        {
            Bot.Log($"Cairn Stones at the end: {string.Join(", ", Stones.Select(c => $"{c} {bot.Reader.ReadObjects().FirstOrDefault(o => o.Class == c)?.Mode.ToString() ?? "unseen"}"))}; "
                + $"the scroll {(bot.HasItem(ItemId.ScrollOfInifuss) ? "carried" : "not carried")}, the key {(bot.HasItem(ItemId.KeyToTheCairnStones) ? "carried" : "not carried")}.");
            throw new BotStopped("Touched the Cairn Stones, but no portal opened.");
        }
        MarkStonesOpened(bot);
        Bot.Log("Entering the portal to Tristram.");
        bot.UseObject(ObjectId.PermanentTownPortal, until: () => bot.Reader.ReadMainPlayer()?.Area == AreaId.Tristram);
        if (!bot.WaitForArea(AreaId.Tristram, seconds: 10))
            throw new BotStopped("The portal did not lead to Tristram.");
    }

    private void FreeCain(Bot bot)
    {
        Bot.Log("Freeing Cain in Tristram.");
        var cage = bot.PresetPosition(ObjectId.CainGibbet) ?? throw new BotStopped("Tristram has no cage for Cain.");
        bot.WalkTo(bot.GridHere(), cage, arriveWithin: 8, fight: true);
        bot.FightNearby(25);
        if (!bot.UseObject(ObjectId.CainGibbet, until: () => IsDone(bot)))
            Bot.Log("Clicked Cain's cage, but the quest log has not moved on yet.");
        bot.TravelTo(AreaId.RogueEncampment);
    }
}

/// <summary>
/// Tools of the Trade: the Horadric Malus lies on its stand in the Barracks (a click on the stand drops it); Charsi takes
/// it back.
/// </summary>
internal sealed class ToolsOfTheTradeQuest : IQuest
{
    public QuestId Id => QuestId.Act1ToolsOfTheTrade;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) =>
        bot.Reader.ReadQuests().GetValueOrDefault(Id) is var status
        && (status.IsCompleted() || (status & (QuestStatus.RewardGranted | QuestStatus.RewardPending)) != 0);

    public void Run(Bot bot)
    {
        bot.QuestItems.Add(ItemId.HoradricMalus);
        if (!bot.HasItem(ItemId.HoradricMalus))
        {
            Bot.Log("Fetching the Horadric Malus from the Barracks.");
            bot.TravelTo(AreaId.Barracks);
            var stand = bot.PresetPosition(ObjectId.Malus) ?? throw new BotStopped("The Barracks have no Malus.");
            bot.WalkTo(bot.GridHere(), stand, arriveWithin: 8, fight: true);
            bot.FightNearby(25); // the Smith guards it
            bot.Proof("at the Malus");
            bot.UseObject(ObjectId.Malus, until: () => bot.Reader.ReadInventory().Items.Any(i => i.Class == ItemId.HoradricMalus));
            Clock.Sleep(TimeSpan.FromMilliseconds(500), "ToolsOfTheTradeQuest.Run");
            bot.PickUpNearby();
            if (!bot.HasItem(ItemId.HoradricMalus))
                throw new BotStopped("The Horadric Malus is not in the inventory.");
        }

        Bot.Log("Taking the Horadric Malus to Charsi.");
        bot.TravelTo(bot.Town);
        bot.TalkTo(MonsterId.Charsi, speech: 5);
    }
}

/// <summary>
/// To the next act once its last quest is done: Warriv's "Go East" (in Act 1), and the like further on. Done once the
/// player stands in the next act.
/// </summary>
internal sealed class TravelEastQuest(QuestId after, MonsterId guide, AreaId nextTown) : IQuest
{
    public string Title => $"To {nextTown} with {guide}";

    // Logged and counted as the quest whose end it follows.
    public QuestId Id => after;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => bot.Data.Levels.Find(nextTown)?.Act is { } act && bot.HasBeenInAct(act);

    public void Run(Bot bot)
    {
        Bot.Log($"To {nextTown} with {guide}.");
        bot.TravelTo(bot.Town);
        // The act's closing cinematic plays once the way is picked (three and a half minutes for Act 1's): skipped with
        // Space every 3 seconds while no menu is open (Space only closes panels in the game; Escape would open its menu).
        bool Arrived() => bot.Reader.ReadMainPlayer()?.Area == nextTown || bot.Reader.ReadMenus().LoadingScreen
                          || bot.WaitThroughCinematic(nextTown, seconds: 3);
        // Diablo dead, Tyrael opens a red portal beside him to Harrogath, and his menu offers no way east: through the
        // portal (3.5 minutes of menu tries got nowhere). Any portal but a town portal near the guide.
        if (bot.Reader.ReadMonsters().FirstOrDefault(m => m.Class == guide) is { } npc
            && bot.Reader.ReadObjects().FirstOrDefault(o => o.Class != ObjectId.TownPortal && o.Class.ToString().Contains("Portal")
                && o.Position.DistanceTo(npc.Position) < 15) is { } portal)
        {
            Bot.Log($"{guide}'s {portal.Class} ({(int)portal.Class}) at {portal.Position}: through it to {nextTown}.");
            // Walking onto it takes her through; the walk stops the moment the area changes (inside UseObject's walk the
            // closing cinematic played out all 7.5 minutes, the area already Harrogath, nothing skipping it).
            bool Through() => bot.Reader.ReadMainPlayer()?.Area == nextTown || bot.Reader.ReadMenus().LoadingScreen;
            bot.WalkTo(bot.GridHere(), portal.Position, arriveWithin: 2, fight: false, until: Through);
            if (!Through())
                bot.UseObject(portal.Class, until: Through, only: portal.Id);
            if (Through())
            {
                // The cinematics play with the area already the next town: Space every 2 s for 14 s skips them (in the
                // game Space only closes panels). (Stage 33: the library's Interaction.Cinematics.)
                bot.Cinematics.SkipArrival();
            }
        }
        if (bot.Reader.ReadMainPlayer()?.Area != nextTown && !Arrived() && !Shop.ChooseOption(bot, guide, Arrived, settle: 3))
            throw new Stuck($"Could not pick {guide}'s way to {nextTown}.");
        bot.WaitThroughCinematic(nextTown);
        bot.WaitForArea(nextTown, seconds: 20);
        bot.Proof($"in {nextTown}");
    }
}

/// <summary>
/// An old quest as an activity the goal runner chooses (stage 51 of docs/architecture.md): its checks and its run, with
/// the bot. Ready at all times (the quests have no readiness of their own yet); one adapter a quest, so the runner's "the
/// same quest again" holds. Goes when the quests move into the library (stages 54 to 58).
/// </summary>
// (Stage 52: an IQuestActivity, so the library's EscalatingLevelPolicy counts by its quest and asks the guide's level
// for it, as QuestRunner did by IQuest.Id, the way on to the next act left out as before; the gold farming is an
// IFundsActivity, which the selector puts first while a purchase waits for gold.)
internal class LegacyQuestActivity(IQuest quest, Bot bot) : IQuestActivity
{
    /// <summary>The quest as an activity: the gold farming as the activity that answers requests for gold.</summary>
    public static LegacyQuestActivity Of(IQuest quest, Bot bot) =>
        quest is GoldFarmQuest ? new LegacyFundsActivity(quest, bot) : new LegacyQuestActivity(quest, bot);

    /// <summary>The quest.</summary>
    public IQuest Quest => quest;

    QuestId IQuestActivity.Quest => quest.Id;

    public bool WaitsForGuideLevel => quest is not (TravelEastQuest or HellGateQuest);

    public string Title => quest.Title;

    public string LogName => quest.Id.ToString();

    public bool IsDone(ActivityContext context) => quest.IsDone(bot);

    public Readiness Readiness(ActivityContext context) => D2Dotnet.Automation.Activities.Readiness.Ready;

    public int MinimumLevel(ActivityContext context) => quest.MinimumLevel;

    public IReadOnlyList<MonsterId> RewardGivers => quest.RewardGivers;

    public void Run(ActivityContext context) => quest.Run(bot);
}

/// <summary>The gold farming as an activity: put first while a purchase waits for gold (stage 52).</summary>
internal sealed class LegacyFundsActivity(IQuest quest, Bot bot) : LegacyQuestActivity(quest, bot), D2Dotnet.Automation.Farming.IFundsActivity;

/// <summary>Every quest the bot knows, in its order (stage 51: the goal the runner runs, a difficulty at a time).</summary>
internal sealed class LegacyQuestGoal(IReadOnlyList<LegacyQuestActivity> activities) : IGoal
{
    public string Name => "Every quest the bot knows";

    public bool IsAchieved(ActivityContext context) => activities.All(a => a.IsDone(context));

    public IEnumerable<IActivity> Candidates(ActivityContext context) => activities;
}

/// <summary>The quests in the order the bot does them; it runs the first one that is not done.</summary>
// Stage 51 of docs/architecture.md: the loop of Run and NextAlive moved verbatim to the library's Goals.GoalRunner, the
// catch ladder to its interrupt handlers, Next to its PriorityActivitySelector; Run forwards to it a difficulty at a time.
// What the loop did round each try that has not moved yet is this class's, through the ILegacyGoalRunner seam, and the
// level wanted (the guide's boss level, the beatings, the hard tries) through IRequiredLevelPolicy, until stage 52.
// Stage 52: the level wanted moved verbatim to the library's Goals.EscalatingLevelPolicy, the levelling (LevelUp,
// GuideAreas, BestLevellingAreas, EasierElsewhere and the too-hard memory) to Activities.LevellingActivity,
// LevellingAreaSelector and AreaDifficultyMemory, which read the world through the ILegacyLevelling seam this class
// implements; the selector reads the gold farming's requests (GoldFarmQuest.Funds) instead of asking twice over.
internal sealed class QuestRunner : ILegacyGoalRunner, ILegacyLevelling
{
    private readonly Bot bot;
    private readonly GameUi ui;
    private readonly LegacyQuestGoal _goal;
    private readonly ActivityContext _context;
    private readonly GoalRunner _runner;
    private readonly LevellingAreaSelector _areas;
    private readonly LevellingActivity _levelling;

    public QuestRunner(Bot bot)
    {
        this.bot = bot;
        ui = bot.NewUi();
        _goal = new LegacyQuestGoal(Activities(bot));
        _context = new ActivityContext(BotDiagnostics.Reporter);
        var memory = new AreaDifficultyMemory(BotStores.TooHardToLevel);
        _areas = new LevellingAreaSelector(this, bot.Data, GuideLevellingPlan.Instance, memory);
        _levelling = new LevellingActivity(this, _areas, memory, new BotLogger<LevellingActivity>());
        var levels = new EscalatingLevelPolicy(this, bot.Data, GuideLevellingPlan.Instance, _levelling, memory, logger: new BotLogger<EscalatingLevelPolicy>());
        _runner = new GoalRunner(new PriorityActivitySelector(GoldFarmQuest.Funds),
            GoalRunner.DefaultHandlers(this, levels, new BotLogger<NeedTownInterruptHandler>(), new BotLogger<StuckInterruptHandler>()),
            new UnexpectedErrorHandler(this, logger: new BotLogger<UnexpectedErrorHandler>()),
            levels, BotDiagnostics.Reporter, this, new BotLogger<GoalRunner>());
    }

    /// <summary>The quests as the goal runner's activities, in their order.</summary>
    public static List<LegacyQuestActivity> Activities(Bot bot) => Quests.Select(q => LegacyQuestActivity.Of(q, bot)).ToList();

    public static IReadOnlyList<IQuest> Quests { get; } =
    [
        // Broke (below 1,000 gold past level 10): gold farmed to 10,000 before anything else.
        new GoldFarmQuest(),
        new ClearAreaQuest(QuestId.Act1DenOfEvil, AreaId.DenOfEvil, minimumLevel: 3, MonsterId.Akara),
        new RespecQuest(),
        // Countess runs (three at a time) for a runeword worth having whose missing runes she drops often.
        new CountessRunesQuest(),
        // A Sorceress's Leaf staff (Tir and Ral in a 2-socket staff) from level 19.
        new ClearAreaQuest(QuestId.Act1SistersBurialGrounds, AreaId.BurialGrounds, minimumLevel: 7, MonsterId.Kashya, MonsterId.BloodRaven),
        new SearchForCainQuest(),
        new ClearAreaQuest(QuestId.Act1TheForgottenTower, AreaId.TowerCellarLevel5, minimumLevel: 10, MonsterId.Akara, superUnique: "TheCountess"),
        new ToolsOfTheTradeQuest(),
        new ClearAreaQuest(QuestId.Act1SistersToTheSlaughter, AreaId.CatacombsLevel4, minimumLevel: 1, MonsterId.Akara, MonsterId.Andariel),
        new RewardsQuest(ActId.Act1),
        new WaypointsQuest(ActId.Act1),
        new TravelEastQuest(QuestId.Act1SistersToTheSlaughter, MonsterId.Warriv, AreaId.LutGholein),

        // Act 2: Radament (a skill point: his Book of Skill read), the three pieces of the Horadric Staff and the staff,
        // the Summoner (and with him the Canyon of the Magi), the true tomb and Duriel, then by boat to Act 3.
        new ClearAreaQuest(QuestId.Act2RadamentsLair, AreaId.SewersLevel3Act2, minimumLevel: 1, MonsterId.Atma, MonsterId.Radament),
        new FetchQuestItem(QuestId.Act2TheHoradricStaff, AreaId.HallsOfTheDeadLevel3, ObjectId.HoradricCubeChest, ItemId.HoradricCube,
            bot => bot.HasItem(ItemId.HoradricCube)),
        new FetchQuestItem(QuestId.Act2TheHoradricStaff, AreaId.MaggotLairLevel3, ObjectId.StaffOfKingsChest, ItemId.StaffOfKings,
            bot => bot.HasItem(ItemId.StaffOfKings) || Act2.StaffDone(bot)),
        new FetchQuestItem(QuestId.Act2TaintedSun, AreaId.ClawViperTempleLevel2, ObjectId.TaintedSunAltar, ItemId.AmuletOfTheViper,
            bot => bot.HasItem(ItemId.AmuletOfTheViper) || Act2.StaffDone(bot)),
        new TransmuteStaffQuest(),
        new SummonerQuest(),
        new SevenTombsQuest(),
        new RewardsQuest(ActId.Act2),
        new WaypointsQuest(ActId.Act2),
        new TravelEastQuest(QuestId.Act2TheSevenTombs, MonsterId.Meshif, AreaId.KurastDocks),

        // Act 3, every quest: Khalim's Will (his eye, brain and heart from their chests, his flail from the High Council at
        // Travincal, transmuted), the Gidbinn to Ormus, Lam Esen's Tome to Alkor, the Golden Bird (a Jade Figurine to
        // Meshif, the bird to Alkor, his Potion of Life drunk), the council dead (the Blackened Temple), the Compelling Orb
        // smashed with the will, Mephisto in the Durance of Hate, and his Hell Gate to Act 4.
        new KhalimPartQuest(AreaId.SpiderCavern, ItemId.KhalimsEye),
        new KhalimPartQuest(AreaId.FlayerDungeonLevel3, ItemId.KhalimsBrain),
        new KhalimPartQuest(AreaId.SewersLevel2Act3, ItemId.KhalimsHeart),
        new GidbinnQuest(),
        new LamEsensTomeQuest(),
        new GoldenBirdQuest(),
        new KhalimsFlailQuest(),
        new BlackenedTempleQuest(),
        new TransmuteWillQuest(),
        new CompellingOrbQuest(),
        new MephistoQuest(),
        new RewardsQuest(ActId.Act3),
        new WaypointsQuest(ActId.Act3),
        new HellGateQuest(),

        // Act 4, every quest: Izual in the Plains of Despair (Tyrael's two skill points), the Hellforge (Mephisto's
        // Soulstone smashed), the seals of the Chaos Sanctuary and Diablo, then Tyrael's way to Harrogath.
        new ClearAreaQuest(QuestId.Act4TheFallenAngel, AreaId.PlainsOfDespair, minimumLevel: 1, MonsterId.Tyrael2, MonsterId.Izual),
        new HellForgeQuest(),
        new TerrorsEndQuest(),
        new RewardsQuest(ActId.Act4),
        new WaypointsQuest(ActId.Act4),
        new TravelEastQuest(QuestId.Act4TerrorsEnd, MonsterId.Tyrael2, AreaId.Harrogath),

        // Act 5, every quest: Shenk in the Bloody Foothills (Larzuk's socket), the barbarians freed in the Frigid
        // Highlands (Qual-Kehk's runes), Anya thawed (Malah's Scroll of Resistance), Nihlathak (Anya's personalizing),
        // the Ancients on Arreat Summit, and Baal.
        // Shenk the Overseer is "Siege Boss" in superuniques.txt (by "Shenk the Overseer" the name matched none, and Dac Farren,
        // the level's other super unique, was taken for him).
        new ClearAreaQuest(QuestId.Act5SiegeOnHarrogath, AreaId.BloodyFoothills, minimumLevel: 1, MonsterId.Larzuk, superUnique: "Siege Boss"),
        new RescueOnMountArreatQuest(),
        new PrisonOfIceQuest(),
        new BetrayalOfHarrogathQuest(),
        new RiteOfPassageQuest(),
        new RewardsQuest(ActId.Act5),
        new WaypointsQuest(ActId.Act5),
        new EveOfDestructionQuest(),
    ];

    // A Book of Skill (Radament's) carried: read (a right click in the inventory), for its skill point.
    private void ReadBooks()
    {
        bot.QuestItems.UnionWith([ItemId.BookOfSkill, ItemId.HoradricCube, ItemId.StaffOfKings, ItemId.AmuletOfTheViper, ItemId.HoradricStaff,
            ItemId.KhalimsEye, ItemId.KhalimsBrain, ItemId.KhalimsHeart, ItemId.KhalimsFlail, ItemId.KhalimsWill, ItemId.ScrollOfResistance]);
        // (And Malah's Scroll of Resistance: +10 to every resistance.)
        if (bot.Reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Inventory
                && i.Class is ItemId.BookOfSkill or ItemId.ScrollOfResistance) is not { } book)
            return;
        Bot.Log($"Reading the {book.Class}.");
        InventoryPanel.Open(bot);
        ui.ClickRightPanel(InventoryPanel.CentreOf(book), right: true);
        Clock.Sleep(TimeSpan.FromMilliseconds(800), "QuestRunner.ReadBooks");
        InventoryPanel.Close(bot);
    }

    private bool _statesLogged;

    // What the input hook had blocked when last logged.
    private BlockedCalls _blockedLogged;

    // Rewards already asked for in this run: each is asked for once.
    private readonly HashSet<QuestId> _rewardsAsked = [];

    /// <summary>Talks to the givers of the rewards the quest log says are waiting (in town only).</summary>
    private void CollectRewards()
    {
        if (bot.Player().Area != bot.Town)
            return;
        foreach (var quest in Quests)
        {
            var status = bot.Reader.ReadQuests().GetValueOrDefault(quest.Id);
            // (Only the givers of this town: a reward left in an earlier act waits for a trip back there.)
            if (quest.RewardGivers.Length == 0 || (status & QuestStatus.RewardPending) == 0 || quest.Id.Act() != bot.Act.Act
                || !_rewardsAsked.Add(quest.Id))
                continue;
            Bot.Log($"{quest.Id}: the reward is waiting ({status}); talking to {string.Join(", ", quest.RewardGivers)}.");
            foreach (var giver in quest.RewardGivers)
                bot.TalkTo(giver, speech: 5);
            bot.ProofQuestLog($"{quest.Id} reward");
        }
    }

    // (Stage 52: moved verbatim to the library's LevellingAreaSelector; a forwarder for Program.cs's look until stage 69.)
    internal List<AreaId> GuideAreas(int characterLevel) => _areas.GuideAreas(characterLevel);

    /// <summary>The first quest that is not done, or null when every quest the bot knows is.</summary>
    // (Stage 51: the selector's, PriorityActivitySelector, which asks twice over as this did; NextAlive and the error count
    // went to the GoalRunner.)
    public IQuest? Next() => (_runner.Next(_goal, _context)?.Activity as LegacyQuestActivity)?.Quest;

    // ---- The goal runner's seam (stage 51): QuestRunner.Run's loop body round each try, moved here verbatim ----

    private static IQuest QuestOf(IActivity activity) => ((LegacyQuestActivity)activity).Quest;

    int? ILegacyGoalRunner.ReadLevel() => bot.Reader.ReadMainPlayer()?.Level;

    int ILegacyGoalRunner.Level() => bot.Player().Level;

    void ILegacyGoalRunner.Trying(IActivity activity)
    {
        var quest = QuestOf(activity);
        Overlay.Quest = quest.Title;
        // Gold farming: no potions bought or drunk, its town chores included.
        bot.NoPotions = quest is GoldFarmQuest;
        if (bot.Hook?.Blocked is { } blocked && blocked != _blockedLogged)
        {
            _blockedLogged = blocked;
            Bot.Log($"Input hook: the game asked {blocked.CursorMoves} times to move the cursor, {blocked.CursorClips} to clip it, {blocked.FocusGrabs} to take the focus; all blocked.");
        }
    }

    void ILegacyGoalRunner.Prepare(IActivity activity, bool choresDone)
    {
        if (!_calibrated)
        {
            bot.CloseDialog(); // a dialog or shop left open by an earlier run
            bot.Calibrate();
            _calibrated = true;
        }

        // Hurt out in the field (a stopped run): a new game.
        if (bot.Player() is { LifePercent: { } hurtLife } hurt && hurtLife < bot.LeaveBelow && hurt.Area != bot.Town)
            throw new LowLife($"Life is at {hurt.LifePercent}%.");
        // A run that starts out in the field (the bot started again mid-game): to town first, so the town chores
        // look at what any quest needs before it, as they do in a new game (which starts in town) and on every
        // later quest. Run2592, started again in the Pit mid gold farming, went from there straight to Khalim's
        // Will with no mercenary (the chores' "Gold farming first: a mercenary" went with the old process) and
        // died at the High Council 8 s into Travincal.
        // With no tome or scroll, or a portal that does not take her, the way the act gives (a waypoint, the walk,
        // else a new game, which starts in town); checked done only once she is there, so a retreat or a death on
        // the way checks again.
        if (!_startChecked)
        {
            var startArea = bot.Player().Area;
            if (startArea != bot.Town && !bot.TownPortalHome("started out of town: to town for the chores first"))
            {
                Bot.Log($"Started out of town in {startArea}, and no town portal took her: to {bot.Town} by waypoint or on foot for the town chores first.");
                bot.TravelTo(bot.Town);
            }
            if (bot.Player().Area != startArea)
                Bot.Log($"Started out of town: in {bot.Player().Area} for the town chores first.");
            _startChecked = bot.Player().Area == bot.Town;
        }
        if (bot.Player().Area == bot.Town)
        {
            bot.PickUpCorpse(); // a corpse a new game brought to town
            bot.RememberTown();
        }

        if (!_statesLogged)
        {
            _statesLogged = true;
            var states = bot.Reader.ReadQuests();
            Bot.Log("Quest log: " + string.Join(", ", Enum.GetValues<QuestId>().Select(q => $"{q} {states.GetValueOrDefault(q)}")) + ".");
            // How long the reads the fight repeats take (a slow one delays every reaction).
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < 20; i++)
                bot.Reader.ReadMonsters();
            var monstersMs = watch.Elapsed.TotalMilliseconds / 20;
            watch.Restart();
            for (var i = 0; i < 20; i++)
                bot.GridHere();
            var gridMs = watch.Elapsed.TotalMilliseconds / 20;
            watch.Restart();
            for (var i = 0; i < 20; i++)
                bot.Player();
            var playerMs = watch.Elapsed.TotalMilliseconds / 20;
            watch.Restart();
            bot.Proof("timing", log: false);
            var proofMs = watch.Elapsed.TotalMilliseconds;
            Bot.Log($"Timings: ReadMonsters {monstersMs:F1} ms, GridHere {gridMs:F1} ms, Player {playerMs:F1} ms, a screenshot {proofMs:F0} ms ({bot.Reader.ReadMonsters().Count} monsters).");
            var me = bot.Player();
            Bot.Log($"Level {me.Level}: strength {me.BaseStats.GetValue(StatId.Strength)}, dexterity {me.BaseStats.GetValue(StatId.Dexterity)}, "
                    + $"vitality {me.BaseStats.GetValue(StatId.Vitality)}, energy {me.BaseStats.GetValue(StatId.Energy)}; life {me.GetStat(StatId.MaxLife)}, "
                    + $"mana {me.GetStat(StatId.MaxMana)}; resistances fire {me.GetStat(StatId.FireResist) ?? 0}, cold {me.GetStat(StatId.ColdResist) ?? 0}, "
                    + $"lightning {me.GetStat(StatId.LightningResist) ?? 0}, poison {me.GetStat(StatId.PoisonResist) ?? 0}; "
                    + $"faster cast rate {me.GetStat(StatId.FasterCastRate) ?? 0}.");
            Bot.Log("Skills: " + string.Join(", ", bot.Player().Skills.Where(k => k.Value.Level > 0)
                .OrderByDescending(k => k.Value.Level).Select(k => $"{k.Key} {k.Value.Level}")) + ".");
            Bot.Log("Waypoints missing: " + string.Join(", ", Enum.GetValues<ActId>().Where(bot.HasBeenInAct)
                .SelectMany(a => bot.WaypointsOf(a)).Where(w => !bot.HasWaypoint(bot.Player(), w))) + ".");
        }
        bot.HealInTown();
        CharacterBuild.SpendPoints(bot, ui);
        bot.Hotkeys.EnsureBound(ClassCombat.SkillsToBind(bot));
        CollectRewards();
        ReadBooks();
        if (bot.Player().Area == bot.Town && !choresDone)
            bot.VisitTown(bot.QuickReturn ? D2Dotnet.Automation.Activities.TownVisitProfile.Quick : D2Dotnet.Automation.Activities.TownVisitProfile.Full, ui);
        bot.QuickReturn = false;
    }

    void ILegacyGoalRunner.LevelUp(int level) => _levelling.LevelUp(level);

    void ILegacyGoalRunner.Starting(IActivity activity)
    {
        var quest = QuestOf(activity);
        bot.Proof($"{quest.Id} start");
        Overlay.Quest = quest.Title;
        _levelling.ActivityStarting();
    }

    void ILegacyGoalRunner.Completed(IActivity activity) => bot.ProofQuestLog($"{QuestOf(activity).Id} done");

    void ILegacyGoalRunner.ExitAndRetry(string reason) => bot.ExitAndRetry(reason);

    void ILegacyGoalRunner.Retreat(string reason) => bot.Retreat(reason);

    void ILegacyGoalRunner.Respawn(Died death) => bot.Respawn(death);

    void ILegacyGoalRunner.ClearWalkBlocks() => bot.GridHere().ClearBlocks();

    void ILegacyGoalRunner.Screenshot(string reason) => bot.Screenshot(reason);

    // ---- The levelling's seam (stage 52): the world LevellingActivity, LevellingAreaSelector and EscalatingLevelPolicy read ----

    D2Dotnet.Maps.GeneratedAct ILegacyLevelling.Act => bot.Act;

    AreaId ILegacyLevelling.Town => bot.Town;

    MainPlayer ILegacyLevelling.Player() => bot.Player();

    MainPlayer? ILegacyLevelling.ReadPlayer() => bot.Reader.ReadMainPlayer();

    IReadOnlyList<Monster> ILegacyLevelling.ReadMonsters() => bot.Reader.ReadMonsters();

    bool ILegacyLevelling.HasWaypoint(MainPlayer player, AreaId area) => bot.HasWaypoint(player, area);

    bool ILegacyLevelling.HasBeenInAct(ActId act) => bot.HasBeenInAct(act);

    // The quest list's checks as GuideAreas and PalaceOpen asked them.
    bool ILegacyLevelling.QuestDone(QuestId quest) => quest switch
    {
        QuestId.Act1TheSearchForCain => Quests.OfType<SearchForCainQuest>().First().IsDone(bot),
        QuestId.Act5EveOfDestruction => Quests.OfType<EveOfDestructionQuest>().All(q => q.IsDone(bot)),
        _ => Quests.Any(q => q.Id == quest && q.IsDone(bot)),
    };

    bool ILegacyLevelling.IsAvoided(AreaId area) => bot.IsAvoided(area);

    void ILegacyLevelling.TravelTo(AreaId area, bool fight) => bot.TravelTo(area, fight);

    void ILegacyLevelling.EnterTristram() => SearchForCainQuest.EnterTristram(bot);

    void ILegacyLevelling.ExploreLevel(Func<bool>? until) => bot.ExploreLevel(until);

    void ILegacyLevelling.Retreat(string reason) => bot.Retreat(reason);

    void ILegacyLevelling.ForgetPortal() => bot.ForgetPortal();

    void ILegacyLevelling.NewGame() => bot.Session.NewGame();

    void ILegacyLevelling.SpendPoints() => CharacterBuild.SpendPoints(bot, ui);

    // Whether the bot's place on the screen was measured in this run (a difficulty's), and whether the run's start out of
    // town was looked at (Prepare): QuestRunner.Run's locals, set again at each difficulty's run.
    private bool _calibrated;
    private bool _startChecked;

    public void Run()
    {
        _calibrated = false;
        _startChecked = false;
        _runner.Run(_goal, _context);

        CollectRewards();
        Bot.Log($"Every quest the bot knows is done ({string.Join(", ", Quests.Select(q => q.Id))}).");

        // The difficulty's end: Tyrael and his red portal, then the next difficulty (Normal, Nightmare, Hell), from its
        // first quest.
        var done = bot.Act.Difficulty;
        if (done == Difficulty.Hell)
        {
            Bot.Log("Hell is done: there is no difficulty beyond it.");
            return;
        }

        var next = done + 1;
        Bot.Log($"{done} is done: on to {next}.");
        var started = TheEnd.Enter(bot)
            ? bot.Session.StartFromCharacterSelection(next)
            : bot.Session.NewGameOn(next);
        if (!started || bot.Act.Difficulty != next)
            throw new BotStopped($"Could not start a game on {next}: in a game on {bot.Act.Difficulty}.");
        bot.Proof($"{next} begun");
        Run();
    }
}

/// <summary>A boss fought until dead.</summary>
// (Stage 36 of docs/architecture.md: Boss.Fight is the library's Combat.BossFighter with its PlainBossTactic and, in an act
// boss's level, PortalFirstBossTactic, moved verbatim and built in Bot.Combat.cs; a forwarder until stage 69.)
internal static class Boss
{
    /// <summary>
    /// The boss (in sight) fought until dead: a fight ends when it is out of sight a moment (Andariel's "lost after
    /// 0.9 s"), so back to where it was last seen, and again; in an act boss's level with her own town portal standing.
    /// False when it is still alive (or never seen).
    /// </summary>
    public static bool Fight(Bot bot, Func<Monster, bool> isBoss, string name) => bot.Bosses.Fight(isBoss, name);
}

/// <summary>
/// Every waypoint of the act activated before going on to the next act: each one not on record is travelled to (from
/// another act through the towns' waypoints) and clicked.
/// </summary>
internal sealed class WaypointsQuest(ActId act) : IQuest
{
    public string Title => $"{act}: every waypoint";

    // A waypoint that could not be activated in this run: not tried again (the quest would never end).
    private readonly HashSet<AreaId> _failed = [];

    // Logged as the act's last quest.
    public QuestId Id => Enum.GetValues<QuestId>().Last(q => q.Act() == act);

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => Missing(bot).Count == 0;

    private List<AreaId> Missing(Bot bot) =>
        bot.WaypointsOf(act).Where(w => !bot.HasWaypoint(bot.Player(), w) && !_failed.Contains(w)).ToList();

    public void Run(Bot bot)
    {
        var missing = Missing(bot);
        Bot.Log($"{act}'s waypoints: {string.Join(", ", missing)} not activated yet.");
        // The nearest first (in the act's order, which is the way through it).
        foreach (var area in missing)
        {
            bot.TravelTo(area);
            if (!bot.ActivateWaypoint(force: true))
            {
                _failed.Add(area);
                bot.Failure($"The {area} waypoint could not be activated.");
                continue;
            }

            Bot.Log($"The {area} waypoint is activated.");
            bot.Proof($"{area} waypoint");
        }
    }
}

/// <summary>
/// The Den of Evil's reward used once: Akara resets every stat and skill point, and the build spends them again (a
/// Sorceress built before Energy was in her build: 93 mana at level 30). Marked on disk once tried, never repeated.
/// </summary>
internal sealed class RespecQuest : IQuest
{
    public string Title => "Respec at Akara";

    // One per difficulty (Akara's reset after the Den of Evil is the difficulty's own). Normal's was used.
    // (respec-used[-<difficulty>].txt, BotStores.QuestProgress.)
    private static bool Used(Bot bot) => BotStores.QuestProgress.RespecUsed(bot.Act.Difficulty);

    public QuestId Id => QuestId.Act1DenOfEvil;

    public int MinimumLevel => 1;

    // Stage 42 of docs/architecture.md: the gate is her profile's RespecTrigger (the Fire Sorceress's: the Den of Evil's
    // reward, Energy above 45), not a Sorceress's Energy alone; a build without one never respecs, as no other class did.
    // (Only the Den of Evil's reward is taken here: Akara's reset is the only one this quest knows.)
    public bool IsDone(Bot bot) =>
        Used(bot) || bot.Player() is not { } player
        || !Wanted(bot.Profile, player, bot.Act.Difficulty, reward => bot.Reader.ReadQuests().GetValueOrDefault(reward).IsCompleted());

    /// <summary>
    /// True when her build asks for the reset now: its trigger is the Den of Evil's reward, its rules hold on
    /// <paramref name="difficulty"/> (the points it no longer spends past the trigger's mark; stage 44: her level reached,
    /// the difficulty the one asked, the Hammerdin's 19 in Normal), and the reward's quest is completed (asked last, as before).
    /// </summary>
    internal static bool Wanted(D2Dotnet.Automation.Characters.CharacterProfile profile, MainPlayer player, Difficulty difficulty, Func<QuestId, bool> completed) =>
        profile.Plan?.Respec is { Reward: QuestId.Act1DenOfEvil } respec
        // Points the build no longer spends: Energy past a Sorceress's 35 (the guides put none there; 80 went in before).
        && respec.Holds(player, difficulty)
        && completed(respec.Reward);

    public void Run(Bot bot)
    {
        Bot.Log($"Respec: her points again by the build (energy {bot.Player().BaseStats.GetValue(StatId.Energy)}, mana {bot.Player().GetStat(StatId.MaxMana)}).");
        bot.TravelTo(AreaId.RogueEncampment);
        var before = bot.Player().GetStat(StatId.StatPoints) ?? 0;
        var nextEnter = DateTime.UtcNow.AddSeconds(1);
        bool Reset()
        {
            if ((bot.Player().GetStat(StatId.StatPoints) ?? 0) > before + 20)
                return true;
            // The confirmation: a second NPC menu, "Reset Stat/Skill Points", OK highlighted (an Enter only with no
            // menu open never pressed it).
            if (DateTime.UtcNow >= nextEnter)
            {
                bot.Input.PressKey(Interop.VkReturn);
                nextEnter = DateTime.UtcNow.AddSeconds(1);
            }

            return false;
        }

        // Talk, Trade, Reset Stat/Skill Points (seen in the game).
        var done = Shop.ChooseOptionByKeys(bot, MonsterId.Akara, Reset, settle: 5, option: 2);
        bot.CloseDialog();
        BotStores.QuestProgress.MarkRespecUsed(bot.Act.Difficulty, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {(done ? "reset" : "not reset")}");
        if (!done)
        {
            bot.Failure("Akara's respec did not reset the points.");
            return;
        }

        Bot.Log($"Respec: {bot.Player().GetStat(StatId.StatPoints)} stat and {bot.Player().GetStat(StatId.SkillPoints)} skill points to spend again.");
        bot.Proof("respec");
    }
}
