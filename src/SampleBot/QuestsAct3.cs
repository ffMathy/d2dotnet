using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;

/// <summary>
/// A part of Khalim's Will from the chest that holds it (Khalim's Eye in the Spider Cavern, his Brain in the Flayer
/// Dungeon's third level, his Heart in the Kurast Sewers' second level): whichever of the three Khalim chests the level
/// places, walked to, fought round, opened, and what it drops picked up.
/// </summary>
internal sealed class KhalimPartQuest(AreaId area, ItemId part) : IQuest
{
    private static readonly ObjectId[] Chests = [ObjectId.KhalimChest1, ObjectId.KhalimChest2, ObjectId.KhalimChest3];

    public QuestId Id => QuestId.Act3KhalimsWill;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => bot.HasItem(part) || Act3.WillMade(bot);

    public void Run(Bot bot)
    {
        bot.QuestItems.Add(part);
        Bot.Log($"Khalim's Will: {part} in {area}.");
        bot.TravelTo(area);
        var (chest, spot) = Chests.Select(c => (Chest: c, Spot: bot.PresetPosition(c))).FirstOrDefault(c => c.Spot is not null);
        if (spot is not { } at)
            throw new Stuck($"{area} has no Khalim chest.");
        bot.WalkTo(bot.GridHere(), at, arriveWithin: 8, fight: true);
        bot.FightNearby(25);
        bot.Proof($"at the {chest}");
        bool Dropped() => bot.Reader.ReadInventory().Items.Any(i => i.Class == part);
        if (!Dropped())
            bot.UseObject(chest, until: Dropped);
        Clock.Sleep(TimeSpan.FromMilliseconds(500), "KhalimPartQuest.Run");
        bot.FightNearby(15);
        bot.PickUpNearby();
        if (!bot.HasItem(part))
            throw new Stuck($"{part} is not in the inventory.");
        Bot.Log($"Khalim's Will: got {part}.");
        bot.Proof($"got {part}");
    }
}

/// <summary>
/// Khalim's Flail: the High Council at Travincal (three super uniques with their council members, round the temple
/// where the Compelling Orb stands) fought until one drops the flail, which is picked up.
/// </summary>
internal sealed class KhalimsFlailQuest : IQuest
{
    public QuestId Id => QuestId.Act3KhalimsWill;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => bot.HasItem(ItemId.KhalimsFlail) || Act3.WillMade(bot);

    public void Run(Bot bot)
    {
        bot.QuestItems.Add(ItemId.KhalimsFlail);
        Bot.Log("Khalim's Will: the flail from the High Council at Travincal.");
        bot.TravelTo(AreaId.Travincal);
        Act3.FightCouncil(bot, until: () => bot.HasItem(ItemId.KhalimsFlail));
        if (!bot.HasItem(ItemId.KhalimsFlail))
            throw new Stuck("No Khalim's Flail after the council.");
        Bot.Log("Khalim's Will: got Khalim's Flail.");
        bot.Proof("got Khalim's Flail");
    }
}

/// <summary>Khalim's Will: the eye, brain, heart and flail transmuted in the Horadric Cube.</summary>
internal sealed class TransmuteWillQuest : IQuest
{
    public QuestId Id => QuestId.Act3KhalimsWill;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => Act3.WillMade(bot);

    public void Run(Bot bot)
    {
        Bot.Log("Khalim's Will: the four parts into the cube.");
        bot.TravelTo(bot.Town);
        HoradricCube.Transmute(bot, CubeRecipes.KhalimsWill.Inputs, CubeRecipes.KhalimsWill.Output);
        Bot.Log("Khalim's Will is made.");
        bot.Proof("Khalim's Will");
    }
}

/// <summary>
/// The Compelling Orb at Travincal smashed with Khalim's Will in hand: the will worn in the weapon slot (what was there
/// goes to the inventory), the orb clicked; the stairs down to the Durance of Hate open.
/// </summary>
internal sealed class CompellingOrbQuest : IQuest
{
    public QuestId Id => QuestId.Act3KhalimsWill;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => Act3.OrbSmashed(bot);

    public void Run(Bot bot)
    {
        Bot.Log("Khalim's Will: to the Compelling Orb.");
        bot.TravelTo(AreaId.Travincal);
        var orb = bot.PresetPosition(ObjectId.CompellingOrb) ?? throw new Stuck("Travincal has no Compelling Orb.");
        bot.WalkTo(bot.GridHere(), orb, arriveWithin: 6, fight: true);
        bot.FightNearby(25);
        Act3.WearWill(bot);
        bot.UseObject(ObjectId.CompellingOrb, until: () => Act3.OrbSmashed(bot));
        Clock.Sleep(TimeSpan.FromMilliseconds(1500), "CompellingOrbQuest.Run");
        bot.ProofQuestLog($"after the orb ({bot.Reader.ReadQuests().GetValueOrDefault(QuestId.Act3KhalimsWill)})");
        if (!Act3.OrbSmashed(bot))
            throw new Stuck("The Compelling Orb is not smashed.");
        Bot.Log("The Compelling Orb is smashed.");
        Act3.WearOldWeapon(bot);
    }
}

