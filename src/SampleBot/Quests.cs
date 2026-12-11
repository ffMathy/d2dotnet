using D2Dotnet;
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
    private static bool GoalMet(QuestStatus status) =>
        status.IsCompleted() || (status & (QuestStatus.RewardGranted | QuestStatus.RewardPending | QuestStatus.PrimaryGoalCompleted)) != 0;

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
            GameSession.NewGame(bot);
            FetchTheScroll(bot, retried: true);
            return;
        }
        Thread.Sleep(500);
        bot.PickUpNearby();
        if (!bot.HasItem(ItemId.ScrollOfInifuss))
            throw new BotStopped("The Scroll of Inifuss is not in the inventory.");
    }

    // The character opened the Cairn Stones once: a file per character and difficulty, as the quest status bits for it are
    // not known. (Per difficulty: in Nightmare the stones stayed shut for a key the file said was spent in Normal.)
    private static string StonesFile(Bot bot) =>
        Path.Combine(BotFiles.Folder, $"cairn-stones-{bot.Player().Name}{(bot.Act.Difficulty == Difficulty.Normal ? "" : $"-{bot.Act.Difficulty}")}.txt");

    private static bool StonesOpened(Bot bot) => File.Exists(StonesFile(bot));

    private static void MarkStonesOpened(Bot bot)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(StonesFile(bot))!);
        File.WriteAllText(StonesFile(bot), $"{bot.Reader.ReadQuests().GetValueOrDefault(QuestId.Act1TheSearchForCain)}");
    }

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
                Thread.Sleep(300);
            }

            Thread.Sleep(1500);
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
            Thread.Sleep(500);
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
                && Bot.Distance(o.Position, npc.Position) < 15) is { } portal)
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
                // game Space only closes panels).
                for (var i = 0; i < 7; i++)
                {
                    Thread.Sleep(2000);
                    if (!bot.Reader.ReadMenus().LoadingScreen)
                        bot.Input.PressKey(0x20);
                }
            }
        }
        if (bot.Reader.ReadMainPlayer()?.Area != nextTown && !Arrived() && !Shop.ChooseOption(bot, guide, Arrived, settle: 3))
            throw new Stuck($"Could not pick {guide}'s way to {nextTown}.");
        bot.WaitThroughCinematic(nextTown);
        bot.WaitForArea(nextTown, seconds: 20);
        bot.Proof($"in {nextTown}");
    }
}

