using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Farming;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Learned;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.Town;
using D2Dotnet.Data;
using D2Dotnet.Extensions.DependencyInjection;
using D2Dotnet.Game;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests.Items;

/// <summary>
/// The sockets of a runeword's base: the most it can have by its item level, Larzuk's reward kept for the best one, the
/// cube's recipe at fair odds with the runes of the better runeword left, and the shops asked only for what they sell.
/// </summary>
public sealed class SocketRoutesTests
{
    private static GameDatabase Data => GoldenGame.Install!.Data;

    private static readonly ItemId[] Spirit = [ItemId.TalRune, ItemId.ThulRune, ItemId.OrtRune, ItemId.AmnRune];
    private static readonly ItemId[] Insight = [ItemId.RalRune, ItemId.TirRune, ItemId.TalRune, ItemId.SolRune];

    // ---- What a base can have ----

    [GoldenTheory]
    [InlineData("bsd", 3, 4, 4)] // Broad Sword
    [InlineData("crs", 3, 4, 6)] // Crystal Sword
    [InlineData("vou", 3, 4, 4)] // Voulge
    [InlineData("pax", 3, 4, 5)] // Poleaxe
    [InlineData("hal", 3, 4, 6)] // Halberd
    public void The_most_sockets_are_the_least_of_the_base_s_and_its_type_s_by_item_level(string code, int low, int middle, int high)
    {
        var kind = Data.FindItem(code)!;
        Assert.Equal((low, middle, middle, high), (Data.SocketRules.Cap(kind, 25), Data.SocketRules.Cap(kind, 26), Data.SocketRules.Cap(kind, 40), Data.SocketRules.Cap(kind, 41)));
    }

    [GoldenFact]
    public void The_least_item_level_is_the_difficulty_s_easiest_area_s()
    {
        Assert.Equal(1, Data.SocketRules.LeastItemLevel(Difficulty.Normal));
        Assert.Equal(36, Data.SocketRules.LeastItemLevel(Difficulty.Nightmare));
        Assert.Equal(67, Data.SocketRules.LeastItemLevel(Difficulty.Hell));
        Assert.Equal([4], Data.SocketRules.Caps(Data.FindItem("bsd")!, 36));
        Assert.Equal([4, 6], Data.SocketRules.Caps(Data.FindItem("crs")!, 36));
    }

    [Theory]
    [InlineData(4, 4, 3)]
    [InlineData(4, 3, 1)]
    [InlineData(6, 4, 1)]
    [InlineData(3, 3, 4)]
    [InlineData(2, 2, 5)]
    [InlineData(3, 4, 0)]
    public void The_cube_rolls_one_to_six_and_what_is_above_the_most_is_the_most(int cap, int sockets, int sixths) =>
        Assert.Equal(sixths / 6.0, SocketRules.CubeChance(cap, sockets), 6);

    [GoldenFact]
    public void The_recipes_are_the_game_s()
    {
        var table = Data.GetRequiredTable("cubemain");
        foreach (var recipe in SocketRules.Recipes)
        {
            var inputs = new[] { $"{recipe.Type},nor,nos" }.Concat(recipe.Inputs.Select(i => Data.Items.Find(i)!.Code)).Order(StringComparer.Ordinal).ToList();
            Assert.Contains(table.Rows, r => r["enabled"] == "1" && r["output"].Trim('"') == "useitem"
                && Enumerable.Range(1, 4).Select(n => r[$"input {n}"].Trim('"')).Order(StringComparer.Ordinal).SequenceEqual(inputs));
        }
    }

    // ---- Larzuk ----