/// <summary>
/// The Guardian: Mephisto in the Durance of Hate's third level. A sorceress with Teleport uses the moat trick (kolbot's
/// Mephisto.js, its spots and pauses): she shows herself at the moat's near end, goes round it to the far side, where
/// he follows to the water's edge and stands stuck, and fights him from there; his lightning took her from full life to
/// dead in five seconds face to face. Otherwise (or when he will not be lured) the plain fight.
/// </summary>
internal sealed class MephistoQuest : IQuest
{
    // (The level is a fixed map: the same world spots in every game.)
    private static readonly Point Bait = new(17563, 8072);
    private static readonly Point Stand = new(17610, 8094);
    private static readonly (Point Spot, int Pause)[] Round =
        [(new(17575, 8086), 350), (new(17584, 8091), 1200), (new(17600, 8095), 550), (Stand, 2500)];

    private readonly ClearAreaQuest _plain = new(QuestId.Act3TheGuardian, AreaId.DuranceOfHateLevel3, minimumLevel: 1, MonsterId.DeckardCain3,
        MonsterId.Mephisto);

    public QuestId Id => QuestId.Act3TheGuardian;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => _plain.IsDone(bot);

    public MonsterId[] RewardGivers => [MonsterId.DeckardCain3];

    public void Run(Bot bot)
    {
        if (!bot.CanCast(bot.Player(), SkillId.Teleport))
        {
            _plain.Run(bot);
            return;
        }

        Bot.Log("Act3TheGuardian: to Mephisto, for the moat trick.");
        bot.TravelTo(AreaId.DuranceOfHateLevel3);
        Monster? Mephisto() => bot.Reader.ReadMonsters().FirstOrDefault(m => m.IsEnemy && m.Class == MonsterId.Mephisto);
        // (The walk stops once he is near: fought on the way, he is not lured.)
        bool Near() => Mephisto() is { } m && bot.Player().Position.DistanceTo(m.Position) <= 40;
        bool AtTheMoat() => bot.Player().Position.DistanceTo(Stand) <= 8 && Mephisto() is { } m && Stand.DistanceTo(m.Position) <= 30;
        // Back through her own portal (it stands at the moat) with him still there: the fight at once, no new lure (the
        // walk back to the bait took her through his lightning).
        var lured = AtTheMoat();
        if (lured)
            Bot.Log("Back at the moat with Mephisto still there: fighting at once.");
        else
        {
            // Mana for the teleports first, short of his reach (with 20 she walked the round and he stayed put).
            bot.WalkTo(bot.GridHere(), new Point(17566, 8069), arriveWithin: 25, fight: true, until: Near);
            bot.TopUpMana(80);
            if (!Near())
                bot.WalkTo(bot.GridHere(), new Point(17566, 8069), arriveWithin: 4, fight: true, until: Near);
        }

        for (var round = 0; round < 5 && !lured; round++)
        {
            if (round > 0)
                bot.TopUpMana(70);
            MoveTo(bot, Bait);
            Clock.Sleep(TimeSpan.FromMilliseconds(350), "MephistoQuest.Run");
            for (var wait = 0; wait < 20 && Mephisto() is null; wait++)
                Clock.Sleep(TimeSpan.FromMilliseconds(250), "MephistoQuest.Run");
            if (Mephisto() is null)
                throw new Stuck("Mephisto is not in sight from the moat.");
            foreach (var (spot, pause) in Round)
            {
                MoveTo(bot, spot);
                if (spot != Stand)
                {
                    Clock.Sleep(TimeSpan.FromMilliseconds(pause), "MephistoQuest.Run");
                    continue;
                }

                // The way out cast while he is still coming round (not after, under his lightning), then he is waited
                // for only until he is in reach.
                var until = DateTime.UtcNow.AddMilliseconds(pause);
                if (bot.OpenPortalHere())
                    Bot.Log("A town portal standing at the moat.");
                while (DateTime.UtcNow < until && !(Mephisto() is { } m && bot.Player().Position.DistanceTo(m.Position) <= 27))
                    Clock.Sleep(TimeSpan.FromMilliseconds(100), "MephistoQuest.Run");
            }

            bot.FightNearby(10);
            MoveTo(bot, Stand);
            lured = Mephisto() is { } him && bot.Player().Position.DistanceTo(him.Position) <= 27;
            Bot.Log(lured ? $"Mephisto lured to the moat (at {Mephisto()!.Position})." : $"Mephisto not lured (round {round + 1}).");
        }

        if (!lured)
        {
            _plain.Run(bot);
            return;
        }

        bot.Proof("Mephisto at the moat");
        if (bot.OpenPortalHere())
            Bot.Log("A town portal standing for the fight with Mephisto.");
        for (var fight = 0; fight < 10 && Mephisto() is { } him && !(him.LifePercent == 0 && bot.Player().Position.DistanceTo(him.Position) <= 30); fight++)
        {
            if (bot.Player().Position.DistanceTo(Stand) > 3)
                MoveTo(bot, Stand);
            bot.Fight(him.Id, seconds: 60);
        }

        if (Mephisto() is null)
        {
            Bot.Log("Mephisto killed.");
            bot.Proof("Mephisto killed");
        }

        Clock.Sleep(TimeSpan.FromMilliseconds(2000), "MephistoQuest.Run");
        if (!IsDone(bot))
        {
            bot.TravelTo(bot.Town, fight: true);
            bot.TalkTo(MonsterId.DeckardCain3, speech: 6);
        }

        Bot.Log(IsDone(bot) ? "Act3TheGuardian: the goal is met." : "Act3TheGuardian: the quest log has not moved on.");
    }

