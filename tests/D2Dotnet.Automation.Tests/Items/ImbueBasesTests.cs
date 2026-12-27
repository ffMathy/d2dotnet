using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Tests.Quests;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Data;
using D2Dotnet.Game;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests.Items;

/// <summary>The plain item Charsi's imbue waits for: bought, picked up, kept and handed over while it waits (<see cref="ImbueBases"/>).</summary>
public sealed class ImbueBasesTests
{
    private static GameDatabase Data => GoldenGame.Install!.Data;

    [GoldenFact]
    public void A_shop_s_plain_piece_for_the_slot_worth_least_to_them_is_wanted_a_circlet_before_it()
    {
        var (bases, game, _) = World();
        Assert.Equal("xlg", bases.Best([Plain("cap", 2), Plain("lgl", 3), Plain("xlg", 1)])?.Info?.Code); // (their hands are bare)
        Assert.Equal("ci0", bases.Best([Plain("xlg", 1), Plain("ci0", 4)])?.Info?.Code);

        // One carried is enough, but for a circlet.
        Carry(game, Plain("xlg", 1));
        Assert.Null(bases.Best([Plain("xlg", 5)]));
        Assert.NotNull(bases.Best([Plain("ci0", 4)]));
        Assert.Equal(new UnitId(1), bases.ForCharsi()?.Id);
    }

    [GoldenFact]
    public void Never_a_magic_a_socketed_or_a_quest_one_nor_one_the_character_cannot_wear()
    {
        var (bases, _, _) = World();
        Assert.Null(bases.Best([Plain("xlg", 1) with { Quality = ItemQuality.Magic }]));
        Assert.Null(bases.Best([Plain("ci0", 1) with { Stats = new StatList([new Stat(StatId.NumSockets, 2)]) }]));
        Assert.Null(bases.Best([Plain("xhg", 1)])); // (War Gauntlets: strength 110)
    }

    [GoldenFact]
    public void A_belt_only_with_every_row_of_potions()
    {
        var (bases, game, _) = World();
        game.Inventory = new Inventory { Items = [.. game.Inventory.Items.Where(i => i.Info?.Code != "vbl")] };
        Assert.Null(bases.Best([Plain("mbl", 1)])); // (three)
        Assert.NotNull(bases.Best([Plain("zlb", 1)]));
    }

    [GoldenFact]
    public async Task The_bot_s_shops_know_of_it_and_the_one_carried_is_not_sold()
    {
        var (_, game, _) = World();
        var carried = Plain("xlg", 1);
        Carry(game, carried);
        var fake = new FakeGame { Player = game.Player!, Inventory = game.Inventory, Quests = { [QuestId.Act1ToolsOfTheTrade] = QuestStatus.RewardPending } };
        await using var host = TestHost.Over(fake, s => s.AddSingleton(Data)
            .AddSingleton(new DataFolder(Path.Combine(Path.GetTempPath(), "D2Dotnet-imbue", Guid.NewGuid().ToString("N")))));

        Assert.Same(host.GetRequiredService<IImbueBases>(), host.GetRequiredService<BaseHunter>().ImbueBases);
        Assert.Same(host.GetRequiredService<IImbueBases>(), host.GetRequiredService<QuestServices>().Acts.ImbueBases);
        Assert.Equal(carried.Id, host.GetRequiredService<IImbueBases>().ForCharsi()?.Id);
        Assert.NotNull(host.GetRequiredService<IWishList>().For(carried));
        Assert.False(host.GetRequiredService<WantedGuard>().MaySell(carried));
        // (The line of the rewards says so; without it, what is missing.)
        var rewards = new D2Dotnet.Automation.Quests.QuestRewards(host.GetRequiredService<QuestServices>());
        Assert.StartsWith("Rewards waiting: Charsi's imbue (with the ", rewards.Line());
        fake.Inventory = new Inventory();
        Assert.Equal("Rewards waiting: Charsi's imbue (needs a plain item without sockets).", rewards.Line());
    }