    [GoldenFact]
    public void Larzuk_gets_the_Broad_Sword_for_Spirit_and_never_a_rare_helmet()
    {
        var (planner, game) = Planner(Spirit);
        game.Quests[QuestId.Act5SiegeOnHarrogath] = QuestStatus.RewardPending;
        var mask = Plain("msk", 40) with { Quality = ItemQuality.Rare };
        Carry(game, mask);
        Assert.Null(planner.ForLarzuk()); // (the reward keeps)
        // A Crystal Sword may get six: not for them, its item level unknown.
        Carry(game, mask, Plain("crs", 41));
        Assert.Null(planner.ForLarzuk());
        Carry(game, mask, Plain("crs", 41), Plain("bsd", 42));
        Assert.Equal(new UnitId(42), planner.ForLarzuk()?.Id);
        Assert.True(planner.IsWorthyBase(Plain("bsd", 43))); // (kept, picked up and bought)
        // One put away is taken out for it, a carried one before it.
        Carry(game, mask, Plain("bsd", 44) with { Location = ItemLocation.Stash });
        Assert.Equal(new UnitId(44), planner.ForLarzuk()?.Id);
        Carry(game, mask, Plain("bsd", 44) with { Location = ItemLocation.Stash }, Plain("bsd", 42));
        Assert.Equal(new UnitId(42), planner.ForLarzuk()?.Id);

        // Not once the reward is given.
        var (after, done) = Planner(Spirit);
        done.Quests[QuestId.Act5SiegeOnHarrogath] = QuestStatus.RewardGranted;
        Carry(done, Plain("bsd", 42));
        Assert.Null(after.ForLarzuk());
        Assert.False(after.IsWorthyBase(Plain("bsd", 43)));
    }

    [GoldenFact]
    public void Larzuk_s_sockets_wait_for_the_best_base_rather_than_go_to_a_lesser_one()
    {
        // (A Short Staff gets two: a Leaf, worth less than the Spirit a shop's Broad Sword would make.)
        var (planner, game) = Planner([.. Spirit, ItemId.TirRune, ItemId.RalRune]);
        game.Quests[QuestId.Act5SiegeOnHarrogath] = QuestStatus.RewardPending;
        Carry(game, Plain("sst", 41));
        Assert.Null(planner.ForLarzuk());
    }

    // (Hell's almost went into a Hyperion Spear for a Hustle worth 18 more than what the mercenary held: run4403 04:50:20, 29 December 2026.)
    [GoldenFact]
    public void Larzuk_s_sockets_wait_rather_than_go_for_a_small_gain()
    {
        (ItemId[] Runes, string Code)[] pairs =
        [
            (Spirit, "bsd"), ([ItemId.NefRune, ItemId.TirRune], "msk"), ([ItemId.NefRune, ItemId.TirRune], "bhm"), ([ItemId.TirRune, ItemId.RalRune], "sst"), ([ItemId.TalRune, ItemId.EthRune], "stu"),
            ([ItemId.OrtRune, ItemId.SolRune], "msk"),
        ];
        List<double> given = [], kept = [];
        foreach (var (runes, code) in pairs)
        {
            var (planner, game) = Planner(runes);
            game.Quests[QuestId.Act5SiegeOnHarrogath] = QuestStatus.RewardPending;
            Carry(game, Plain(code, 41));
            // What the same runeword is worth in the base once it has its sockets.
            var socketed = RunewordPlanner.Planned(Data.FindItem(code)!, runes.Length) with { Id = new UnitId(42), IsSocketed = true, Location = ItemLocation.Inventory };
            if (planner.BestFor(socketed) is not { } worth)
                continue;
            (planner.ForLarzuk() is null ? kept : given).Add(worth.Gain);
        }

        Assert.NotEmpty(given);
        Assert.All(given, g => Assert.True(g >= RunewordPlanner.WorthATrip, $"given for {g:0}; kept {string.Join(", ", kept)}"));
        Assert.Contains(kept, k => k < RunewordPlanner.WorthATrip);
    }

    [GoldenFact]
    public async Task Larzuk_s_sockets_left_in_Normal_are_for_a_plain_base_found_in_Nightmare()
    {
        foreach (var (runes, code) in new[] { (Spirit, "bsd"), (Insight, "vou") })
        {
            var game = new FakeGame { Player = Character() with { Name = "Someone" }, Inventory = new Inventory { Items = [.. Owned(runes), Plain(code, 42)] } };
            game.Save = Saves.Of("Someone").Waiting(Difficulty.Normal, QuestId.Act5SiegeOnHarrogath);
            game.Monsters.Add(Guard);
            await using var provider = Host(game, _ => { });
            provider.GetRequiredService<GearEvaluator>().Difficulty = Difficulty.Nightmare;
            var planner = provider.GetRequiredService<RunewordPlanner>();
            Assert.True(planner.IsWorthyBase(Plain(code, 43))); // (picked up and kept)
            Assert.Null(planner.ForLarzuk()); // (the reward does not wait here)
            Assert.Equal((new UnitId(42), Difficulty.Normal), (planner.ForLarzukBelow()?.Plan.Base.Id, planner.ForLarzukBelow()?.Where));

            // One put away for want of room too.
            game.Inventory = new Inventory { Items = [.. Owned(runes), Plain(code, 44) with { Location = ItemLocation.Stash }] };
            Assert.Equal(new UnitId(44), planner.ForLarzukBelow()?.Plan.Base.Id);

            // Not once it is given there.
            game.Save = Saves.Of("Someone");
            await using var after = Host(game, _ => { });
            after.GetRequiredService<GearEvaluator>().Difficulty = Difficulty.Nightmare;
            Assert.False(after.GetRequiredService<RunewordPlanner>().IsWorthyBase(Plain(code, 43)));
        }
    }