    // A teleport there (across the water when need be), else a walk.
    private static void MoveTo(Bot bot, Point spot)
    {
        if (bot.Player().Position.DistanceTo(spot) <= 3)
            return;
        if (!bot.TeleportTo(spot))
            bot.WalkTo(bot.GridHere(), spot, arriveWithin: 2, fight: false);
    }
}

/// <summary>To Act 4 through the Hell Gate that opens by Mephisto's bridge once he is dead.</summary>
internal sealed class HellGateQuest : IQuest
{
    public string Title => "To Act 4 through the Hell Gate";

    public QuestId Id => QuestId.Act3TheGuardian;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => bot.HasBeenInAct(ActId.Act4);

    public void Run(Bot bot)
    {
        Bot.Log("To the Pandemonium Fortress through the Hell Gate.");
        bot.TravelTo(AreaId.DuranceOfHateLevel3);
        bool Through() => bot.Reader.ReadMainPlayer()?.Area != AreaId.DuranceOfHateLevel3 || bot.Reader.ReadMenus().LoadingScreen;
        // Up to it until in sight (walking onto it takes her through: the act's closing cinematic then plays).
        if (bot.PresetPosition(ObjectId.HellGate) is { } gate)
            bot.WalkTo(bot.GridHere(), gate, arriveWithin: 8, fight: true,
                until: () => Through() || bot.Reader.ReadObjects().Any(o => o.Class == ObjectId.HellGate && bot.Player().Position.DistanceTo(o.Position) < 10));
        if (!Through())
            bot.UseObject(ObjectId.HellGate, until: Through);
        if (!bot.WaitThroughCinematic(AreaId.PandemoniumFortress))
            throw new Stuck("Could not take the Hell Gate.");
        bot.WaitForArea(AreaId.PandemoniumFortress, seconds: 20);
        bot.Proof("in the Pandemonium Fortress");
    }
}

/// <summary>
/// The Blackened Temple: the High Council at Travincal dead (most fall getting Khalim's Flail), then Cain told.
/// </summary>
internal sealed class BlackenedTempleQuest : IQuest
{
    public QuestId Id => QuestId.Act3TheBlackenedTemple;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => Act3.GoalMet(bot, Id);

    public MonsterId[] RewardGivers => [MonsterId.DeckardCain3];

    public void Run(Bot bot)
    {
        Bot.Log("The Blackened Temple: the High Council at Travincal.");
        bot.TravelTo(AreaId.Travincal);
        Act3.FightCouncil(bot, until: () => Act3.GoalMet(bot, Id));
        if (!IsDone(bot))
        {
            bot.TravelTo(bot.Town);
            bot.TalkTo(MonsterId.DeckardCain3, speech: 6);
        }

        bot.ProofQuestLog($"{Id} ({bot.Reader.ReadQuests().GetValueOrDefault(Id)})");
    }
}

/// <summary>
/// Lam Esen's Tome: the book on its altar in one of the six Kurast temples (the one whose level places it), picked up
/// and given to Alkor: five stat points.
/// </summary>
internal sealed class LamEsensTomeQuest : IQuest
{
    private static readonly AreaId[] Temples =
    [
        AreaId.RuinedTemple, AreaId.DisusedFane, AreaId.ForgottenReliquary, AreaId.ForgottenTemple, AreaId.RuinedFane, AreaId.DisusedReliquary,
    ];

    public QuestId Id => QuestId.Act3LamEsensTome;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => Act3.GoalMet(bot, Id);

    public MonsterId[] RewardGivers => [MonsterId.Alkor];

