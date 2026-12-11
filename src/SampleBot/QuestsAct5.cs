using D2Dotnet;
using D2Dotnet.Game;

/// <summary>
/// Prison of Ice: Anya frozen in the Frozen River found (her first word asks for Malah's thawing potion), the potion
/// fetched from Malah, Anya thawed with it, and Malah told: her Scroll of Resistance (read for +10 to every
/// resistance, see <see cref="QuestRunner"/>).
/// </summary>
internal sealed class PrisonOfIceQuest : IQuest
{
    public QuestId Id => QuestId.Act5PrisonOfIce;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => Act3.GoalMet(bot, Id) && !bot.HasItem(ItemId.ScrollOfResistance);

    public MonsterId[] RewardGivers => [MonsterId.Malah];

    public void Run(Bot bot)
    {
        bot.QuestItems.UnionWith([ItemId.MalahsPotion, ItemId.ScrollOfResistance]);
        if (!Act3.GoalMet(bot, Id))
        {
            if (!bot.HasItem(ItemId.MalahsPotion))
            {
                // Anya seen first: until then Malah has no potion to give.
                Bot.Log("Prison of Ice: to Anya in the Frozen River.");
                GoToAnya(bot);
                bot.UseObject(ObjectId.FrozenAnya);
                Clock.Sleep(TimeSpan.FromMilliseconds(3000), "PrisonOfIceQuest.Run");
                bot.TravelTo(bot.Town, fight: true);
                bot.TalkTo(MonsterId.Malah, speech: 5);
                if (!bot.HasItem(ItemId.MalahsPotion))
                    throw new Stuck("Malah gave no thawing potion.");
            }

            Bot.Log("Prison of Ice: Anya thawed with Malah's potion.");
            GoToAnya(bot);
            bot.UseObject(ObjectId.FrozenAnya, until: () => !bot.HasItem(ItemId.MalahsPotion));
            Clock.Sleep(TimeSpan.FromMilliseconds(3000), "PrisonOfIceQuest.Run");
            bot.Proof(bot.HasItem(ItemId.MalahsPotion) ? "Anya still frozen" : "Anya thawed");
            bot.TravelTo(bot.Town, fight: true);
        }

        if (!bot.HasItem(ItemId.ScrollOfResistance))
            bot.TalkTo(MonsterId.Malah, speech: 5);
        bot.ProofQuestLog($"{Id} ({bot.Reader.ReadQuests().GetValueOrDefault(Id)})");
    }

    private static void GoToAnya(Bot bot)
    {
        bot.TravelTo(AreaId.FrozenRiver);
        // The map places her as Drehya's wilderness start (object 460), not as Frozen Anya (558): by any of them.
        var anya = bot.PresetPosition(ObjectId.FrozenAnya) ?? bot.PresetPosition(ObjectId.DrehyaWildernessStartPosition)
            ?? bot.PresetMonster(MonsterId.Drehya2) ?? bot.PresetMonster(MonsterId.Drehya)
            ?? throw new Stuck("The Frozen River places no Anya.");
        Bot.Log($"Prison of Ice: Anya is placed at {anya}.");
        bot.WalkTo(bot.GridHere(), anya, arriveWithin: 6, fight: true);
        bot.FightNearby(25);
    }
}

/// <summary>
/// Betrayal of Harrogath: Nihlathak in the Halls of Vaught (through Anya's red portal in town to his temple), killed,
/// and Anya told (she personalizes an item).
/// </summary>
internal sealed class BetrayalOfHarrogathQuest : IQuest
{
    public QuestId Id => QuestId.Act5BetrayalOfHarrogath;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => Act3.GoalMet(bot, Id);

    public MonsterId[] RewardGivers => [MonsterId.Drehya];