/// <summary>The quests in the order the bot does them; it runs the first one that is not done.</summary>
internal sealed class QuestRunner(Bot bot)
{
    private readonly GameUi ui = new(bot);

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
        Thread.Sleep(800);
        InventoryPanel.Close(bot);
    }

    private bool _statesLogged;

    // What the input hook had blocked when last logged.
    private (int, int, int) _blockedLogged;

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

    // The wilderness each act levels in, nearest the town first.
    /// <summary>
    /// Where the levelling guides send a character of the level (Maxroll, d2db: Normal), best last: the Den of Evil to
    /// about 5; Tristram runs (once Cain is free) or the Countess's tower to 15; then the Act 2 tombs, Travincal,
    /// Baal runs, which the bot cannot reach yet: there, and in Nightmare and Hell, the act's areas with the highest
    /// monster level for now (see <see cref="BestLevellingAreas"/>).
    /// </summary>
    internal List<AreaId> GuideAreas(int characterLevel)
    {
        if (bot.Act.Difficulty == Difficulty.Normal && bot.Act.Act == ActId.Act1)
        {
            if (characterLevel < 6)
                return [AreaId.DenOfEvil];
            if (characterLevel < 15)
            {
                return Quests.OfType<SearchForCainQuest>().First().IsDone(bot)
                    ? [AreaId.Tristram]
                    : [AreaId.TowerCellarLevel1, AreaId.TowerCellarLevel2, AreaId.TowerCellarLevel3, AreaId.TowerCellarLevel4, AreaId.TowerCellarLevel5];
            }
        }

        // The guides' places for the level (the Act 2 tombs, Travincal, Baal's throne, the Chaos Sanctuary, the Pit),
        // when the character can get there (on foot from town, or from a waypoint it has).
        var player = bot.Player();
        var guided = LevellingGuide.Areas(bot.Act.Difficulty, bot.Act.Act, characterLevel)
            .Where(a => bot.Act.FindRoute(bot.Town, a) is not null
                        || bot.Act.Levels.Any(l => bot.HasWaypoint(player, l.Id) && bot.Act.FindRoute(l.Id, a) is not null))
            // Not Baal's throne while his quest is open: levelling there is his waves, the fight it levels for (back
            // through the portal into wave 4 twice, driven out at 53% each time).
            .Where(a => a != AreaId.ThroneOfDestruction || Quests.OfType<EveOfDestructionQuest>().All(q => q.IsDone(bot)))
            .Where(PalaceOpen)
            .ToList();
        return guided.Count > 0 ? guided : BestLevellingAreas(characterLevel);
    }

    // The palace (its harem and cellars) is kept shut by Jerhyn's guards until the Tainted Sun is done: chosen for
    // levelling before that, she walked into the guards for a minute at a time, again and again (Nightmare, level 49).
    private static readonly HashSet<AreaId> Palace = [AreaId.HaremLevel1, AreaId.HaremLevel2, AreaId.PalaceCellarLevel1, AreaId.PalaceCellarLevel2, AreaId.PalaceCellarLevel3];

    private bool PalaceOpen(AreaId area) =>
        !Palace.Contains(area) || bot.HasWaypoint(bot.Player(), AreaId.PalaceCellarLevel1)
        || Quests.Any(q => q.Id == QuestId.Act2TaintedSun && q.IsDone(bot));

    // Areas left out of levelling: a portal leads to Tristram; Andariel's lair and the Den of Evil are quest places.
    private static readonly HashSet<AreaId> NotForLevelling = [AreaId.Tristram, AreaId.CatacombsLevel4, AreaId.DenOfEvil];

    /// <summary>
    /// The act's areas to level in, best last: reachable on foot from town, with monsters at most a level above the
    /// character (experience falls off for monsters far below it, and much higher ones kill), the four with the
    /// highest monster level (levels.txt MonLvlEx: the Act 1 Catacombs 11-12, the Tamoe Highland 8...).
    /// </summary>
    internal List<AreaId> BestLevellingAreas(int characterLevel)
    {
        var difficulty = bot.Act.Difficulty;
        var here = bot.Act.Levels
            .Select(l => (l.Id, Monsters: bot.Data.Levels.Find(l.Id)?.MonsterLevelIn(difficulty) ?? 0))
            .Where(l => l.Monsters > 0 && l.Monsters <= characterLevel + 1 && !NotForLevelling.Contains(l.Id)
                        && l.Id != bot.Town && bot.Act.FindRoute(bot.Town, l.Id) is not null && PalaceOpen(l.Id))
            .OrderBy(l => l.Monsters)
            .TakeLast(4)
            .ToList();

        // Another act's waypoint areas with monsters nearer her level (an act left behind gives next to nothing: Act 2's
        // Maggot Lair at level 33 gave no level in an hour): the waypoint takes her there, and the act's own areas
        // follow once she stands in it.
        var player = bot.Player();
        var elsewhere = bot.Data.Levels
            .Where(l => l.Act != bot.Act.Act && l.Act is { } act && bot.HasBeenInAct(act) && bot.HasWaypoint(player, l.Id)
                        && !Bot.Healers.ContainsKey(l.Id) && !NotForLevelling.Contains(l.Id))
            .Select(l => (l.Id, Monsters: l.MonsterLevelIn(difficulty)))
            .Where(l => l.Monsters > 0 && l.Monsters <= characterLevel + 1)
            .OrderBy(l => l.Monsters)
            .TakeLast(2)
            .ToList();
        var best = here.Count > 0 ? here[^1].Monsters : 0;
        if (elsewhere.Count > 0 && elsewhere[^1].Monsters > best + 3 && best < characterLevel - Bot.LowExperienceGap)
            return elsewhere.Select(l => l.Id).ToList();
        return here.Select(l => l.Id).ToList();
    }

    // The areas explored in this game: their monsters stay dead until a new game. (The map seed does not tell games
    // apart: a single-player character keeps its map from game to game.)
    private readonly HashSet<AreaId> _explored = [];

    // How often each act boss's quest has ended with the character driven out at low life by the boss: every second time
    // it levels once more before the next try (the guides' levels assume better gear than a bot finds).
    private readonly Dictionary<QuestId, int> _beatenByBoss = [];

    // Any other quest whose tries end in flight (low life or mana, a death): every third one levels her once more first
    // (Izual's Plains of Despair drove her out 28 times at level 30, and no level was gained in hours).
    private readonly Dictionary<QuestId, int> _hardTries = [];
    private readonly Dictionary<QuestId, int> _hardTriedAt = [];

    // True while levelling: its flights are not the quest's (counted, they raised the level wanted faster than she
    // gained levels: 35 wanted at 31 within half an hour).
    private bool _levelling;

    // Waypoint areas (not towns) of the acts she has reached, below the lowest monster level of the areas that drove her
    // out, not too hard themselves: the two with the highest monster level.
    private List<AreaId> EasierElsewhere(IReadOnlyList<AreaId> tooHard, int characterLevel)
    {
        var difficulty = bot.Act.Difficulty;
        int Monsters(AreaId a) => bot.Data.Levels.Find(a)?.MonsterLevelIn(difficulty) ?? 0;
        var below = tooHard.Select(Monsters).Where(m => m > 0).DefaultIfEmpty(characterLevel).Min();
        var player = bot.Player();
        return bot.Data.Levels
            .Where(l => bot.HasBeenInAct(l.Act) && bot.HasWaypoint(player, l.Id) && !Bot.Healers.ContainsKey(l.Id)
                        && !NotForLevelling.Contains(l.Id) && !_tooHardToLevel.Contains((l.Id, characterLevel)))
            .Select(l => (l.Id, Monsters: Monsters(l.Id)))
            .Where(l => l.Monsters > 0 && l.Monsters < below)
            .OrderBy(l => l.Monsters)
            .TakeLast(2)
            .Select(l => l.Id)
            .ToList();
    }

    // The areas she was driven out of while levelling, with the level she had (left out until she gains one).
    // (Kept in a file: a restart of the bot sent her back through Act 4's four areas, an hour of flights, before the
    // levelling went to Act 3 again.)
    private readonly HashSet<(AreaId Area, int Level)> _tooHardToLevel = LoadTooHard();

    private static readonly string TooHardFile = Path.Combine(
        BotFiles.Folder, "too-hard-to-level.txt");

    private static HashSet<(AreaId, int)> LoadTooHard()
    {
        try
        {
            return File.Exists(TooHardFile)
                ? File.ReadAllLines(TooHardFile).Select(l => l.Split(' ')).Where(p => p.Length == 2 && Enum.TryParse<AreaId>(p[0], out _) && int.TryParse(p[1], out _))
                    .Select(p => (Enum.Parse<AreaId>(p[0]), int.Parse(p[1]))).ToHashSet()
                : [];
        }
        catch (IOException)
        {
            return [];
        }
    }

    private bool SaveTooHardAnd()
    {
        SaveTooHard();
        return true;
    }

    private void SaveTooHard()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(TooHardFile)!);
            File.WriteAllLines(TooHardFile, _tooHardToLevel.Select(t => $"{t.Area} {t.Level}"));
        }
        catch (IOException)
        {
            // only a memory across restarts
        }
    }
    private AreaId? _levellingIn;
    private readonly HashSet<(AreaId, int)> _drivenOutOnce = [];

    private void CountHardTry(IQuest quest)
    {
        // Driven out while levelling: that area is too hard for now (the Chaos Sanctuary, the hardest of Act 4's, drove
        // her out at once); the next easier one is levelled in until she gains a level.
        // (The area she was going to level in, not the one she stood in: the River of Flame on the way to the Chaos
        // Sanctuary.)
        if (_levelling && bot.Reader.ReadMainPlayer() is { } leveller && !leveller.Area.IsTown())
        {
            // (Only when she stands in that area's act: in the Flayer Jungle on another errand, a levelling area left
            // behind in Act 2 was blamed, and the Dry Hills, the Far Oasis, the Halls of the Dead and the Palace Cellar
            // went off the list at level 36, until she levelled in the Catacombs for next to nothing.)
            var area = _levellingIn is { } levellingIn && bot.Data.Levels.Find(levellingIn)?.Act == bot.Data.Levels.Find(leveller.Area)?.Act
                ? levellingIn
                : leveller.Area;
            // (The second time at the level: once is a trip to town to heal, not an area too hard. On the first each,
            // she went from the Throne of Destruction down to the Glacial Trail at level 42, levelling for next to nothing.)
            if (_drivenOutOnce.Add((area, leveller.Level)))
            {
                Bot.Log($"Driven out (in {leveller.Area}) while levelling in {area}, the first time at level {leveller.Level}.");
                return;
            }

            if (_tooHardToLevel.Add((area, leveller.Level)) && SaveTooHardAnd())
                Bot.Log($"Driven out (in {leveller.Area}) while levelling in {area}: an easier area until level {leveller.Level + 1}.");
            return;
        }

        // (Gold farming's trips to town to heal are its way of working without potions, not a sign she is too weak.)
        if (_levelling || quest is GoldFarmQuest || bot.Reader.ReadMainPlayer() is not { } player
            || (_lastBeating.TryGetValue(quest.Id, out var last) && DateTime.UtcNow - last < TimeSpan.FromSeconds(60)))
            return;
        _lastBeating[quest.Id] = DateTime.UtcNow;
        _hardTriedAt.TryAdd(quest.Id, player.Level);
        var tries = _hardTries[quest.Id] = _hardTries.GetValueOrDefault(quest.Id) + 1;
        if (tries % 3 == 0)
            Bot.Log($"{quest.Id}: driven out {tries} times; levelling to {_hardTriedAt[quest.Id] + tries / 3} first.");
    }

    // The level the hard tries ask for (0 when none).
    private int HardTryLevel(IQuest quest) =>
        _hardTries.GetValueOrDefault(quest.Id) >= 3 ? _hardTriedAt[quest.Id] + _hardTries[quest.Id] / 3 : 0;
    private readonly Dictionary<QuestId, int> _bossTriedAt = [];

    // Explores the act's levelling areas until the character reaches the level: the hardest one it is ready for that
    // this game has not been explored yet, else the next one up; points are spent as it levels.
    private void LevelUp(int level)
    {
        // (Cleared only when the quest itself runs again: a flight out of the levelling passes here on its way to the
        // quest loop's catch, which must not count it.)
        _levelling = true;
        LevelUpUntil(level);
    }

    private void LevelUpUntil(int level)
    {
        Bot.Log($"Level {bot.Player().Level}: levelling to {level} in {string.Join(", ", GuideAreas(bot.Player().Level))}.");
        while (bot.Player().Level < level)
        {
            var characterLevel = bot.Player().Level;
            // The areas whose monsters give the most experience for the level; when they are cleared, a new game
            // brings them back (quicker than clearing easier ones, which give next to nothing).
            var ready = GuideAreas(characterLevel);
            if (ready.Where(a => !_tooHardToLevel.Contains((a, characterLevel))).ToList() is { Count: > 0 } easier)
                ready = easier;
            else if (EasierElsewhere(ready, characterLevel) is { Count: > 0 } elsewhere)
            {
                // Every one of the act's areas drove her out (Act 4's four, again and again at level 34, and she died in
                // the River of Flame): the waypoint areas of the acts behind with the next lower monster level.
                Bot.Log($"Driven out of {string.Join(", ", ready)} while levelling: levelling in {string.Join(", ", elsewhere)} instead.");
                ready = elsewhere;
            }
            var fresh = ready.Where(a => !_explored.Contains(a) && !bot.IsAvoided(a)).ToList();
            if (fresh.Count == 0)
                fresh = ready.Where(a => !_explored.Contains(a)).ToList(); // only avoided ones left: better than new games
            if (fresh.Count == 0)
            {
                // The monsters of every levelling area are dead in this game: a new one brings them back.
                if (bot.Player().Area != bot.Town)
                    bot.TravelTo(bot.Town, fight: false);
                GameSession.NewGame(bot);
                _explored.Clear();
                continue;
            }
            var area = fresh[^1];
            _levellingIn = area;
            try
            {
                if (area == AreaId.Tristram)
                    SearchForCainQuest.EnterTristram(bot); // through the Cairn Stones' portal, not on foot
                else
                    bot.TravelTo(area);
                bot.ExploreLevel(until: () => bot.Player().Level >= level);
            }
            catch (TooDangerous danger)
            {
                // Out by portal, and the area is done for this game.
                bot.Retreat(danger.Message);
                bot.ForgetPortal(); // its portal leads back to the danger
                _explored.Add(area);
                continue;
            }

            if (bot.Player().Level < level)
                _explored.Add(area);
            CharacterBuild.SpendPoints(bot, ui);
        }

        _levellingIn = null; // levelled: no area to blame any more
    }

    // The act bosses (Andariel, Duriel, Mephisto, Diablo, Baal).
    private static HashSet<MonsterId> ActBosses => Bot.ActBosses;

    // Driven out (low life, or dead) of an act boss's quest with the boss about: every second time, the level to reach
    // before the next try goes up by one, from the level it was first tried at.
    private readonly Dictionary<QuestId, DateTime> _lastBeating = [];
    private readonly Dictionary<QuestId, int> _bossLifeSeen = [];

    private void CountBossBeating(IQuest quest)
    {
        if (LevellingGuide.BossLevel(bot.Act.Difficulty, quest.Id) == 0)
        {
            CountHardTry(quest);
            return;
        }

        var player = bot.Reader.ReadMainPlayer();
        if (player is null || bot.Reader.ReadMonsters()
                .FirstOrDefault(m => ActBosses.Contains(m.Class) && Bot.Distance(player.Position, m.Position) <= 40) is not { } boss)
        {
            // Driven out on the way to the boss (the Chaos Sanctuary's packs before Diablo: 60 tries in 2.5 hours at
            // level 34, never a beating counted, so never levelled): a hard try, like any other quest's.
            if (player is not null)
                CountHardTry(quest);
            return;
        }
        // Worn down since the last flight (back through her portal, the boss as hurt as she left him): progress, not a
        // beating; the levelling waits while each round takes some of his life.
        var bossLife = boss.LifePercent ?? 100;
        var before = _bossLifeSeen.GetValueOrDefault(quest.Id, 100);
        _bossLifeSeen[quest.Id] = bossLife;
        if (bossLife < before - 2)
        {
            Bot.Log($"{quest.Id}: {boss.Class} is down to {bossLife}% (from {before}%): not counted as a beating.");
            return;
        }

        // One fight is one beating: the flee to town and the leaving of the game after it (seconds apart) count once.
        if (_lastBeating.TryGetValue(quest.Id, out var last) && DateTime.UtcNow - last < TimeSpan.FromSeconds(60))
            return;
        _lastBeating[quest.Id] = DateTime.UtcNow;
        _bossTriedAt.TryAdd(quest.Id, player.Level);
        var beaten = _beatenByBoss[quest.Id] = _beatenByBoss.GetValueOrDefault(quest.Id) + 1;
        Bot.Log($"{quest.Id}: beaten by the boss {beaten} times{(beaten % 2 == 0 ? $"; levelling to {_bossTriedAt[quest.Id] + beaten / 2} first" : "")}.");
    }

    /// <summary>The first quest that is not done, or null when every quest the bot knows is.</summary>
    // Twice over: a later quest's check can ask for an earlier one (the Leaf staff asks for gold farming, listed first);
    // the first pass makes the request, the second sees it (once, a restart went to Izual with 38,000 gold, not to 50,000).
    // When unexpected errors happened (the last ten minutes').
    private readonly List<DateTime> _unexpected = [];

    public IQuest? Next()
    {
        _ = Quests.FirstOrDefault(q => !q.IsDone(bot));
        return Quests.FirstOrDefault(q => !q.IsDone(bot));
    }

    // The next quest, with the character alive: dead when it is looked for (a run stopped in a fight), back to life
    // first (the quest checks read the player).
    private IQuest? NextAlive()
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return Next();
            }
            catch (Died death) when (attempt < 3)
            {
                try
                {
                    bot.Respawn(death);
                }
                catch (Died)
                {
                }
            }
        }
    }

    public void Run()
    {
        var tries = 0;
        var deaths = 0;
        var calibrated = false;
        Died? died = null;
        IQuest? last = null;
        var stuckInRow = 0;
        // The town chores just run for a quest they put another before (below): not run again for that one.
        var choresDone = false;
        // Whether the run's start out of town was looked at (below).
        var startChecked = false;
        while (NextAlive() is { } quest)
        {
            // Levelling first only below an act boss's guide level (LevellingGuide); otherwise the quest is tried again and
            // again, leaving the game when it is too much; every try is experience. (A cap only against a quest the bot
            // cannot do at all.)
            tries = quest == last ? tries + 1 : 1;
            last = quest;
            if (tries > 300)
                throw new BotStopped($"{quest.Id} is still not done after {tries - 1} tries.");
            Bot.Log($"{quest.Title}: try {tries} at level {bot.Reader.ReadMainPlayer()?.Level}."); // (a death shows in the try below)
            Overlay.Quest = quest.Title;
            // Gold farming: no potions bought or drunk, its town chores included.
            bot.NoPotions = quest is GoldFarmQuest;
            if (bot.Input.Hook?.Blocked() is { } blocked && blocked != _blockedLogged)
            {
                _blockedLogged = blocked;
                Bot.Log($"Input hook: the game asked {blocked.CursorMoves} times to move the cursor, {blocked.CursorClips} to clip it, {blocked.FocusGrabs} to take the focus; all blocked.");
            }

            try
            {
                if (!calibrated)
                {
                    bot.CloseDialog(); // a dialog or shop left open by an earlier run
                    bot.Calibrate();
                    calibrated = true;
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
                if (!startChecked)
                {
                    var startArea = bot.Player().Area;
                    if (startArea != bot.Town && !bot.TownPortalHome("started out of town: to town for the chores first"))
                    {
                        Bot.Log($"Started out of town in {startArea}, and no town portal took her: to {bot.Town} by waypoint or on foot for the town chores first.");
                        bot.TravelTo(bot.Town);
                    }
                    if (bot.Player().Area != startArea)
                        Bot.Log($"Started out of town: in {bot.Player().Area} for the town chores first.");
                    startChecked = bot.Player().Area == bot.Town;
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
                SkillBinder.Bind(bot, ClassCombat.AttackSkillsOf(bot.Player().Class).Append(SkillId.Teleport).Append(SkillId.TomeOfTownPortal));
                CollectRewards();
                ReadBooks();
                if (bot.Player().Area == bot.Town && !choresDone)
                    new TownChores(bot, ui, bot.Items).Run(quick: bot.QuickReturn);
                choresDone = false;
                bot.QuickReturn = false;
                // The chores can put something first (gold farming for the mercenary's resurrection): that, not the quest
                // picked before them (run2254 at 02:30 and run2403 at 03:04: "Gold farming first: a mercenary", then
                // Khalim's Will all the same, and a death at the High Council). (Their round is not walked again for it:
                // run2449's second took 95 s, two more failed repairs among them.)
                if (Next() is { } first && first != quest)
                {
                    choresDone = true;
                    continue;
                }
                // An act boss only at the level the levelling guides reach it at (LevellingGuide): below it, levelling first.
                var guide = quest is TravelEastQuest or HellGateQuest ? 0 : LevellingGuide.BossLevel(bot.Act.Difficulty, quest.Id);
                if (guide > 0)
                    guide = Math.Max(guide, _bossTriedAt.GetValueOrDefault(quest.Id)) + _beatenByBoss.GetValueOrDefault(quest.Id) / 2;
                var wanted = Math.Max(Math.Max(quest.MinimumLevel, guide), HardTryLevel(quest));
                if (bot.Player().Level < wanted)
                {
                    using (Bot.Because($"level {bot.Player().Level} is below the {wanted} wanted for {quest.Title}: levelling first"))
                        LevelUp(wanted);
                    continue;
                }

                bot.Proof($"{quest.Id} start");
                Overlay.Quest = quest.Title;
                _levelling = false;
                using (Bot.Because($"the next quest not done: {quest.Title}"))
                    quest.Run(bot);
                stuckInRow = 0;
                if (quest.IsDone(bot))
                    bot.ProofQuestLog($"{quest.Id} done");
            }
            catch (Exception danger) when (danger is LowLife or TooDangerous)
            {
                // Too much for now: out of the game, and the quest again in a new one. Beaten by the act boss: the level
                // to reach before it goes up by one every second time, from the level it was first tried at.
                CountBossBeating(quest);
                try
                {
                    bot.ExitAndRetry(danger.Message);
                }
                catch (Died exitDeath)
                {
                    died = exitDeath;
                }
            }
            catch (NeedTown errand)
            {
                // An errand (selling, repairs): to town by portal, and back to the quest. (Fleeing the act boss counts
                // as a beating.)
                if (errand.Message.Contains("Life") || errand.Message.Contains("Mana"))
                    CountBossBeating(quest);
                try
                {
                    bot.Retreat(errand.Message);
                }
                catch (Died retreatDeath)
                {
                    died = retreatDeath;
                }
                catch (Stuck stuck)
                {
                    Bot.Log($"{stuck.Message} (going to town) Trying again.");
                }
                catch (Exception danger) when (danger is LowLife or TooDangerous)
                {
                    // Hurt too much on the way to town: out of the game.
                    CountBossBeating(quest);
                    try
                    {
                        bot.ExitAndRetry(danger.Message);
                    }
                    catch (Died exitDeath)
                    {
                        died = exitDeath;
                    }
                }
            }
            catch (Died death)
            {
                CountBossBeating(quest);
                died = death;
            }
            catch (Stuck stuck)
            {
                // Counted as a try: the next one starts from where the character is, on the map without the spots the
                // walk marked as blocked (a door that then opened). Stuck three times in a row: a new game.
                bot.GridHere().ClearBlocks();
                stuckInRow++;
                if (stuckInRow >= 3)
                {
                    stuckInRow = 0;
                    try
                    {
                        bot.ExitAndRetry($"{stuck.Message} Stuck three times in a row.");
                    }
                    catch (Died exitDeath)
                    {
                        died = exitDeath;
                    }
                }
                else
                {
                    Bot.Log($"{stuck.Message} Trying {quest.Id} again.");
                }
            }
            catch (Exception unexpected) when (unexpected is not BotStopped)
            {
                // A bug (a skill list empty at 3 mana stopped the whole run): logged with its stack and a picture, out of
                // the game and the quest again. Five within ten minutes: something keeps failing, the bot stops.
                _unexpected.Add(DateTime.UtcNow);
                _unexpected.RemoveAll(t => DateTime.UtcNow - t > TimeSpan.FromMinutes(10));
                Bot.Log($"Unexpected error in {quest.Id}: {unexpected}");
                bot.Screenshot($"error {unexpected.GetType().Name}");
                if (_unexpected.Count >= 5)
                    throw;
                try
                {
                    bot.ExitAndRetry($"Unexpected error: {unexpected.Message}");
                }
                catch (Died exitDeath)
                {
                    died = exitDeath;
                }
            }

            // Back to life in town and to the corpse; dying on the way there starts that again.
            while (died is { } death)
            {
                died = null;
                if (++deaths > 30)
                    throw new BotStopped("The character died 30 times; stopping.");
                try
                {
                    bot.Respawn(death);
                }
                catch (Died again)
                {
                    died = again;
                }
                catch (Stuck stuck)
                {
                    Bot.Log($"{stuck.Message} (going for the corpse) Trying again later.");
                }
                catch (Exception danger) when (danger is LowLife or TooDangerous)
                {
                    // Hurt again after coming back: out of the game; the corpse waits in town.
                    bot.ExitAndRetry(danger.Message);
                }
            }
        }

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
            ? GameSession.StartFromCharacterSelection(bot, next)
            : GameSession.NewGameOn(bot, next);
        if (!started || bot.Act.Difficulty != next)
            throw new BotStopped($"Could not start a game on {next}: in a game on {bot.Act.Difficulty}.");
        bot.Proof($"{next} begun");
        Run();
    }
}

/// <summary>A boss fought until dead.</summary>
internal static class Boss
{
    /// <summary>
    /// The boss (in sight) fought until dead: a fight ends when it is out of sight a moment (Andariel's "lost after
    /// 0.9 s"), so back to where it was last seen, and again; in an act boss's level with her own town portal standing.
    /// False when it is still alive (or never seen).
    /// </summary>
    public static bool Fight(Bot bot, Func<Monster, bool> isBoss, string name)
    {
        bool IsBoss(Monster m) => isBoss(m);
        Point? lastSeen = null;
        for (var round = 0; round < 12; round++)
        {
            if (bot.Reader.ReadMonsters().FirstOrDefault(IsBoss) is { } found)
            {
                if (round == 0)
                {
                    Bot.Log($"{name} found.");
                    bot.Proof($"{name} found");
                    // In an act boss's level: a way out left standing first (as for Duriel and the High Council), to
                    // walk into when life runs low and come back with the boss still hurt; opened here, where the boss
                    // is first seen, out of his reach (one cast beside Mephisto had her die on the way to it).
                    if (Bot.HitAndRun.Contains(bot.Player().Area) && bot.OpenPortalHere())
                        Bot.Log($"A town portal standing for the fight with {name}.");
                }

                // Far off, the game holds the boss without its life (it reads 0%, Andariel seen from the stairs):
                // up to it first, fighting on the way; only close does 0% mean dead.
                lastSeen = found.Position;
                if (Bot.Distance(bot.Player().Position, found.Position) > 25)
                {
                    bot.WalkTo(bot.GridHere(), found.Position, arriveWithin: 20, fight: true,
                        until: () => bot.Reader.ReadMonsters().FirstOrDefault(IsBoss) is { } b && Bot.Distance(bot.Player().Position, b.Position) <= 20);
                    continue;
                }

                if (found.LifePercent == 0)
                    break;
                // Immune to every skill she has (Nightmare's Countess, fire enchanted and magic resistant, hit with the
                // staff among her pack until she died): left for another game, whose roll of her modifiers may differ.
                if (bot.IsImmune(bot.Player(), found))
                {
                    Bot.Log($"{name} resists every skill she has (mods [{string.Join(", ", found.Mods)}]): left for another game.");
                    bot.Proof($"{name} immune");
                    return false;
                }

                bot.Fight(found.Id, seconds: 120);
            }
            else if (lastSeen is { } spot)
            {
                bot.WalkTo(bot.GridHere(), spot, arriveWithin: 10, fight: true, until: () => bot.Reader.ReadMonsters().Any(IsBoss));
                if (!bot.Reader.ReadMonsters().Any(IsBoss))
                    break;
            }
            else
            {
                break;
            }
        }

        return bot.Reader.ReadMonsters().FirstOrDefault(IsBoss) is not { } alive || alive.LifePercent == 0 && Bot.Distance(bot.Player().Position, alive.Position) <= 25;
    }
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
    private static string Marker(Bot bot) =>
        Path.Combine(BotFiles.Folder,
            bot.Act.Difficulty == Difficulty.Normal ? "respec-used.txt" : $"respec-used-{bot.Act.Difficulty}.txt");

    public QuestId Id => QuestId.Act1DenOfEvil;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) =>
        File.Exists(Marker(bot)) || bot.Player() is not { Class: CharacterClass.Sorceress } player
        // Points the build no longer spends: Energy past a Sorceress's 35 (the guides put none there; 80 went in before).
        || (player.BaseStats.GetValue(StatId.Energy) ?? 0) <= 45
        || !bot.Reader.ReadQuests().GetValueOrDefault(QuestId.Act1DenOfEvil).IsCompleted();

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
                bot.Input.PressKey(Native.VkReturn);
                nextEnter = DateTime.UtcNow.AddSeconds(1);
            }

            return false;
        }

        // Talk, Trade, Reset Stat/Skill Points (seen in the game).
        var done = Shop.ChooseOptionByKeys(bot, MonsterId.Akara, Reset, settle: 5, option: 2);
        bot.CloseDialog();
        Directory.CreateDirectory(Path.GetDirectoryName(Marker(bot))!);
        File.WriteAllText(Marker(bot), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {(done ? "reset" : "not reset")}");
        if (!done)
        {
            bot.Failure("Akara's respec did not reset the points.");
            return;
        }

        Bot.Log($"Respec: {bot.Player().GetStat(StatId.StatPoints)} stat and {bot.Player().GetStat(StatId.SkillPoints)} skill points to spend again.");
        bot.Proof("respec");
    }
}