    public void Run(Bot bot)
    {
        if (!bot.HasItem(ItemId.LamEsensTome))
        {
            bot.QuestItems.Add(ItemId.LamEsensTome);
            var temple = Temples.FirstOrDefault(t => bot.PresetPosition(ObjectId.LamEsensTome, t) is not null);
            if (temple == default)
                throw new BotStopped("No Kurast temple places Lam Esen's Tome.");
            Bot.Log($"Lam Esen's Tome: in {temple}.");
            Act3.FetchFrom(bot, temple, ObjectId.LamEsensTome, ItemId.LamEsensTome);
        }

        bot.TravelTo(bot.Town);
        bot.TalkTo(MonsterId.Alkor, speech: 6);
        bot.ProofQuestLog($"{Id} ({bot.Reader.ReadQuests().GetValueOrDefault(Id)})");
    }
}

/// <summary>
/// The Blade of the Old Religion: the Gidbinn from its altar in the Flayer Jungle (fought for: the altar calls
/// Flayers), given to Ormus; the reward is a ring from him (and a free mercenary from Asheara).
/// </summary>
internal sealed class GidbinnQuest : IQuest
{
    public QuestId Id => QuestId.Act3BladeOfTheOldReligion;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => Act3.GoalMet(bot, Id);

    public MonsterId[] RewardGivers => [MonsterId.Ormus];

    public void Run(Bot bot)
    {
        // Once Ormus has the Gidbinn the quest log says "Talk to Asheara": the quest ends with her (a free mercenary).
        // Tried first when the Gidbinn is not carried (it may be given already); cheap, she is in town.
        if (!bot.HasItem(ItemId.TheGidbinn) && bot.Player().Area == bot.Town)
        {
            bot.TalkTo(MonsterId.Asheara, speech: 4);
            if (IsDone(bot))
            {
                bot.ProofQuestLog($"{Id} ({bot.Reader.ReadQuests().GetValueOrDefault(Id)})");
                return;
            }
        }

        if (!bot.HasItem(ItemId.TheGidbinn))
        {
            // Ormus starts the quest: until then the altar burns and calls Flayers, but gives no Gidbinn (Nightmare: three
            // tries at the altar, the quest's status None; Normal: the first try failed alike, Ormus talked to, the next
            // gave it and the status became QuestInitiated).
            if (bot.Reader.ReadQuests().GetValueOrDefault(Id) == QuestStatus.None)
            {
                Bot.Log("The Blade of the Old Religion is not started: Ormus first.");
                bot.TravelTo(bot.Town);
                bot.TalkTo(MonsterId.Ormus, speech: 6);
                Bot.Log($"The Blade of the Old Religion after Ormus: {bot.Reader.ReadQuests().GetValueOrDefault(Id)}.");
            }

            bot.QuestItems.Add(ItemId.TheGidbinn);
            Bot.Log("The Blade of the Old Religion: the Gidbinn in the Flayer Jungle.");
            Act3.FetchFrom(bot, AreaId.FlayerJungle, ObjectId.GidbinnAltar, ItemId.TheGidbinn, ObjectId.GidbinnAltarDecoy);
        }

        bot.TravelTo(bot.Town);
        bot.TalkTo(MonsterId.Ormus, speech: 6);
        bot.TalkTo(MonsterId.Asheara, speech: 4);
        bot.ProofQuestLog($"{Id} ({bot.Reader.ReadQuests().GetValueOrDefault(Id)})");
    }
}

/// <summary>
/// The Golden Bird: a Jade Figurine (dropped by an Act 3 unique monster) to Meshif, who gives the Golden Bird; the bird
/// to Alkor, who makes a Potion of Life (+20 life for good) when talked to again; the potion drunk.
/// </summary>
internal sealed class GoldenBirdQuest : IQuest
{
    private static readonly AreaId[] Hunting = [AreaId.SpiderForest, AreaId.GreatMarsh, AreaId.FlayerJungle, AreaId.LowerKurast];

    public QuestId Id => QuestId.Act3TheGoldenBird;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => Act3.GoalMet(bot, Id) && !bot.HasItem(ItemId.PotionOfLife);