    [Fact]
    public void Larzuk_s_sockets_given_just_now_wait_no_more_though_the_save_still_says_so()
    {
        var game = new FakeGame { Player = Character() with { Name = "Someone" }, Save = Saves.Of("Someone").Waiting(Difficulty.Normal, QuestId.Act5SiegeOnHarrogath, QuestId.Act1ToolsOfTheTrade) };
        var rewards = new WaitingRewards(game.Reader);
        Assert.Contains(QuestId.Act5SiegeOnHarrogath, rewards.In(Difficulty.Normal));
        Assert.Equal(Difficulty.Normal, rewards.Below(QuestId.Act5SiegeOnHarrogath, Difficulty.Nightmare));
        rewards.Gone(QuestId.Act5SiegeOnHarrogath, Difficulty.Normal);
        Assert.Equal([QuestId.Act1ToolsOfTheTrade], rewards.In(Difficulty.Normal));
        Assert.Null(rewards.Below(QuestId.Act5SiegeOnHarrogath, Difficulty.Nightmare));
        // The save of another character, still there from the game before, says nothing of who plays.
        game.Player = game.Player! with { Name = "Another" };
        Assert.Empty(rewards.In(Difficulty.Normal));
    }

    // ---- The cube ----

    [GoldenFact]
    public void The_cube_is_for_a_base_that_gets_its_sockets_at_even_chances_with_its_own_runes_and_gem()
    {
        // (Two Amn: one for the recipe, one for the Spirit.)
        var (planner, game) = Planner([.. Spirit, ItemId.RalRune, ItemId.AmnRune], ItemId.PerfectAmethyst, ItemId.HoradricCube);
        var plan = planner.BestFor(Plain("bsd", 42));
        Assert.Equal(("Spirit", SocketRoute.Cube, 0.5), (plan?.Runeword.Name, plan?.Route, plan?.Chance));
        Assert.Null(planner.BestFor(Plain("crs", 42))); // (four of at most six: one in six)
        Assert.Null(planner.BestFor(Plain("bsd", 42) with { Quality = ItemQuality.Superior }));
        Assert.True(planner.KeepsGem(ItemId.ChippedAmethyst));
        Assert.True(planner.KeepsGem(ItemId.FlawlessAmethyst));
        Assert.False(planner.KeepsGem(ItemId.ChippedRuby));

        // One Amn only, or no perfect gem: no.
        Assert.Null(Planner([.. Spirit, ItemId.RalRune], ItemId.PerfectAmethyst, ItemId.HoradricCube).Planner.BestFor(Plain("bsd", 42)));
        Assert.Null(Planner([.. Spirit, ItemId.RalRune, ItemId.AmnRune], ItemId.FlawlessAmethyst, ItemId.HoradricCube).Planner.BestFor(Plain("bsd", 42)));
        Assert.False(Planner([.. Spirit, ItemId.RalRune]).Planner.KeepsGem(ItemId.ChippedAmethyst));
    }

