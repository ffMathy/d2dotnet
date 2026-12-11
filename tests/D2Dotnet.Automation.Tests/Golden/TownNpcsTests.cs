using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Golden;

/// <summary>
/// Stage 9 of docs/architecture.md: the SampleBot's tables of town NPCs (<c>Bot.NpcTowns</c>, <c>Bot.Healers</c>,
/// <c>TownChores.Cains</c> and its Cain, smith, seller, gear vendor and hireling switches, <c>RewardsQuest.Givers</c>,
/// <c>Shop</c>'s potion, scroll and key sellers) merge into the library's <see cref="TownNpcs"/>. Each old table is kept
/// here verbatim, and the merged table (and the SampleBot's forwarders, which read it) must equal it on every key: every
/// area, every monster, every quest.
/// </summary>
public sealed class TownNpcsTests
{
    // ---- The old tables, verbatim ----

    // Bot.NpcTowns: the town each town NPC stands in (not Cain or Tyrael, who stand in several).
    private static readonly Dictionary<MonsterId, AreaId> OldNpcTowns = new[]
    {
        (AreaId.RogueEncampment, new[] { MonsterId.Akara, MonsterId.Kashya, MonsterId.Charsi, MonsterId.Gheed, MonsterId.Warriv }),
        (AreaId.LutGholein, [MonsterId.Fara, MonsterId.Drognan, MonsterId.Elzix, MonsterId.Lysander, MonsterId.Greiz, MonsterId.Jerhyn, MonsterId.Atma, MonsterId.Meshif, MonsterId.Warriv2]),
        (AreaId.KurastDocks, [MonsterId.Hratli, MonsterId.Ormus, MonsterId.Asheara, MonsterId.Alkor, MonsterId.Meshif2, MonsterId.Natalya]),
        (AreaId.PandemoniumFortress, [MonsterId.Jamella, MonsterId.Halbu]),
        (AreaId.Harrogath, [MonsterId.Larzuk, MonsterId.Malah, MonsterId.Drehya, MonsterId.QualKehk]),
    }.SelectMany(t => t.Item2.Select(n => (Npc: n, Town: t.Item1))).ToDictionary(t => t.Npc, t => t.Town);

    // Bot.Healers: the healer of each act's town.
    private static readonly Dictionary<AreaId, MonsterId> OldHealers = new()
    {
        [AreaId.RogueEncampment] = MonsterId.Akara,
        [AreaId.LutGholein] = MonsterId.Fara,
        [AreaId.KurastDocks] = MonsterId.Ormus,
        [AreaId.PandemoniumFortress] = MonsterId.Jamella,
        [AreaId.Harrogath] = MonsterId.Malah,
    };

    // TownChores.Cains.
    private static readonly HashSet<MonsterId> OldCains =
        [MonsterId.DeckardCain, MonsterId.DeckardCain2, MonsterId.DeckardCain3, MonsterId.DeckardCain4, MonsterId.DeckardCain5, MonsterId.DeckardCain6];

    // TownChores.CainOf, with the quest's state as a parameter.
    private static MonsterId? OldCainOf(AreaId town, bool cainFreed) => town switch
    {
        AreaId.RogueEncampment when cainFreed => MonsterId.DeckardCain5,
        AreaId.LutGholein => MonsterId.DeckardCain2,
        AreaId.KurastDocks => MonsterId.DeckardCain3,
        AreaId.PandemoniumFortress => MonsterId.DeckardCain4,
        AreaId.Harrogath => MonsterId.DeckardCain6,
        _ => null,
    };

    // TownChores.Smith and the repair's own switch (the same).
    private static MonsterId OldSmith(AreaId town) => town switch
    {
        AreaId.RogueEncampment => MonsterId.Charsi,
        AreaId.LutGholein => MonsterId.Fara,
        AreaId.KurastDocks => MonsterId.Hratli,
        AreaId.PandemoniumFortress => MonsterId.Halbu,
        _ => MonsterId.Larzuk,
    };

    // TownChores.SellItems's vendor.
    private static MonsterId OldBuyer(AreaId town) => town switch
    {
        AreaId.RogueEncampment => MonsterId.Charsi,
        AreaId.LutGholein => MonsterId.Fara,
        AreaId.KurastDocks => MonsterId.Ormus,
        AreaId.PandemoniumFortress => MonsterId.Jamella,
        _ => MonsterId.Larzuk,
    };