    public void Run(Bot bot)
    {
        Bot.Log("Betrayal of Harrogath: to Nihlathak in the Halls of Vaught.");
        var here = bot.Reader.ReadMainPlayer()?.Area;
        if (here is not (AreaId.NihlathaksTemple or AreaId.HallsOfAnguish or AreaId.HallsOfPain or AreaId.HallsOfVaught))
        {
            // No way on foot from Harrogath: the red portal to his temple, which Anya opens by her once she is told
            // in town (the travel stopped with "No route from Harrogath to HallsOfVaught").
            bot.TravelTo(bot.Town, fight: true);
            bot.TalkTo(MonsterId.Drehya, speech: 6);
            if (!bot.Reader.ReadObjects().Any(o => o.IsRedPortal))
                throw new Stuck("Anya opened no red portal to Nihlathak's Temple.");
            Bot.Log("Betrayal of Harrogath: through Anya's red portal to Nihlathak's Temple.");
            if (!bot.UseObject(ObjectId.PermanentTownPortal, until: () => bot.Reader.ReadMainPlayer()?.Area == AreaId.NihlathaksTemple))
                throw new Stuck("The red portal did not take her to Nihlathak's Temple.");
        }

        bot.TravelTo(AreaId.HallsOfVaught);
        if (bot.PresetPosition(ObjectId.NihlathakWildernessStartPositionName) is { } spot)
            bot.WalkTo(bot.GridHere(), spot, arriveWithin: 20, fight: true,
                until: () => bot.Reader.ReadMonsters().Any(m => m.IsEnemy && m.Class == MonsterId.Nihlathak));
        else
            bot.ExploreLevel(until: () => bot.Reader.ReadMonsters().Any(m => m.IsEnemy && m.Class == MonsterId.Nihlathak));
        if (Boss.Fight(bot, m => m.IsEnemy && m.Class == MonsterId.Nihlathak, "Nihlathak"))
        {
            Bot.Log("Nihlathak killed.");
            bot.Proof("Nihlathak killed");
        }

        bot.PickUpNearby(30);
        if (!IsDone(bot))
        {
            bot.TravelTo(bot.Town, fight: true);
            bot.TalkTo(MonsterId.Drehya, speech: 6);
        }

        Bot.Log(IsDone(bot) ? $"{Id}: the goal is met." : $"{Id}: the quest log has not moved on.");
    }
}

/// <summary>
/// Rite of Passage: the Altar of the Heavens on Arreat Summit touched, and the three Ancients it wakes (Talic, Madawc,
/// Korlic) fought until all are dead.
/// </summary>
internal sealed class RiteOfPassageQuest : IQuest
{
    private static readonly MonsterId[] Ancients = [MonsterId.AncientBarbarian, MonsterId.AncientBarbarian2, MonsterId.AncientBarbarian3];

    public QuestId Id => QuestId.Act5RiteOfPassage;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => Act3.GoalMet(bot, Id);

    public MonsterId[] RewardGivers => [MonsterId.QualKehk];

    public void Run(Bot bot)
    {
        Bot.Log("Rite of Passage: to the Ancients on Arreat Summit.");
        bot.TravelTo(AreaId.ArreatSummit);
        var altar = bot.PresetPosition(ObjectId.AncientsAltar) ?? throw new Stuck("Arreat Summit places no altar.");
        bot.WalkTo(bot.GridHere(), altar, arriveWithin: 6, fight: true);
        // (Alive, not only there: on their pedestals they were taken as awake, and the try ended at once, the fight
        // loop finding none to fight.)
        bool Awake() => bot.Reader.ReadMonsters().Any(m => m.IsEnemy && Ancients.Contains(m.Class) && m.LifePercent > 0);
        if (!Awake())
        {
            bot.UseObject(ObjectId.AncientsAltar);
            // Their speech, then they come down from their pedestals.
            var until = DateTime.UtcNow.AddSeconds(20);
            while (!Awake() && DateTime.UtcNow < until)
            {
                bot.CloseDialog();
                Clock.Sleep(TimeSpan.FromMilliseconds(1000), "RiteOfPassageQuest.Run");
            }
        }

        bot.Proof("the Ancients");
        // Rounds until none is left: right after the altar they are not fightable for a moment (each first try ended
        // in 2 s, the next one fought), so up to 20 s with none to fight before giving up.
        var idleSince = DateTime.UtcNow;
        for (var round = 0; round < 30 && !IsDone(bot) && DateTime.UtcNow - idleSince < TimeSpan.FromSeconds(20); round++)
        {
            var here = bot.Player().Position;
            var started = DateTime.UtcNow;
            if (bot.Reader.ReadMonsters().Where(m => m.IsEnemy && Ancients.Contains(m.Class) && m.LifePercent > 0)
                    .MinBy(m => here.DistanceTo(m.Position)) is { } ancient)
                Boss.Fight(bot, m => m.Id == ancient.Id, ancient.Class.ToString());
            if (DateTime.UtcNow - started > TimeSpan.FromSeconds(3))
                idleSince = DateTime.UtcNow;
            else
            {
                bot.CloseDialog();
                Clock.Sleep(TimeSpan.FromMilliseconds(500), "RiteOfPassageQuest.Run");
            }
        }

        Clock.Sleep(TimeSpan.FromMilliseconds(2000), "RiteOfPassageQuest.Run");
        bot.Proof(IsDone(bot) ? "the Ancients beaten" : "the Ancients not beaten");
        Bot.Log(IsDone(bot) ? $"{Id}: the goal is met." : $"{Id}: the quest log has not moved on.");
    }
}