    // (A worn Demonhide Sash was counted on, and could not be handed over: run4125 00:17:55, 26 December 2026.)
    [GoldenFact]
    public void Worn_boots_go_to_Charsi_a_worn_belt_does_not()
    {
        var (bases, game, _) = World();
        Item Worn(string code) => Plain(code, 2000) with { Location = ItemLocation.Equipped };
        game.Inventory = new Inventory { Items = [Worn("vbl")] };
        Assert.Null(bases.ForCharsi());
        game.Inventory = new Inventory { Items = [Worn("lbt")] };
        Assert.NotNull(bases.ForCharsi());
    }

    [GoldenFact]
    public void A_runeword_s_slot_and_their_staff_are_left_alone()
    {
        var (bases, game, _) = World();
        Wear(game, "cap", runeword: true);
        Assert.Null(bases.Best([Plain("ci0", 1)]));

        var staff = Plain("sst", 9) with { Location = ItemLocation.Equipped };
        game.Inventory = new Inventory { Items = [.. game.Inventory.Items, staff] };
        Assert.Null(bases.ForCharsi());
    }

    [GoldenFact]
    public void A_circlet_on_the_ground_is_picked_up_while_the_imbue_waits_not_afterwards()
    {
        var (bases, game, gear) = World();
        gear.IsImbueBase = item => bases.Best([item]) is not null;
        var circlet = Plain("ci0", 1) with { Location = ItemLocation.Ground };
        Assert.True(gear.IsWorthPickingUp(circlet, game.Player!, game.Inventory.Items, 200_000));

        game.Quests[QuestId.Act1ToolsOfTheTrade] = QuestStatus.RewardGranted;
        Assert.False(gear.IsWorthPickingUp(circlet, game.Player!, game.Inventory.Items, 200_000));
        Carry(game, Plain("ci0", 1));
        Assert.Null(bases.ForCharsi());
    }

    // (Tal Rasha's belt, off for Anya, its potions in the way in the bag, was put down in Harrogath: run4118 22:43:50, 25 December 2026.)
    [GoldenFact]
    public void An_item_held_goes_back_to_its_empty_place_on_the_character_and_a_worn_belt_stays_on()
    {
        var (_, game, gear) = World();
        var belt = Plain("lbl", 1) with { Location = ItemLocation.Cursor, IsIdentified = true };
        Assert.Equal(GearSlot.Belt, InventoryKeeper.EmptyPlaceOf(belt, game.Player!, [belt], gear));
        var worn = Plain("lbl", 2) with { Location = ItemLocation.Equipped, IsIdentified = true };
        Assert.Null(InventoryKeeper.EmptyPlaceOf(belt, game.Player!, [belt, worn], gear));

        var bot = new FakeQuestBot(AreaId.Harrogath) { Database = Data, AnvilWorks = true };
        bot.SetQuest(QuestId.Act5BetrayalOfHarrogath, QuestStatus.RewardPending);
        bot.CarryItem(worn with { Quality = ItemQuality.Set });
        var rewards = new RewardsActivity(bot.Services(), gear, ActId.Act5);
        Assert.True(rewards.IsDone(new ActivityContext(new ActivityReporter())));
        // (One in the bag may be about to be sold: a Bardiche was given the one name of Hell; run4270 18:35:00, 27 December 2026.)
        bot.CarryItem(Plain("cap", 3) with { Quality = ItemQuality.Set, Location = ItemLocation.Inventory, IsIdentified = true });
        Assert.True(rewards.IsDone(new ActivityContext(new ActivityReporter())));
        bot.CarryItem(Plain("cap", 4) with { Quality = ItemQuality.Set, Location = ItemLocation.Equipped, IsIdentified = true });
        Assert.False(rewards.IsDone(new ActivityContext(new ActivityReporter())));
    }