    // (A Leather Armor bought in Normal for the mercenary's Smoke, 52 Ort Runes and no Thul: "No ThulRune in the inventory"; run4344 12:36:36, 28 December 2026.)
    [GoldenFact]
    public void The_rune_the_recipe_lacks_is_made_in_the_cube_of_three_lower_ones()
    {
        ItemId[] smoke = [ItemId.NefRune, ItemId.LumRune, ItemId.TalRune, ItemId.OrtRune, ItemId.OrtRune];
        var body = Data.SocketRules.RecipeFor(Data.Items.First(i => i.Id == ItemId.LeatherArmor))!;
        Assert.Null(Planner(smoke, ItemId.PerfectTopaz, ItemId.HoradricCube).Planner.StepsFor(body));
        var (planner, _) = Planner([.. smoke, ItemId.OrtRune], ItemId.PerfectTopaz, ItemId.HoradricCube);
        Assert.Equal([new CubeUpgrade(ItemId.OrtRune, null, ItemId.ThulRune)], planner.StepsFor(body));
        Assert.Null(planner.StepsFor(body, 2));
        Assert.Equal(("Smoke", SocketRoute.Cube), (planner.BestFor(Plain("lea", 43))?.Runeword.Name, planner.BestFor(Plain("lea", 43))?.Route));
    }

    // (Brakka's one Thul, of an Obedience, went into the cube for a lesser Lore, as the best runeword wanted needed none; run4149 06:31:16.)
    [GoldenFact]
    public void The_cube_takes_no_rune_of_a_better_runeword_that_is_not_the_best()
    {
        // Their Insight is the best and needs no Thul, their Spirit needs the one there is; a Lore is worth less than either.
        ItemId[] runes = [.. Insight, .. Spirit, ItemId.RalRune, ItemId.OrtRune, ItemId.SolRune];
        var one = Planner(runes, ItemId.PerfectSapphire, ItemId.HoradricCube);
        one.Game.Monsters = [Guard];
        var wanted = one.Planner.Wanted().Select(p => p.Runeword.Name).Distinct().ToList();
        Assert.Equal("Insight", wanted[0]);
        Assert.InRange(wanted.IndexOf("Spirit"), 1, wanted.IndexOf("Lore") - 1);
        Assert.Null(one.Planner.BestFor(Plain("skp", 42)));
        var two = Planner([.. runes, ItemId.ThulRune], ItemId.PerfectSapphire, ItemId.HoradricCube);
        two.Game.Monsters = [Guard];
        Assert.Equal(("Lore", SocketRoute.Cube), (two.Planner.BestFor(Plain("skp", 42))?.Runeword.Name, two.Planner.BestFor(Plain("skp", 42))?.Route));
    }

    [GoldenFact]
    public void The_cube_takes_no_rune_the_better_runeword_needs()
    {
        // Their Insight, worth more than their Spirit, needs the only Ral.
        ItemId[] runes = [.. Insight, ItemId.TalRune, ItemId.ThulRune, ItemId.OrtRune, ItemId.AmnRune, ItemId.AmnRune];
        Assert.Null(WithGuard(Planner(runes, ItemId.PerfectAmethyst, ItemId.HoradricCube)).BestFor(Plain("bsd", 42)));
        Assert.Equal(SocketRoute.Cube, WithGuard(Planner([.. runes, ItemId.RalRune], ItemId.PerfectAmethyst, ItemId.HoradricCube)).BestFor(Plain("bsd", 42))?.Route);

        static RunewordPlanner WithGuard((RunewordPlanner Planner, ItemsGame Game) made)
        {
            made.Game.Monsters = [Guard];
            return made.Planner;
        }
    }

    [Fact]
    public void The_kept_colour_is_combined_up_to_one_perfect_gem_and_no_other()
    {
        bool Purple(ItemId gem) => gem is >= ItemId.ChippedAmethyst and <= ItemId.PerfectAmethyst;
        var owned = new Dictionary<ItemId, int> { [ItemId.ChippedRuby] = 9, [ItemId.ChippedAmethyst] = 3, [ItemId.FlawlessAmethyst] = 3 };
        Assert.Equal(ItemId.PerfectAmethyst, CubeUpgrades.NextForSockets(owned, Purple)?.Output);
        owned[ItemId.FlawlessAmethyst] = 2;
        Assert.Equal(ItemId.FlawedAmethyst, CubeUpgrades.NextForSockets(owned, Purple)?.Output);
        owned[ItemId.PerfectAmethyst] = 1;
        Assert.Null(CubeUpgrades.NextForSockets(owned, Purple));
    }