/// <summary>
/// Eve of Destruction: the Throne of Destruction cleared of Baal's five waves of minions, then Baal followed through his
/// portal into the Worldstone Chamber and killed.
/// </summary>
internal sealed class EveOfDestructionQuest : IQuest
{
    private static DateTime _wavesBegunAt = DateTime.MinValue;

    public QuestId Id => QuestId.Act5EveOfDestruction;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => Act3.GoalMet(bot, Id);

    public void Run(Bot bot)
    {
        if (bot.Player().Area != AreaId.WorldstoneChamber)
        {
            Bot.Log("Eve of Destruction: to Baal's throne.");
            bot.TravelTo(AreaId.ThroneOfDestruction);
            // (The portal object is there from the start, before the waves: open once Baal has left his throne, seen
            // from close by. Taken for open at once, she went for the portal with the first wave not yet out.)
            Point? throneSeen = null;
            bool PortalOpen()
            {
                if (!bot.Reader.ReadObjects().Any(o => o.Class == ObjectId.BaalsPortal))
                    return false;
                var baal = bot.Reader.ReadMonsters().FirstOrDefault(m => m.Class == MonsterId.BaalThrone);
                if (baal is not null)
                {
                    throneSeen = baal.Position;
                    return false;
                }

                // (Or, never seen, where the map puts the throne, from within 20: there he is always in sight. After a
                // restart with his waves beaten she cleared the empty room beside it, the portal taken for shut.)
                return throneSeen is { } seen && bot.Player().Position.DistanceTo(seen) <= 30
                       || bot.PresetMonster(MonsterId.BaalThrone) is { } preset && bot.Player().Position.DistanceTo(preset) <= 20;
            }

            // (Baal on his throne is out of sight from the level's entrance: where the map places him, else there was
            // only standing at the entrance, fighting nothing.)
            Point? throne = bot.Reader.ReadMonsters().FirstOrDefault(m => m.Class == MonsterId.BaalThrone)?.Position
                ?? bot.PresetMonster(MonsterId.BaalThrone);
            Bot.Log($"Eve of Destruction: Baal's throne at {throne?.ToString() ?? "no known spot"}.");
            if (throne is null)
                bot.ExploreLevel(until: () => bot.Reader.ReadMonsters().Any(m => m.Class == MonsterId.BaalThrone));
            // The waves come out before the throne: fought there until Baal has gone through his portal.
            var until = DateTime.UtcNow.AddMinutes(12);
            var lastFight = DateTime.UtcNow;
            var lastInputs = Bot.InputCount;
            // (Kept over a trip to town and back, within a quarter of an hour: the same game's waves.)
            var wavesBegun = DateTime.UtcNow - _wavesBegunAt < TimeSpan.FromMinutes(15);
            while (!PortalOpen() && DateTime.UtcNow < until)
            {
                throne ??= bot.Reader.ReadMonsters().FirstOrDefault(m => m.Class == MonsterId.BaalThrone)?.Position;
                // Waited for off to the side of the throne (26 east, 15 south of it), out of where the waves come out:
                // 11 in front of it, the fourth wave came out on top of her and killed her.
                // (The spot itself is off the platform's edge: walked to forever. The nearest open ground to it, and
                // near it is near enough.)
                var grid = bot.GridHere();
                if (throne is { } at && grid.NearestWalkable(new Point(at.X + 26, at.Y + 15), 10) is { } aside
                    && bot.Player().Position.DistanceTo(aside) > 12)
                    // (Within 10: closer, at the platform's edge, the last steps went nowhere, 5 to 7 s at a time.)
                    bot.WalkTo(grid, aside, arriveWithin: 10, fight: true, until: PortalOpen);
                // A wave's leader (Baal Subject 1 to 5, super uniques) seen: the waves have begun.
                // (Their bodies too: Baal Subject 4 was fought and killed on the walk back from town, never seen alive here.)
                if (bot.Reader.ReadMonsters().Any(m => m.Type == MonsterType.SuperUnique && bot.Player().Position.DistanceTo(m.Position) <= 60))
                {
                    wavesBegun = true;
                    _wavesBegunAt = DateTime.UtcNow;
                }
                bot.FightNearby(40, m => m.Class != MonsterId.BaalThrone);
                // The waves over (none about, Baal not in sight): up to his throne, where his portal is seen to be open. (It
                // is taken for open only from within 30 of it: after the fifth wave she stood 40 off, waiting in silence.)
                var spot = throne ?? throneSeen;
                if (wavesBegun && spot is { } seat && bot.Player().Position.DistanceTo(seat) > 25
                    && !bot.Enemies(bot.Player().Position, 80).Any(m => m.Class != MonsterId.BaalThrone)
                    && !bot.Reader.ReadMonsters().Any(m => m.Class == MonsterId.BaalThrone))
                {
                    Bot.Log($"Eve of Destruction: no monster about and Baal not in sight; up to his throne at {seat}.");
                    bot.WalkTo(bot.GridHere(), seat, arriveWithin: 15, fight: true, until: PortalOpen);
                    throneSeen ??= seat;
                }
                if (!bot.Enemies(bot.Player().Position, 30).Any())
                {
                    // (Before the waves only: between them the loot lies before the throne, where the next comes
                    // out; she went for it after Baal Subject 4 and wave 5's minions killed her there in a second.)
                    if (!wavesBegun)
                        bot.PickUpNearby(25);
                    // Quiet for a while: the waves wait for the throne room's own monsters to die, some out of reach
                    // of the spot beside it (she stood there 80 s with no wave): the room before the throne cleared.
                    // (Only before the first wave: between waves, before the throne is where the next one comes out.)
                    if (!wavesBegun && DateTime.UtcNow - lastFight > TimeSpan.FromSeconds(8) && throne is { } room)
                    {
                        Bot.Log("Eve of Destruction: no wave yet; clearing the throne room.");
                        bot.WalkTo(bot.GridHere(), new Point(room.X, room.Y + 18), arriveWithin: 6, fight: true, until: PortalOpen);
                        bot.FightNearby(45, m => m.Class != MonsterId.BaalThrone);
                        lastFight = DateTime.UtcNow;
                    }
                    // Begun, and quiet for 20 s: the wave's stragglers are elsewhere (wave 5's minions followed her to
                    // her portal by the entrance and stayed there, and she waited beside the throne with the wave never
                    // over): the nearest of them sought out.
                    else if (wavesBegun && DateTime.UtcNow - lastFight > TimeSpan.FromSeconds(20)
                             && bot.Enemies(bot.Player().Position, 200).Where(m => m.Class != MonsterId.BaalThrone)
                                 .MinBy(m => bot.Player().Position.DistanceTo(m.Position)) is { } straggler)
                    {
                        Bot.Log($"Eve of Destruction: no wave for 20 s; after a straggler, {straggler.Class} at {straggler.Position}.");
                        bot.WalkTo(bot.GridHere(), straggler.Position, arriveWithin: 15, fight: true, until: PortalOpen);
                        bot.FightNearby(30, m => m.Class != MonsterId.BaalThrone);
                        lastFight = DateTime.UtcNow;
                    }
                }
                // Monsters near: a fight going on only while she does something (any input). None for 8 s, they are
                // out of her reach from here (Baal Subject 1 and his Fallen behind a pillar, given up on: she stood 90 s
                // beside them, then died to them with no input at all; their life, which comes back, said a fight went on).
                else if (Bot.InputCount != lastInputs)
                {
                    lastInputs = Bot.InputCount;
                    lastFight = DateTime.UtcNow;
                }
                else if (DateTime.UtcNow - lastFight > TimeSpan.FromSeconds(8)
                         && bot.Enemies(bot.Player().Position, 30).Where(m => m.Class != MonsterId.BaalThrone)
                             .OrderBy(m => m.Type == MonsterType.SuperUnique ? 0 : 1)
                             .ThenBy(m => bot.Player().Position.DistanceTo(m.Position)).FirstOrDefault() is { } untouched)
                {
                    Bot.Log($"Eve of Destruction: no input for 8 s beside {untouched.Class} at {untouched.Position}; up to it.");
                    bot.WalkTo(bot.GridHere(), untouched.Position, arriveWithin: 6, fight: true, until: PortalOpen);
                    bot.FightNearby(20, m => m.Class != MonsterId.BaalThrone);
                    lastFight = DateTime.UtcNow;
                }

                Clock.Sleep(TimeSpan.FromMilliseconds(200), "EveOfDestructionQuest.Run");
            }

            if (!PortalOpen())
                throw new Stuck("Baal's portal did not open.");
            bot.Proof("the waves beaten");
            // The waves' loot, left lying until now.
            bot.PickUpNearby(40);
            if (!bot.UseObject(ObjectId.BaalsPortal, until: () => bot.Player().Area == AreaId.WorldstoneChamber))
                throw new Stuck("Could not take Baal's portal.");
            bot.WaitForArea(AreaId.WorldstoneChamber, seconds: 20);
        }

        bool BaalNear() => bot.Reader.ReadMonsters().Any(m => m.IsEnemy && m.Class == MonsterId.BaalCrab);
        bot.ExploreLevel(until: BaalNear);
        if (Boss.Fight(bot, m => m.IsEnemy && m.Class == MonsterId.BaalCrab, "Baal"))
        {
            Bot.Log("Baal killed.");
            bot.Proof("Baal killed");
        }

        Clock.Sleep(TimeSpan.FromMilliseconds(3000), "EveOfDestructionQuest.Run");
        Bot.Log(IsDone(bot) ? $"{Id}: the goal is met." : $"{Id}: the quest log has not moved on.");
    }
}