    public void Run(Bot bot)
    {
        bot.QuestItems.UnionWith([ItemId.AJadeFigurine, ItemId.TheGoldenBird, ItemId.PotionOfLife]);
        if (!bot.HasItem(ItemId.AJadeFigurine) && !bot.HasItem(ItemId.TheGoldenBird) && !bot.HasItem(ItemId.PotionOfLife))
        {
            // The figurine drops from a unique monster: the wilderness explored until one is picked up.
            foreach (var area in Hunting)
            {
                Bot.Log($"The Golden Bird: hunting unique monsters for the Jade Figurine in {area}.");
                bot.TravelTo(area);
                bot.ExploreLevel(until: () => bot.HasItem(ItemId.AJadeFigurine));
                bot.PickUpNearby(30);
                if (bot.HasItem(ItemId.AJadeFigurine))
                    break;
            }

            if (!bot.HasItem(ItemId.AJadeFigurine))
                throw new Stuck("No Jade Figurine yet.");
        }

        bot.TravelTo(bot.Town);
        if (bot.HasItem(ItemId.AJadeFigurine))
            bot.TalkTo(MonsterId.Meshif2, speech: 6);
        for (var talk = 0; talk < 3 && bot.HasItem(ItemId.TheGoldenBird); talk++)
            bot.TalkTo(MonsterId.Alkor, speech: 6);
        if (!bot.HasItem(ItemId.PotionOfLife))
            bot.TalkTo(MonsterId.Alkor, speech: 6);
        if (bot.Reader.ReadInventory().Items.FirstOrDefault(i => i.Class == ItemId.PotionOfLife && i.Location == ItemLocation.Inventory) is { } potion)
        {
            InventoryPanel.Open(bot);
            bot.Ui.ClickRightPanel(InventoryPanel.CentreOf(potion), right: true);
            Clock.Sleep(TimeSpan.FromMilliseconds(600), "GoldenBirdQuest.Run");
            bot.ClosePanels();
            Bot.Log("Drank the Potion of Life.");
        }

        bot.ProofQuestLog($"{Id} ({bot.Reader.ReadQuests().GetValueOrDefault(Id)})");
    }
}

/// <summary>What the Act 3 quests share.</summary>
internal static class Act3
{
    /// <summary>True once the quest's goal is met (the reward pending or granted, or the log says completed).</summary>
    // (The rule moved to D2Dotnet.Game.QuestStatusExtensions.IsGoalMet, stage 11.)
    public static bool GoalMet(Bot bot, QuestId id) => bot.Reader.ReadQuests().GetValueOrDefault(id).IsGoalMet();

    /// <summary>
    /// The High Council round the temple at Travincal fought, the nearest member still standing next, picking up what
    /// they drop, until <paramref name="until"/> holds or none is in sight.
    /// </summary>
    public static void FightCouncil(Bot bot, Func<bool> until)
    {
        var orb = bot.PresetPosition(ObjectId.CompellingOrb) ?? throw new Stuck("Travincal has no Compelling Orb.");
        bool CouncilNear() => bot.Reader.ReadMonsters().Any(m => m.IsEnemy && m.Type is MonsterType.SuperUnique
            && bot.Player().Position.DistanceTo(m.Position) <= 35);
        // A way out first, opened before the council is met (as for Duriel): a flight is a walk into it, and the way
        // back keeps what they lost.
        bot.WalkTo(bot.GridHere(), orb, arriveWithin: 10, fight: true, until: CouncilNear);
        if (CouncilNear() && bot.OpenPortalHere())
            Bot.Log("The High Council near: a town portal left standing for the fight.");
        bot.WalkTo(bot.GridHere(), orb, arriveWithin: 10, fight: true);
        for (var round = 0; round < 6 && !until(); round++)
        {
            bot.FightNearby(40);
            bot.PickUpNearby(30);
            // The council members wander off the temple: the nearest one still standing next.
            if (bot.Reader.ReadMonsters().Where(m => m.IsEnemy && m.Type is MonsterType.SuperUnique or MonsterType.Unique)
                    .MinBy(m => bot.Player().Position.DistanceTo(m.Position)) is not { } member)
                break;
            bot.WalkTo(bot.GridHere(), member.Position, arriveWithin: 10, fight: true);
        }

        bot.PickUpNearby(40);
    }

    /// <summary>To the object the level places, fought round, clicked until the item drops, and the item picked up.</summary>
    public static void FetchFrom(Bot bot, AreaId area, ObjectId container, ItemId item, params ObjectId[] others)
    {
        bot.TravelTo(area);
        // (The level may place another class of it: the Flayer Jungle's map has the Gidbinn's altar as its "decoy", 252.)
        ObjectId[] classes = [container, .. others];
        var (placed, spot) = classes.Select(c => (Class: c, Spot: bot.PresetPosition(c))).FirstOrDefault(c => c.Spot is not null);
        if (spot is not { } at)
            throw new Stuck($"{area} has no {container}.");
        bot.WalkTo(bot.GridHere(), at, arriveWithin: 6, fight: true);
        bot.FightNearby(25);
        // Whichever of the classes the game shows there (the decoy preset may be made the real one).
        var player = bot.Player();
        var shown = bot.Reader.ReadObjects().Where(o => classes.Contains(o.Class)).MinBy(o => player.Position.DistanceTo(o.Position))?.Class ?? placed;
        Bot.Log($"At the {shown} (the map places a {placed}).");
        bool Dropped() => bot.Reader.ReadInventory().Items.Any(i => i.Class == item);
        if (!Dropped())
            bot.UseObject(shown, until: Dropped);
        // What the container calls (the Gidbinn's altar: Flayers, one of them a unique that drops the Gidbinn near it)
        // fought round it for up to a minute, picking up as they fall, until the item is carried.
        var until = DateTime.UtcNow.AddSeconds(60);
        var quiet = 0;
        while (!bot.HasItem(item) && DateTime.UtcNow < until && quiet < 3)
        {
            Clock.Sleep(TimeSpan.FromMilliseconds(800), "Act3.FetchFrom");
            var here = bot.Player().Position;
            var near = bot.Reader.ReadMonsters().Count(m => m.IsEnemy && here.DistanceTo(m.Position) <= 30);
            quiet = near == 0 ? quiet + 1 : 0;
            bot.FightNearby(30);
            bot.PickUpNearby(30);
        }

        if (!bot.HasItem(item))
            throw new Stuck($"No {item} after the {shown}.");
        Bot.Log($"Got {item}.");
        bot.Proof($"got {item}");
    }