    [Fact]
    public void Flawed_gems_become_standard_ones_while_those_for_rejuvenations_run_low()
    {
        bool Purple(ItemId gem) => gem is >= ItemId.ChippedAmethyst and <= ItemId.PerfectAmethyst;
        var owned = new Dictionary<ItemId, int> { [ItemId.FlawedAmethyst] = 40, [ItemId.FlawedTopaz] = 10, [ItemId.FlawedRuby] = 6, [ItemId.ChippedRuby] = 30, [ItemId.Diamond] = 7 };
        Assert.Equal(ItemId.Topaz, CubeUpgrades.NextForRejuvenations(owned, Purple)?.Output);
        owned[ItemId.FlawedTopaz] = 4;
        Assert.Equal(ItemId.Ruby, CubeUpgrades.NextForRejuvenations(owned, Purple)?.Output);
        owned[ItemId.Diamond] = 8;
        Assert.Null(CubeUpgrades.NextForRejuvenations(owned, Purple));
    }

    [GoldenFact]
    public async Task The_base_goes_into_the_cube_with_its_recipe_and_comes_back_with_sockets()
    {
        var game = new FakeGame { Player = Character() };
        var cube = new Cube(game);
        await using var provider = Host(game, s => s.AddSingleton<ITransmuter>(cube));
        var gear = provider.GetRequiredService<GearEvaluator>();
        gear.Difficulty = Difficulty.Nightmare;
        game.Inventory = new Inventory
        {
            Items = [.. Owned([.. Spirit, ItemId.RalRune, ItemId.AmnRune, ItemId.PerfectAmethyst, ItemId.HoradricCube]).Select(i => i with { Location = ItemLocation.Inventory }), Plain("bsd", 42)],
        };
        var plan = provider.GetRequiredService<RunewordPlanner>().BestFor(Plain("bsd", 42));
        Assert.True(await provider.GetRequiredService<RunewordCrafter>().SocketInCubeAsync(plan!));
        Assert.Equal([ItemId.BroadSword, ItemId.RalRune, ItemId.AmnRune, ItemId.PerfectAmethyst], cube.Took);
        Assert.Equal(SocketRoute.Socketed, provider.GetRequiredService<RunewordPlanner>().BestFor(game.Inventory.Items.Single(i => i.Class == ItemId.BroadSword))?.Route);
    }

    // ---- The shops ----

    [GoldenFact]
    public void In_Nightmare_two_vendors_have_a_Broad_Sword_nobody_a_Voulge()
    {
        IEnumerable<MonsterId> Sellers(string code, Difficulty difficulty) =>
            TownNpcs.All.SelectMany(t => t.GearShops).Distinct().Where(v => Data.ShopSupply.SoldBy(v, difficulty).Any(k => k.Code == code));
        Assert.Equal([MonsterId.Fara, MonsterId.Elzix], Sellers("bsd", Difficulty.Nightmare));
        Assert.True(Data.ShopSupply.AlwaysSells(MonsterId.Fara, Difficulty.Nightmare, ItemId.BroadSword));
        Assert.Empty(Sellers("vou", Difficulty.Nightmare));
        Assert.NotEmpty(Sellers("vou", Difficulty.Normal));
        Assert.Equal([MonsterId.Hratli, MonsterId.Halbu], Sellers("pax", Difficulty.Nightmare));
    }