/// <summary>
/// Rescue on Mount Arreat: the fifteen barbarians caged in the Frigid Highlands freed. Each cage (the level places them)
/// is gone to, its guards fought, and it is opened; then Qual-Kehk is told. (Exploring the level killed the guards but
/// opened no cage.)
/// </summary>
internal sealed class RescueOnMountArreatQuest : IQuest
{
    public QuestId Id => QuestId.Act5RescueOnMountArreat;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => Act3.GoalMet(bot, Id);

    public MonsterId[] RewardGivers => [MonsterId.QualKehk];

    public void Run(Bot bot)
    {
        bot.TravelTo(AreaId.FrigidHighlands);
        var level = bot.Act[AreaId.FrigidHighlands];
        var cages = level.Presets.Where(p => p.Kind == D2Dotnet.Maps.PresetKind.Object && p.ClassId == (int)ObjectId.CagedWussie)
            .Select(p => level.ToWorld(p.Position)).ToList();
        Bot.Log($"Rescue on Mount Arreat: {cages.Count} cages in the Frigid Highlands.");
        var opened = 0;
        while (cages.Count > 0 && !IsDone(bot))
        {
            var here = bot.Player().Position;
            var cage = cages.MinBy(c => here.DistanceTo(c));
            cages.Remove(cage);
            Bot.Log($"Rescue on Mount Arreat: to the cage at {cage} ({cages.Count} left after it).");
            bot.GoTo(cage, arriveWithin: 8);
            // Its guards first: a cage opened among them is a fight with her back to the bars.
            bot.FightNearby(20);
            var near = bot.Reader.ReadObjects().Where(o => o.Class == ObjectId.CagedWussie && o.IsSelectable && o.Position.DistanceTo(cage) <= 12).ToList();
            foreach (var each in near)
            {
                bot.UseObject(ObjectId.CagedWussie, until: () => !bot.Reader.ReadObjects().Any(o => o.Id == each.Id && o.IsSelectable), only: each.Id);
                opened++;
            }
            bot.Proof($"cage {opened} opened");
        }

        Bot.Log($"Rescue on Mount Arreat: {opened} cages opened; to Qual-Kehk.");
        bot.TravelTo(bot.Town, fight: true);
        bot.TalkTo(MonsterId.QualKehk, speech: 5);
        bot.ProofQuestLog($"{Id} ({bot.Reader.ReadQuests().GetValueOrDefault(Id)})");
    }
}