    /// <summary>True once Khalim's Will is carried or worn, or the orb is smashed with it.</summary>
    public static bool WillMade(Bot bot) => bot.HasItem(ItemId.KhalimsWill) || OrbSmashed(bot);

    /// <summary>
    /// True once the Compelling Orb is smashed: the Khalim's Will quest done (its reward granted, or the goal met in the
    /// game it was done in).
    /// </summary>
    public static bool OrbSmashed(Bot bot) =>
        bot.Reader.ReadQuests().GetValueOrDefault(QuestId.Act3KhalimsWill) is var status
        && (status & (QuestStatus.RewardGranted | QuestStatus.PrimaryGoalCompleted)) != 0;

    /// <summary>The weapon Khalim's Will replaced, worn again once the orb is smashed.</summary>
    public static UnitId? OldWeapon { get; private set; }

    /// <summary>
    /// The weapon worn before Khalim's Will back in its slot (the will is no use once the orb is smashed: she went to
    /// Mephisto with it in hand); the will into the inventory, or dropped and left when it has no room.
    /// </summary>
    public static void WearOldWeapon(Bot bot, ItemId instead = ItemId.KhalimsWill)
    {
        var inventory = bot.Reader.ReadInventory();
        if (!inventory.Items.Any(i => i.Class == instead && i.Location == ItemLocation.Equipped))
            return;
        // (Not remembered after a restart: the best weapon she carries.)
        var player = bot.Player();
        var weapon = inventory.Items.FirstOrDefault(i => i.Id == OldWeapon && i.Location == ItemLocation.Inventory)
            ?? inventory.Items.Where(i => i.Location == ItemLocation.Inventory && !i.IsQuestItem && bot.Items.SlotOf(i) == Slot.Weapon
                                          && bot.Items.CanWear(player, i))
                .MaxBy(i => bot.Items.Score(i, player.Class) ?? 0);
        if (weapon is null)
        {
            Bot.Log($"No weapon of hers to wear again instead of {instead}.");
            return;
        }

        bot.ClosePanels();
        InventoryPanel.Open(bot);
        bot.Ui.ClickRightPanel(InventoryPanel.CentreOf(weapon));
        Clock.Sleep(TimeSpan.FromMilliseconds(400), "Act3.WearOldWeapon");
        var rect = TownChores.SlotRects[Slot.Weapon];
        bot.Ui.ClickRightPanel((rect.X + rect.Width / 2, rect.Y + rect.Height / 2));
        Clock.Sleep(TimeSpan.FromMilliseconds(500), "Act3.WearOldWeapon");
        if (bot.Reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor) is { } will)
        {
            int width = will.Info?.InventoryWidth ?? 2, height = will.Info?.InventoryHeight ?? 3;
            var carried = bot.Reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();
            if (InventoryPanel.FreePlace(carried, width, height) is { } place)
            {
                bot.Ui.ClickRightPanel(InventoryPanel.CentreOfCells(place, width, height));
                Clock.Sleep(TimeSpan.FromMilliseconds(400), "Act3.WearOldWeapon");
            }
        }