    [GoldenFact]
    public async Task No_shop_is_asked_for_what_it_cannot_have_and_Larzuk_s_reward_sends_them_for_a_Broad_Sword()
    {
        var game = new FakeGame { Player = Character(), Inventory = new Inventory { Items = Owned(Spirit) } };
        await using var provider = Host(game, _ => { });
        provider.GetRequiredService<GearEvaluator>().Difficulty = Difficulty.Nightmare;
        var hunter = provider.GetRequiredService<BaseHunter>();
        MonsterId[] vendors = [MonsterId.Charsi, MonsterId.Fara, MonsterId.Elzix, MonsterId.Hratli, MonsterId.Halbu];

        // A four-socket sword in a shop is a chance: with the gold for its price, and only where swords of the kind are sold.
        Assert.Empty(hunter.Round(vendors, gold: 6_000).Asked);
        Assert.Contains(hunter.Round(vendors, gold: 12_000).Asked.Values.SelectMany(k => k), k => k == "Broad Sword for Spirit");
        var chance = hunter.Round(vendors, gold: 100_000);
        Assert.Contains(chance.All, p => p.Runeword.Name == "Spirit");
        Assert.All(chance.Asked.Keys, v => Assert.Contains(Data.ShopSupply.SoldBy(v, Difficulty.Nightmare), k => k.MaxSockets >= 4));

        // (None is asked for a kind that even plain costs more than its runeword is worth: Fara was gone to for a Splint Mail of
        // 15,489 gold with 1,197 to spend on it, run3867 18:50, 22 December 2026.)
        Assert.All(chance.Asked.Values.SelectMany(k => k), k =>
        {
            var (kind, runeword) = (k[..k.IndexOf(" for ", StringComparison.Ordinal)], k[(k.IndexOf(" for ", StringComparison.Ordinal) + 5)..]);
            var gain = chance.All.Where(p => p.Runeword.Name == runeword).Max(p => p.Gain);
            Assert.Contains(vendors.SelectMany(v => Data.ShopSupply.SoldBy(v, Difficulty.Nightmare)), b => b.Name == kind && BasePrices.AtLeast(b) <= BasePrices.Worth(gain));
        });

        var waiting = new FakeGame { Player = Character(), Inventory = game.Inventory };
        waiting.Quests[QuestId.Act5SiegeOnHarrogath] = QuestStatus.RewardPending;
        await using var after = Host(waiting, _ => { });
        after.GetRequiredService<GearEvaluator>().Difficulty = Difficulty.Nightmare;
        var asked = after.GetRequiredService<BaseHunter>().Round(vendors, gold: 12_000).Asked;
        Assert.Contains(MonsterId.Fara, asked.Keys);
        Assert.Contains(asked[MonsterId.Fara], k => k == "plain Broad Sword for Spirit");
    }

    // (9,000 gold at 15:24, 66,000 at 15:41, the shops not looked over again: run4010, 24 December 2026.)
    [Theory]
    [InlineData(9_000, 66_000, true)]
    [InlineData(9_000, 12_000, false)]
    [InlineData(1_000, 9_000, false)]
    [InlineData(66_000, 90_000, false)]
    public void The_shops_are_looked_over_again_with_twice_as_much_to_spend(int then, int gold, bool again) =>
        Assert.Equal(again, BaseHunter.WorthAnotherLook(then, gold));

    [Fact]
    public void A_vendor_seen_with_twenty_of_a_kind_and_never_the_sockets_is_not_asked_again()
    {
        var record = new ShopSocketRecord();
        for (var n = 0; n < 2 * ShopSocketRecord.EnoughSeen; n++) // (each seen twice in its game: counted once)
            record.Saw(MonsterId.Fara, Difficulty.Nightmare, new Item { Id = new UnitId((uint)(n / 2)), Class = ItemId.BroadSword }, sockets: n / 2 == 3 ? 2 : 0);
        Assert.False(record.MayHave(MonsterId.Fara, Difficulty.Nightmare, ItemId.BroadSword, 4));
        Assert.True(record.MayHave(MonsterId.Fara, Difficulty.Nightmare, ItemId.BroadSword, 2));
        Assert.True(record.MayHave(MonsterId.Elzix, Difficulty.Nightmare, ItemId.BroadSword, 4));
    }

    // Nightmare's shops had nothing but magic gear for them at level 65 (217 of 217), and were gone round for a Broad Sword again and again.
    [Fact]
    public void A_vendor_whose_gear_is_all_magic_is_asked_for_no_base()
    {
        var record = new ShopSocketRecord();
        for (var n = 0u; n < ShopSocketRecord.EnoughMagic; n++)
        {
            Assert.True(record.SellsPlain(MonsterId.Fara, Difficulty.Nightmare));
            record.SawMagic(MonsterId.Fara, Difficulty.Nightmare, new Item { Id = new UnitId(n), Class = ItemId.BroadSword });
            record.SawMagic(MonsterId.Charsi, Difficulty.Nightmare, new Item { Id = new UnitId(1000 + n), Class = ItemId.BroadSword });
        }

        record.Saw(MonsterId.Charsi, Difficulty.Nightmare, new Item { Id = new UnitId(2000), Class = ItemId.BroadSword }, sockets: 0);
        Assert.False(record.SellsPlain(MonsterId.Fara, Difficulty.Nightmare));
        Assert.True(record.SellsPlain(MonsterId.Fara, Difficulty.Normal));
        Assert.True(record.SellsPlain(MonsterId.Charsi, Difficulty.Nightmare)); // (one plain piece among them)
    }