/// <summary>
/// The end of a difficulty, after Baal: Tyrael talked to in the Worldstone Chamber and his red portal taken, the end
/// cinematic skipped (Esc), which leaves the game for the character selection.
/// </summary>
internal static class TheEnd
{
    /// <summary>True when the red portal took her out of the game to the character selection.</summary>
    public static bool Enter(Bot bot)
    {
        if (bot.Player().Area != AreaId.WorldstoneChamber)
        {
            Bot.Log("The end: not in the Worldstone Chamber, so no Tyrael and no red portal here.");
            return false;
        }

        if (bot.Reader.ReadMonsters().Any(m => m.Class == MonsterId.Tyrael3))
        {
            Bot.Log("The end: talking to Tyrael.");
            bot.Proof("Tyrael");
            if (!bot.TalkTo(MonsterId.Tyrael3, speech: 6))
                Bot.Log("The end: Tyrael's dialog did not open.");
        }
        else
        {
            Bot.Log("The end: no Tyrael in sight.");
        }

        if (bot.Reader.ReadObjects().FirstOrDefault(o => o.Class is ObjectId.LastLastPortal or ObjectId.LastPortal) is not { } portal)
        {
            Bot.Log($"The end: no red portal in sight (objects: {string.Join(", ", bot.Reader.ReadObjects().Select(o => o.Class).Distinct())}).");
            return false;
        }

        Bot.Log($"The end: into the red portal ({portal.Class}) at {portal.Position}.");
        bot.Proof("the red portal");
        try
        {
            bot.UseObject(portal.Class, until: () => !bot.Reader.IsInGame(), only: portal.Id);
        }
        catch (BotStopped)
        {
            // (Out of the game while the click was still being checked: what the portal does.)
        }

        // The end cinematic: Esc skips it (only out of the game: in it, Esc opens the menu). The portal leads to
        // Harrogath (measured: in town 4 s after the click), or to the character selection.
        var deadline = DateTime.UtcNow.AddMinutes(6);
        while (DateTime.UtcNow < deadline && !bot.Reader.IsInCharacterSelection()
               && !(bot.Reader.IsInGame() && bot.Reader.ReadMainPlayer() is { Area: AreaId.Harrogath }))
        {
            Clock.Sleep(TimeSpan.FromMilliseconds(3000), "TheEnd.Enter");
            if (!bot.Reader.IsInGame())
                bot.Input.PressKey(0x1B);
        }

        var selection = bot.Reader.IsInCharacterSelection();
        Bot.Log(selection ? "The end: at the character selection."
            : bot.Reader.IsInGame() ? $"The end: through the red portal, in {bot.Reader.ReadMainPlayer()?.Area}."
            : "The end: neither in a game nor at the character selection after 6 minutes.");
        return selection;
    }
}