        bot.ClosePanels();
        if (bot.Reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor && i.Class == instead) is { } held)
        {
            bot.QuestItems.Remove(instead);
            bot.ClearCursor();
            bot.IgnoreItem(held.Id);
        }

        var worn = bot.Reader.ReadInventory().Items.Any(i => i.Id == weapon.Id && i.Location == ItemLocation.Equipped);
        Bot.Log(worn ? $"Wearing her {weapon.Class} again instead of {instead}." : $"Could not wear her {weapon.Class} again.");
    }

    /// <summary>Khalim's Will into the weapon slot (from the inventory); what was there goes where the will was.</summary>
    public static void WearWill(Bot bot) => WearInHand(bot, ItemId.KhalimsWill);

    /// <summary>A quest weapon (Khalim's Will, the Hellforge Hammer) from the inventory into the weapon slot; what was there goes where it was, remembered.</summary>
    public static void WearInHand(Bot bot, ItemId item)
    {
        var inventory = bot.Reader.ReadInventory();
        if (inventory.Items.Any(i => i.Class == item && i.Location == ItemLocation.Equipped))
            return;
        var will = inventory.Items.FirstOrDefault(i => i.Class == item && i.Location == ItemLocation.Inventory)
            ?? throw new Stuck($"{item} is not in the inventory.");
        bot.ClosePanels();
        InventoryPanel.Open(bot);
        bot.Ui.ClickRightPanel(InventoryPanel.CentreOf(will));
        Clock.Sleep(TimeSpan.FromMilliseconds(400), "Act3.WearInHand");
        var rect = TownChores.SlotRects[Slot.Weapon];
        bot.Ui.ClickRightPanel((rect.X + rect.Width / 2, rect.Y + rect.Height / 2));
        Clock.Sleep(TimeSpan.FromMilliseconds(500), "Act3.WearInHand");
        // What came off (the old weapon) back where the will was; remembered, to be worn again after the orb.
        if (bot.Reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor) is { } old)
        {
            OldWeapon = old.Id;
            bot.Ui.ClickRightPanel(InventoryPanel.CentreOf(will));
            Clock.Sleep(TimeSpan.FromMilliseconds(400), "Act3.WearInHand");
        }

        bot.ClosePanels();
        bot.ClearCursor();
        if (!bot.Reader.ReadInventory().Items.Any(i => i.Class == item && i.Location == ItemLocation.Equipped))
            throw new Stuck($"Could not wear {item}.");
        Bot.Log($"Wearing {item}.");
    }
}

/// <summary>
/// The Horadric Cube (horadriccubelayouthd.json, a left panel: the 3 by 4 grid from (431, 534), cells of 98; the
/// Transmute button at (520, 969)): items from the inventory put into it, transmuted, and what comes out taken back
/// into the inventory.
/// </summary>
internal static class HoradricCube
{
    private const int GridX = 431, GridY = 534, Cell = 98, ButtonX = 520, ButtonY = 969, Columns = 3, Rows = 4;

    /// <summary>Transmutes the items (taken from the inventory) into <paramref name="output"/>, which ends in the inventory.</summary>
    public static void Transmute(Bot bot, IReadOnlyList<ItemId> inputs, ItemId output, bool makeRoom = true)
    {
        var ui = bot.Ui;
        bot.ClosePanels();
        var outputInfo = bot.Data.Items.Find(output);
        int outWidth = outputInfo?.InventoryWidth ?? 2, outHeight = outputInfo?.InventoryHeight ?? 3;
        // (Not for one rune out of three: the inputs leave the room it takes.)
        if (makeRoom)
            bot.MakeRoomFor(outWidth, outHeight, dropKept: output is not (ItemId.RejuvenationPotion or ItemId.FullRejuvenationPotion));
        InventoryPanel.Open(bot);
        var cube = Carried(bot).FirstOrDefault(i => i.Class == ItemId.HoradricCube) ?? throw new Stuck("No Horadric Cube in the inventory.");
        ui.ClickRightPanel(InventoryPanel.CentreOf(cube), right: true);
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (DateTime.UtcNow < deadline && !bot.Reader.ReadMenus().Cube)
            Clock.Sleep(TimeSpan.FromMilliseconds(100), "HoradricCube.Transmute");
        if (!bot.Reader.ReadMenus().Cube)
            throw new Stuck("The Horadric Cube did not open.");

        // Whatever is in it already (an axe, a failed recipe's leftovers) would spoil the recipe: out first.
        if (EmptyCube(bot))
        {
            InventoryPanel.Open(bot);
            cube = Carried(bot).FirstOrDefault(i => i.Class == ItemId.HoradricCube) ?? throw new Stuck("No Horadric Cube in the inventory.");
            ui.ClickRightPanel(InventoryPanel.CentreOf(cube), right: true);
            deadline = DateTime.UtcNow.AddSeconds(2);
            while (DateTime.UtcNow < deadline && !bot.Reader.ReadMenus().Cube)
                Clock.Sleep(TimeSpan.FromMilliseconds(100), "HoradricCube.Transmute");
            if (!bot.Reader.ReadMenus().Cube)
                throw new Stuck("The Horadric Cube did not open again after emptying it.");
        }

        // Packed column by column, the biggest first.
        var cubeGrid = new ItemGrid(Columns, Rows, []);
        foreach (var input in inputs.OrderByDescending(i => Size(bot, i)))
        {
            var item = Carried(bot).FirstOrDefault(i => i.Class == input) ?? throw new Stuck($"No {input} in the inventory.");
            int width = item.Info?.InventoryWidth ?? 1, height = item.Info?.InventoryHeight ?? 1;
            var cell = cubeGrid.FreePlace(width, height) ?? throw new Stuck($"No room in the cube for {input}.");
            cubeGrid = cubeGrid.Occupy(cell.X, cell.Y, width, height);
            ui.ClickRightPanel(InventoryPanel.CentreOf(item));
            Clock.Sleep(TimeSpan.FromMilliseconds(400), "HoradricCube.Transmute");
            // Only that item into the cube: something else on the cursor (a click that missed) is put back instead.
            if (bot.Reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor) is not { } held || held.Id != item.Id)
            {
                bot.ClosePanels();
                bot.ClearCursor();
                throw new Stuck($"The {input} for the cube was not picked up.");
            }

            ui.ClickLeftPanel((GridX + Cell * cell.X + Cell * width / 2, GridY + Cell * cell.Y + Cell * height / 2));
            Clock.Sleep(TimeSpan.FromMilliseconds(400), "HoradricCube.Transmute");
        }