    // Shop.PotionVendor.
    private static MonsterId OldPotionVendor(AreaId town) => town switch
    {
        AreaId.LutGholein => MonsterId.Lysander,
        AreaId.KurastDocks => MonsterId.Ormus,
        AreaId.PandemoniumFortress => MonsterId.Jamella,
        AreaId.Harrogath => MonsterId.Malah,
        _ => MonsterId.Akara,
    };

    // Shop.ScrollVendor and Shop.KeyVendor.
    private static MonsterId OldScrollVendor(AreaId town) => town == AreaId.LutGholein ? MonsterId.Drognan : OldPotionVendor(town);
    private static MonsterId OldKeyVendor(AreaId town) => town == AreaId.KurastDocks ? MonsterId.Hratli : OldPotionVendor(town);

    // TownChores.GearVendors.
    private static IEnumerable<MonsterId> OldGearVendors(AreaId town) => town switch
    {
        AreaId.LutGholein => [MonsterId.Fara, MonsterId.Drognan, MonsterId.Elzix],
        AreaId.KurastDocks => [MonsterId.Hratli, MonsterId.Ormus, MonsterId.Asheara],
        _ => new[] { OldSmith(town), OldPotionVendor(town) }.Distinct(),
    };

    // TownChores.Hireling.
    private static MonsterId? OldHireling(AreaId town) => town switch
    {
        AreaId.RogueEncampment => MonsterId.Kashya,
        AreaId.LutGholein => MonsterId.Greiz,
        AreaId.KurastDocks => MonsterId.Asheara,
        AreaId.Harrogath => MonsterId.QualKehk,
        _ => null,
    };

    // RewardsQuest.Givers: who gives each quest's reward.
    private static readonly Dictionary<QuestId, MonsterId> OldGivers = new()
    {
        [QuestId.Act1DenOfEvil] = MonsterId.Akara, [QuestId.Act1SistersBurialGrounds] = MonsterId.Kashya,
        [QuestId.Act1ToolsOfTheTrade] = MonsterId.Charsi, [QuestId.Act1TheSearchForCain] = MonsterId.Akara,
        [QuestId.Act1TheForgottenTower] = MonsterId.Akara, [QuestId.Act1SistersToTheSlaughter] = MonsterId.Warriv,
        [QuestId.Act2RadamentsLair] = MonsterId.Atma, [QuestId.Act2TheHoradricStaff] = MonsterId.DeckardCain2,
        [QuestId.Act2TaintedSun] = MonsterId.Drognan, [QuestId.Act2ArcaneSanctuary] = MonsterId.Drognan,
        [QuestId.Act2TheSummoner] = MonsterId.Drognan, [QuestId.Act2TheSevenTombs] = MonsterId.Jerhyn,
        [QuestId.Act3LamEsensTome] = MonsterId.Alkor, [QuestId.Act3KhalimsWill] = MonsterId.DeckardCain3,
        [QuestId.Act3BladeOfTheOldReligion] = MonsterId.Ormus, [QuestId.Act3TheGoldenBird] = MonsterId.Alkor,
        [QuestId.Act3TheBlackenedTemple] = MonsterId.DeckardCain3, [QuestId.Act3TheGuardian] = MonsterId.DeckardCain3,
        [QuestId.Act4TheFallenAngel] = MonsterId.Tyrael2, [QuestId.Act4HellForge] = MonsterId.DeckardCain4,
        [QuestId.Act5SiegeOnHarrogath] = MonsterId.Larzuk, [QuestId.Act5RescueOnMountArreat] = MonsterId.QualKehk,
        [QuestId.Act5PrisonOfIce] = MonsterId.Malah, [QuestId.Act5BetrayalOfHarrogath] = MonsterId.Drehya,
    };

    private static readonly AreaId[] AllAreas = Enum.GetValues<AreaId>();

    // ---- The merged table against each old one ----

    [Fact]
    public void The_towns_are_the_areas_that_are_towns()
    {
        Assert.Equal(AllAreas.Where(a => a.IsTown()).Order(), TownNpcs.All.Select(t => t.Town).Order());
        foreach (var area in AllAreas)
            Assert.Equal(area.IsTown(), TownNpcs.Of(area) is not null);
    }