    // ---- The shops of the difficulty below ----

    [GoldenFact]
    public void In_Normal_a_sword_with_its_sockets_is_bought_first_then_plain_ones_for_Larzuk_and_the_cube()
    {
        var spirit = Data.Runewords.First(r => r.Name == "Spirit");
        var target = new BaseTripTarget(spirit, new Dictionary<ItemId, double> { [ItemId.BroadSword] = 300, [ItemId.LongSword] = 290 });
        Item Sword(string code, uint id, int sockets = 0, ItemQuality quality = ItemQuality.Normal) => Plain(code, id) with
        {
            Quality = quality, IsSocketed = sockets > 0, Stats = new StatList(sockets > 0 ? [new Stat(StatId.NumSockets, sockets)] : []),
        };
        Item[] goods = [Sword("lsd", 1), Sword("bsd", 2), Sword("bsd", 3), Sword("bsd", 4, 3), Sword("lsd", 5, 4), Sword("bsd", 6, quality: ItemQuality.Magic)];
        uint[] Bought(IEnumerable<Item> of, int level, bool larzuk, int gems) =>
            [.. LowerDifficultyBases.Choose(Data, target, of, level, new SocketWays(larzuk, gems > 0 ? new Dictionary<ItemId, int> { [ItemId.PerfectAmethyst] = gems } : [])).Select(i => i.Id.Value)];
        Assert.Equal([5u], Bought(goods, 28, larzuk: true, gems: 2));
        var without = goods.Where(g => g.Id.Value != 5).ToArray();
        Assert.Equal([2u], Bought(without, 28, larzuk: true, gems: 0));
        Assert.Equal([2u, 3u, 1u], Bought(without, 28, larzuk: true, gems: 2));
        // Act 1's item level gives a sword three sockets at most, and with no way to sockets a plain one is no use.
        Assert.Empty(Bought(without, 12, larzuk: true, gems: 2));
        Assert.Empty(Bought(without, 28, larzuk: false, gems: 0));
        Assert.Equal((12, 28, 36, 70), (LowerDifficultyBases.ShopItemLevel(Difficulty.Normal, ActId.Act1, 65), LowerDifficultyBases.ShopItemLevel(Difficulty.Normal, ActId.Act3, 65),
            LowerDifficultyBases.ShopItemLevel(Difficulty.Normal, ActId.Act4, 65), LowerDifficultyBases.ShopItemLevel(Difficulty.Nightmare, ActId.Act1, 65)));
        // Nightmare's shops sell a character at Hell's level nothing plain at all.
        Assert.Equal((true, false), (LowerDifficultyBases.AnyPlain(Difficulty.Normal, 65), LowerDifficultyBases.AnyPlain(Difficulty.Nightmare, 65)));
    }

    // (Smoke's two sockets waited in Hell for a base neither its shops nor Nightmare's sell plain: run4246, 27 December 2026.)
    [Fact]
    public void A_character_of_Hell_goes_to_the_nearest_difficulty_that_sells_plain_gear()
    {
        Assert.Equal(Difficulty.Normal, LowerDifficultyBases.EasierWithPlain(Difficulty.Hell, 76));
        Assert.Equal(Difficulty.Normal, LowerDifficultyBases.EasierWithPlain(Difficulty.Nightmare, 55));
        Assert.Null(LowerDifficultyBases.EasierWithPlain(Difficulty.Normal, 40));
    }

    [GoldenTheory]
    [InlineData(ItemId.QuiltedArmor, 12, true)] // Act 1's: two at most, so five rolls in six
    [InlineData(ItemId.StuddedLeather, 20, true)] // Act 2's too
    [InlineData(ItemId.RingMail, 20, false)] // room for three: two only one roll in six
    public void An_armour_of_Normals_shops_gets_two_sockets_from_the_cube_there(ItemId kind, int itemLevel, bool made)
    {
        var smoke = Data.Runewords.First(r => r.Name == "Smoke");
        var target = new BaseTripTarget(smoke, new Dictionary<ItemId, double> { [kind] = 66 });
        Item armour = new() { Id = new UnitId(1), Class = kind, Info = Data.Items.Find(kind), Quality = ItemQuality.Normal, IsIdentified = true, Location = ItemLocation.Inventory };
        var plan = LowerDifficultyBases.CubePlan(Data, target, armour, itemLevel);
        Assert.Equal(made, plan is { Route: SocketRoute.Cube, Gain: 66, ForMercenary: false });
        Assert.Null(LowerDifficultyBases.CubePlan(Data, target, armour with { Quality = ItemQuality.Superior }, itemLevel));
    }