        ui.ClickLeftPanel((ButtonX + 60, ButtonY + 40));
        Clock.Sleep(TimeSpan.FromMilliseconds(1200), "HoradricCube.Transmute");

        // What came out (where the game put it: a rejuvenation lands in the bottom right cell), into the first free
        // place of the inventory.
        var made = bot.Reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cube && i.Class == output);
        if (made is null)
        {
            var left = bot.Reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Cube).Select(i => i.Class);
            bot.ClosePanels();
            throw new Stuck($"No {output} in the cube after the transmute (in it: {string.Join(", ", left)}).");
        }

        Bot.Log($"The cube made a {output} (at {made.Position.X},{made.Position.Y} in it).");
        ui.ClickLeftPanel((GridX + Cell * made.Position.X + Cell * outWidth / 2, GridY + Cell * made.Position.Y + Cell * outHeight / 2));
        Clock.Sleep(TimeSpan.FromMilliseconds(400), "HoradricCube.Transmute");
        if (InventoryPanel.FreePlace(Carried(bot), outWidth, outHeight) is { } place)
        {
            ui.ClickRightPanel(InventoryPanel.CentreOfCells(place, outWidth, outHeight));
            Clock.Sleep(TimeSpan.FromMilliseconds(400), "HoradricCube.Transmute");
        }

        bot.ClosePanels();
        bot.ClearCursor();
        bot.PickUpNearby(10);
        if (!bot.HasItem(output))
            throw new Stuck($"No {output} after the transmute.");
    }

    /// <summary>
    /// Takes everything out of the open cube, one item at a time: picked up from its cell, then into the inventory where
    /// it fits, else dropped at her feet (ClearCursor) and left there. True when something was
    /// taken out (the panels are closed then).
    /// </summary>
    internal static bool EmptyCube(Bot bot)
    {
        var ui = bot.Ui;
        var emptied = false;
        for (var n = 0; n < 12; n++)
        {
            if (bot.Reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cube) is not { } stray)
                break;
            if (!bot.Reader.ReadMenus().Cube)
            {
                InventoryPanel.Open(bot);
                var cube = Carried(bot).FirstOrDefault(i => i.Class == ItemId.HoradricCube);
                if (cube is null)
                    break;
                ui.ClickRightPanel(InventoryPanel.CentreOf(cube), right: true);
                Clock.Sleep(TimeSpan.FromMilliseconds(600), "HoradricCube.EmptyCube");
            }

            int width = stray.Info?.InventoryWidth ?? 1, height = stray.Info?.InventoryHeight ?? 1;
            Bot.Log($"Taking {stray.Class} out of the Horadric Cube (it was left in it).");
            ui.ClickLeftPanel((GridX + Cell * stray.Position.X + Cell * width / 2, GridY + Cell * stray.Position.Y + Cell * height / 2));
            Clock.Sleep(TimeSpan.FromMilliseconds(400), "HoradricCube.EmptyCube");
            if (!bot.Reader.ReadInventory().Items.Any(i => i.Id == stray.Id && i.Location == ItemLocation.Cursor))
            {
                Bot.Log($"The {stray.Class} in the cube was not picked up.");
                break;
            }

            bot.ClosePanels();
            bot.ClearCursor();
            // Dropped for want of room: left there (picking it up again would only want a trip to town to sell).
            if (bot.Reader.ReadInventory().Items.Any(i => i.Id == stray.Id && i.Location == ItemLocation.Ground))
                bot.IgnoreItem(stray.Id);
            emptied = true;
        }

        if (emptied)
            bot.ClosePanels();
        return emptied;
    }

    private static int Size(Bot bot, ItemId item) => bot.Data.Items.Find(item) is { } info ? info.InventoryWidth * info.InventoryHeight : 1;

    private static List<Item> Carried(Bot bot) =>
        bot.Reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();
}