    [Fact]
    public void NpcTown_equals_Bot_NpcTowns()
    {
        foreach (var npc in Enum.GetValues<MonsterId>())
            Assert.True(OldNpcTowns.TryGetValue(npc, out var old) ? TownNpcs.NpcTown(npc) == old : TownNpcs.NpcTown(npc) is null, $"{npc}");
        // The bot's own table, a forwarder now.
        Assert.Equal(OldNpcTowns.OrderBy(p => p.Key), TestBot.Field<Dictionary<MonsterId, AreaId>>(typeof(Bot), "NpcTowns").OrderBy(p => p.Key));
    }

    [Fact]
    public void The_healers_equal_Bot_Healers()
    {
        foreach (var area in AllAreas)
            Assert.Equal(OldHealers.TryGetValue(area, out var old) ? old : null, TownNpcs.Of(area)?.Healer);
        Assert.Equal(OldHealers.OrderBy(p => p.Key), Bot.Healers.OrderBy(p => p.Key));
    }

    [Fact]
    public void The_Cains_equal_TownChores_Cains_and_CainOf()
    {
        Assert.Equal(OldCains.Order(), TownNpcs.DeckardCains.Order());
        // (Stage 38: the Cains moved with Identify to the library's Town.IdentifyService; TownChores.CainIn forwards to it.)
        Assert.Equal(OldCains.Order(), TestBot.Field<HashSet<MonsterId>>(typeof(D2Dotnet.Automation.Town.IdentifyService), "Cains").Order());
        foreach (var area in AllAreas)
            foreach (var freed in new[] { false, true })
            {
                Assert.Equal(OldCainOf(area, freed), TestBot.Call<MonsterId?>(typeof(TownChores), "CainIn", area, freed));
                Assert.Equal(OldCainOf(area, freed), D2Dotnet.Automation.Town.IdentifyService.CainIn(area, freed));
            }
    }

    [Fact]
    public void The_vendors_equal_the_old_switches_in_every_area()
    {
        foreach (var area in AllAreas)
        {
            Assert.Equal(OldSmith(area), TestBot.Call<MonsterId>(typeof(TownChores), "SmithIn", area));
            Assert.Equal(OldBuyer(area), TestBot.Call<MonsterId>(typeof(TownChores), "BuyerIn", area));
            // (Stage 39: the gear vendors moved with the base hunt to the library's BaseHunter, the hireling with the
            // mercenary to its MercenaryService; TownChores holds neither any more.)
            Assert.Equal(OldGearVendors(area), D2Dotnet.Automation.Items.BaseHunter.GearVendorsIn(area));
            Assert.Equal(OldHireling(area), TestBot.Call<MonsterId?>(typeof(D2Dotnet.Automation.Town.MercenaryService), "Hireling", area));
            Assert.Equal(OldPotionVendor(area), Shop.PotionVendor(area));
            Assert.Equal(OldScrollVendor(area), Shop.ScrollVendor(area));
            Assert.Equal(OldKeyVendor(area), Shop.KeyVendor(area));
            if (TownNpcs.Of(area) is not { } npcs)
                continue;
            // In a town, the merged table's own fields, with no default.
            Assert.Equal(OldSmith(area), npcs.Smith);
            Assert.Equal(OldBuyer(area), npcs.Buyer);
            Assert.Equal(OldGearVendors(area), npcs.GearShops);
            Assert.Equal(OldHireling(area), npcs.Hireling);
            Assert.Equal(OldPotionVendor(area), npcs.Potions);
            Assert.Equal(OldScrollVendor(area), npcs.Scrolls);
            Assert.Equal(OldKeyVendor(area), npcs.Keys);
            Assert.Equal(OldCainOf(area, cainFreed: true), npcs.Cain);
            // Every one of them stands in this town (Cain aside), by NpcTown too.
            foreach (var npc in new[] { npcs.Healer, npcs.Smith, npcs.Buyer, npcs.Potions, npcs.Scrolls, npcs.Keys, npcs.Gambler }
                         .Concat(npcs.GearShops).Concat(npcs.Hireling is { } h ? [h] : []))
                Assert.Equal(area, TownNpcs.NpcTown(npc));
        }
    }

    [Fact]
    public void RewardGivers_equals_RewardsQuest_Givers_in_order()
    {
        Assert.Equal(OldGivers.ToList(), TownNpcs.RewardGivers.ToList());
        Assert.Equal(OldGivers.ToList(), TestBot.Field<Dictionary<QuestId, MonsterId>>(typeof(RewardsQuest), "Givers").ToList());
        foreach (var town in TownNpcs.All)
            Assert.Equal(OldGivers.Keys.Where(q => q.Act() == town.Act), TownNpcs.RewardsGivenIn(town.Town));
    }
}