    [GoldenTheory]
    [InlineData(ActId.Act1, 4, false)]
    [InlineData(ActId.Act2, 4, false)]
    [InlineData(ActId.Act3, 4, false)]
    [InlineData(ActId.Act2, 3, true)]
    // (Room for four from Act 3 on, but every one of them magic.)
    public void A_shop_with_no_room_for_the_sockets_or_only_magic_goods_is_not_asked(ActId act, int sockets, bool asked) =>
        Assert.Equal(asked, LowerDifficultyBases.MayHaveSockets(Data, Data.Items.Find(ItemId.BroadSword)!, Difficulty.Normal, act, 33, sockets));

    // ---- Fixture ----

    private static readonly Monster Guard = new()
    {
        Id = new UnitId(9), Class = MonsterId.Guard,
        Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.Level, 58), new Stat(StatId.Strength, 150), new Stat(StatId.Dexterity, 120)]),
    };

    private static MainPlayer Character() => new()
    {
        Class = CharacterClass.Sorceress, IsMainPlayer = true, Name = "Ayla", Area = AreaId.Harrogath,
        Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.MaxLife, 100), new Stat(StatId.Level, 59)]),
        BaseStats = new StatList([new Stat(StatId.Level, 59), new Stat(StatId.Strength, 55), new Stat(StatId.Dexterity, 50)]),
    };

    private static Item Plain(string code, uint id)
    {
        var info = Data.FindItem(code)!;
        return new Item { Id = new UnitId(id), Class = info.Id, Info = info, Quality = ItemQuality.Normal, IsIdentified = true, Location = ItemLocation.Inventory };
    }

    private static List<Item> Owned(IEnumerable<ItemId> kinds) => kinds.Select((k, n) => new Item
    {
        Id = new UnitId(1000 + (uint)n), Class = k, Info = Data.Items.Find(k), Quality = ItemQuality.Normal,
        Location = k == ItemId.HoradricCube ? ItemLocation.Inventory : ItemLocation.Stash,
    }).ToList();

    private static void Carry(ItemsGame game, params Item[] carried) =>
        game.Inventory = new Inventory { Items = [.. game.Inventory.Items.Where(i => i.Id.Value >= 1000), .. carried] };

    private static (RunewordPlanner Planner, ItemsGame Game) Planner(IReadOnlyList<ItemId> runes, params ItemId[] more)
    {
        var game = new ItemsGame { Player = Character(), Inventory = new Inventory { Items = Owned([.. runes, .. more]) } };
        var gear = GearEvaluator.FromProfiles(Data, CharacterProfileProvider.Default);
        gear.Difficulty = Difficulty.Nightmare;
        // (The time moves on at every look, so that what the test changes is read.)
        return (new RunewordPlanner(game.Reader, Data, gear, new KnownSockets(), () => game.Player!, new EverLater()), game);
    }

    private static ServiceProvider Host(FakeGame game, Action<IServiceCollection> mine) => TestHost.Over(game, s =>
    {
        s.AddSingleton(Data);
        mine(s);
    });

    /// <summary>A cube that gives the base in it four sockets and eats the rest.</summary>
    private sealed class Cube(FakeGame game) : ITransmuter
    {
        public IReadOnlyList<ItemId> Took { get; private set; } = [];

        public Task TransmuteAsync(IReadOnlyList<ItemId> inputs, ItemId output, bool makeRoom = true, CancellationToken cancellationToken = default)
        {
            Took = inputs;
            var left = game.Inventory.Items.ToList();
            foreach (var input in inputs)
                left.Remove(left.First(i => i.Class == input));
            game.Inventory = new Inventory { Items = [.. left, Plain("bsd", 77) with { IsSocketed = true, Stats = new StatList([new Stat(StatId.NumSockets, 4)]) }] };
            return Task.CompletedTask;
        }
    }
}