    [GoldenFact]
    public async Task The_character_goes_to_Charsi_with_the_base_alone_and_not_without_one()
    {
        var bases = new OneBase();
        var bot = new FakeQuestBot(AreaId.PandemoniumFortress) { Database = Data, ImbueBases = bases, AnvilWorks = true };
        bot.SetQuest(QuestId.Act1ToolsOfTheTrade, QuestStatus.RewardPending);
        var gloves = Plain("xlg", 70);
        bot.CarryItem(Plain("xlb", 71));
        var rewards = new RewardsActivity(bot.Services(), GearEvaluator.FromProfiles(Data, CharacterProfileProvider.Default), ActId.Act1);
        var context = new ActivityContext(new ActivityReporter());
        Assert.True(rewards.IsDone(context));

        bot.CarryItem(gloves);
        bases.Base = gloves;
        Assert.False(rewards.IsDone(context));
        await rewards.RunAsync(context);

        Assert.Equal(["TravelTo RogueEncampment", "Anvil Act1ToolsOfTheTrade Charsi Charsi's imbue"], bot.Calls.Take(2));
        Assert.True(bot.AnvilFits!(gloves));
        Assert.False(bot.AnvilFits(Plain("xlb", 71)));
    }

    [GoldenFact]
    public void Nightmare_s_shops_can_have_one_the_character_can_wear()
    {
        // (No shop sells an exceptional one plain: the Light Gauntlets are the heaviest gloves for 55 strength.)
        var (bases, _, _) = World();
        var sold = TownNpcs.All.SelectMany(t => t.GearShops).Distinct().SelectMany(v => Data.ShopSupply.SoldBy(v, Difficulty.Nightmare)).DistinctBy(k => k.Id);
        Assert.Equal("tgl", bases.Best(sold.Select(k => Plain(k.Code, 1)))?.Info?.Code);
    }

    private sealed class OneBase : IImbueBases
    {
        public Item? Base { get; set; }

        public Item? ForCharsi() => Base;

        public Item? Best(IEnumerable<Item> items) => null;
    }

    // Boots, a belt and a cap on, their hands bare; the imbue waiting in Nightmare.
    private static (ImbueBases Bases, ItemsGame Game, GearEvaluator Gear) World()
    {
        var game = new ItemsGame
        {
            Player = new MainPlayer
            {
                Class = CharacterClass.Sorceress, IsMainPlayer = true, Name = "Ayla", Stats = new StatList([new Stat(StatId.Level, 59)]),
                BaseStats = new StatList([new Stat(StatId.Level, 59), new Stat(StatId.Strength, 55), new Stat(StatId.Dexterity, 50)]),
            },
        };
        game.Quests[QuestId.Act1ToolsOfTheTrade] = QuestStatus.RewardPending;
        var gear = GearEvaluator.FromProfiles(Data, CharacterProfileProvider.Default);
        gear.Difficulty = Difficulty.Nightmare;
        foreach (var code in (string[])["lbt", "vbl", "cap"])
            Wear(game, code);
        return (new ImbueBases(game.Reader, Data, gear, () => game.Player!), game, gear);
    }

    private static void Wear(ItemsGame game, string code, bool runeword = false)
    {
        var info = Data.FindItem(code)!;
        game.Inventory = new Inventory
        {
            Items = [.. game.Inventory.Items.Where(i => i.Info?.Code != code), Plain(code, 1000 + (uint)info.Id) with
            {
                Location = ItemLocation.Equipped, Quality = runeword ? ItemQuality.Normal : ItemQuality.Magic, IsRuneword = runeword,
                Stats = new StatList([new Stat(StatId.FireResist, 10), new Stat(StatId.NumSockets, runeword ? 2 : 0)]),
            }],
        };
    }

    private static void Carry(ItemsGame game, params Item[] carried) =>
        game.Inventory = new Inventory { Items = [.. game.Inventory.Items.Where(i => i.Id.Value >= 1000), .. carried] };

    private static Item Plain(string code, uint id)
    {
        var info = Data.FindItem(code)!;
        return new Item { Id = new UnitId(id), Class = info.Id, Info = info, Quality = ItemQuality.Normal, IsIdentified = true, Location = ItemLocation.Inventory };
    }
}
