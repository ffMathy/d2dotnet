using D2Dotnet;
using D2Dotnet.Game;

/// <summary>
/// Hell's Forge: Mephisto's Soulstone from Cain, Hephasto the Armorer killed at the Hellforge in the River of Flame for
/// his Hellforge Hammer, the stone set on the forge and smashed with the hammer in hand (gems fall, picked up), then
/// Cain told.
/// </summary>
internal sealed class HellForgeQuest : IQuest
{
    public QuestId Id => QuestId.Act4HellForge;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => Act3.GoalMet(bot, Id);

    public MonsterId[] RewardGivers => [MonsterId.DeckardCain4];

    public void Run(Bot bot)
    {
        bot.QuestItems.UnionWith([ItemId.MephistosSoulstone, ItemId.HellforgeHammer]);
        if (!bot.HasItem(ItemId.MephistosSoulstone))
        {
            Bot.Log("Hell's Forge: Mephisto's Soulstone from Cain.");
            bot.TravelTo(bot.Town);
            bot.TalkTo(MonsterId.DeckardCain4, speech: 6);
            if (!bot.HasItem(ItemId.MephistosSoulstone))
                throw new Stuck("Cain gave no Mephisto's Soulstone.");
        }

        Bot.Log("Hell's Forge: to the Hellforge in the River of Flame.");
        bot.TravelTo(AreaId.RiverOfFlame);
        var forge = bot.PresetPosition(ObjectId.HellForge) ?? throw new Stuck("The River of Flame has no Hellforge.");
        bot.WalkTo(bot.GridHere(), forge, arriveWithin: 8, fight: true);

        // Hephasto guards the forge; his hammer falls with him.
        for (var round = 0; round < 4 && !bot.HasItem(ItemId.HellforgeHammer); round++)
        {
            Boss.Fight(bot, m => m.IsEnemy && m.Class == MonsterId.Hephasto, "Hephasto");
            bot.FightNearby(30);
            bot.PickUpNearby(30);
        }

        if (!bot.HasItem(ItemId.HellforgeHammer))
            throw new Stuck("No Hellforge Hammer after Hephasto.");
        bot.Proof("got the Hellforge Hammer");

        // The stone onto the forge (a click with it carried), then the forge struck with the hammer in hand.
        bot.WalkTo(bot.GridHere(), forge, arriveWithin: 6, fight: true);
        bot.FightNearby(20);
        if (bot.HasItem(ItemId.MephistosSoulstone))
            bot.UseObject(ObjectId.HellForge, until: () => !bot.HasItem(ItemId.MephistosSoulstone));
        Act3.WearInHand(bot, ItemId.HellforgeHammer);
        for (var strike = 0; strike < 4 && !IsDone(bot); strike++)
        {
            bot.UseObject(ObjectId.HellForge, until: () => IsDone(bot));
            Thread.Sleep(1500);
        }

        Act3.WearOldWeapon(bot, ItemId.HellforgeHammer);
        bot.Proof(IsDone(bot) ? "the soulstone smashed" : "the soulstone not smashed");
        bot.PickUpNearby(20);
        if (!IsDone(bot))
            throw new Stuck("The Hellforge did not take the strike.");
        Bot.Log("Hell's Forge: the soulstone is smashed.");
    }
}

/// <summary>
/// Terror's End: the five seals of the Chaos Sanctuary opened (the nearest next), the Grand Vizier of Chaos, Lord De
/// Seis and the Infector of Souls killed as they come, then Diablo at the star's centre.
/// </summary>
internal sealed class TerrorsEndQuest : IQuest
{
    private static readonly ObjectId[] Seals =
        [ObjectId.DiabloSeal1, ObjectId.DiabloSeal2, ObjectId.DiabloSeal3, ObjectId.DiabloSeal4, ObjectId.DiabloSeal5];

    public QuestId Id => QuestId.Act4TerrorsEnd;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => Act3.GoalMet(bot, Id);

    public void Run(Bot bot)
    {
        Bot.Log("Terror's End: to the Chaos Sanctuary.");
        bot.TravelTo(AreaId.ChaosSanctuary);
        var left = Seals.Select(s => (Seal: s, Spot: bot.PresetPosition(s))).Where(s => s.Spot is not null)
            .Select(s => (s.Seal, Spot: s.Spot!.Value)).ToList();
        if (left.Count == 0)
            throw new Stuck("The Chaos Sanctuary places no seals.");
        var star = bot.PresetPosition(ObjectId.DiabloStartPoint) ?? left[0].Spot;
        while (left.Count > 0)
        {
            var here = bot.Player().Position;
            var next = left.MinBy(s => Bot.Distance(here, s.Spot));
            left.Remove(next);
            Bot.Log($"Terror's End: to {next.Seal}.");
            bot.WalkTo(bot.GridHere(), next.Spot, arriveWithin: 6, fight: true);
            bot.FightNearby(30);
            bool Opened() => bot.Reader.ReadObjects().Where(o => o.Class == next.Seal).All(o => o.Mode != 0);
            if (!Opened())
                bot.UseObject(next.Seal, until: Opened);
            Bot.Log(Opened() ? $"{next.Seal} is open." : $"{next.Seal} did not open.");
            Thread.Sleep(1000);
            FightSealBosses(bot);
        }

        bot.Proof("the seals open");
        bool DiabloNear() => bot.Reader.ReadMonsters().Any(m => m.IsEnemy && m.Class == MonsterId.Diablo);
        bot.WalkTo(bot.GridHere(), star, arriveWithin: 10, fight: true, until: DiabloNear);
        var waitUntil = DateTime.UtcNow.AddSeconds(30);
        while (!DiabloNear() && DateTime.UtcNow < waitUntil)
        {
            bot.FightNearby(30);
            Thread.Sleep(500);
        }

        if (!DiabloNear())
            throw new Stuck("Diablo did not come (a seal boss still alive?).");
        if (Boss.Fight(bot, m => m.IsEnemy && m.Class == MonsterId.Diablo, "Diablo"))
        {
            Bot.Log("Diablo killed.");
            bot.Proof("Diablo killed");
        }

        Thread.Sleep(3000);
        bot.PickUpNearby(30);
        Bot.Log(IsDone(bot) ? "Terror's End: the goal is met." : "Terror's End: the quest log has not moved on.");
    }

    // The boss a seal calls (with its minions) fought until none is in sight.
    private static void FightSealBosses(Bot bot)
    {
        for (var round = 0; round < 6; round++)
        {
            var here = bot.Player().Position;
            if (bot.Reader.ReadMonsters().Where(m => m.IsEnemy && m.Type == MonsterType.SuperUnique && m.LifePercent > 0
                                                     && Bot.Distance(here, m.Position) <= 45)
                    .MinBy(m => Bot.Distance(here, m.Position)) is not { } boss)
                return;
            Boss.Fight(bot, m => m.Id == boss.Id, boss.Class.ToString());
            bot.FightNearby(30);
            bot.PickUpNearby(30);
        }
    }
}
