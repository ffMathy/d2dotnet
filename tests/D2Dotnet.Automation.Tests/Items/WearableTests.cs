using D2Dotnet.Automation.Build;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Tests.Town;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Items;

/// <summary>
/// What the character can hold (2026-12-14, runs 2711 and 2712): Spirit was made in an ethereal Battle Sword 2 Dexterity beyond them, a
/// Cryptic Sword and a Phase Blade were wished for, and the outfit with the sword was told at every visit and never put on.
/// </summary>
public sealed class WearableTests
{
    private static GameDatabase Data => GoldenGame.Install!.Data;

    private static readonly ItemId[] Spirit = [ItemId.TalRune, ItemId.ThulRune, ItemId.OrtRune, ItemId.AmnRune];

    [GoldenTheory]
    [InlineData("crs", 43, 0)]
    [InlineData("bsd", 48, 0)]
    [InlineData("9bs", 92, 43)]
    [InlineData("7cr", 25, 136)]
    [InlineData("7ls", 99, 109)]
    public void The_game_s_tables_ask(string code, int strength, int dexterity) =>
        Assert.Equal((strength, dexterity), (GearEvaluator.RequiredStrength(Of(code, 1)), GearEvaluator.RequiredDexterity(Of(code, 1))));

    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress)]
    [InlineData(CharacterClass.Necromancer)]
    [InlineData(CharacterClass.Paladin)]
    public void A_runewords_base_is_one_the_character_can_hold_now_or_within_two_levels(CharacterClass characterClass)
    {
        var character = Character(characterClass, 90, 25);
        Item[] worn = [Claymore(), Armour(dexterity: 6)];
        var planner = Planner(character, worn);
        var wanted = planner.Wanted().First(p => p.Runeword.Name == "Spirit" && !p.ForMercenary);
        Assert.True(GearEvaluator.RequiredDexterity(wanted.Base) <= 41 && GearEvaluator.RequiredStrength(wanted.Base) <= 100, $"{wanted}");
        Assert.Equal("Spirit", planner.BestFor(Base("crs"))?.Runeword.Name);
        // 2 Strength and 12 Dexterity short: three levels' points. (Ethereal, 2 Dexterity short, it is worth them.)
        Assert.All(new[] { "9bs", "7cr", "7ls" }, code => Assert.Null(planner.BestFor(Base(code))));
        Assert.False(planner.IsWorthyBase(Base("9bs")));
        Assert.Equal("Spirit", planner.BestFor(Base("9bs") with { IsEthereal = true })?.Runeword.Name);
    }

    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress)]
    [InlineData(CharacterClass.Barbarian)]
    public void What_the_character_wears_beside_it_counts_for_what_an_item_asks_and_what_comes_off_for_it_does_not(CharacterClass characterClass)
    {
        // (A War Sword asks 71 Strength and 45 Dexterity.)
        var character = Character(characterClass, 71, 35);
        var gear = Gear();
        var sword = Of("wsd", 5, (StatId.AllSkills, 3), (StatId.MaxLife, 60));
        Assert.False(gear.IsUpgrade(sword, character, []));
        Assert.True(gear.IsUpgrade(sword, character, [Armour(dexterity: 10)]));
        Assert.False(gear.IsUpgrade(sword, character, [Of("dir", 6, (StatId.Dexterity, 10)) with { Location = ItemLocation.Equipped }]));
        // Two that hold one another up hold nothing: the gloves' Dexterity is theirs only while something else gives their Strength.
        var gloves = Of("hgl", 7, (StatId.Dexterity, 10), (StatId.Strength, 5)) with { Location = ItemLocation.Equipped };
        // (A Long Sword asks 55 and 39, Gauntlets 60 Strength.)
        Assert.False(gear.CanWear(Character(characterClass, 57, 35), Of("lsd", 8), [gloves]));
        Assert.True(gear.CanWear(Character(characterClass, 60, 35), Of("lsd", 8), [gloves]));
        // The armour whose Dexterity holds the sword is not given up for one a little better.
        Item[] worn = [Armour(dexterity: 10), sword with { Location = ItemLocation.Equipped }];
        var other = Of("lea", 9, (StatId.MaxLife, 60));
        Assert.False(gear.IsUpgrade(other, character, worn));
        Assert.True(gear.IsUpgrade(other, Character(characterClass, 71, 45), worn));
    }

    // (A point of Dexterity put the Leadcrow back in Ysmira's hands, and all five of level 13 went to a set 19 short: run3984 08:53:31, 24 December 2026.)
    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress)]
    [InlineData(CharacterClass.Necromancer)]
    public void One_point_for_a_weapon_goes_before_the_many_for_a_greater_outfit(CharacterClass characterClass)
    {
        var bow = Of("lxb", 21, (StatId.MaxLife, 30), (StatId.PoisonResist, 30));
        var sword = Of("wsd", 22, (StatId.AllSkills, 1), (StatId.MaxLife, 90)); // (71 Strength, 45 Dexterity)
        var bank = new Bank(characterClass, [bow, sword]);
        bank.Game.Player = Character(characterClass, 71, 26, points: 5);
        var first = bank.Get<OutfitPlanner>().Waiting();
        Assert.Equal((0, 1), (first?.Strength, first?.Dexterity));
        // (The greater one after it.)
        var then = new Bank(characterClass, [bow, sword]);
        then.Game.Player = Character(characterClass, 71, 27, points: 5);
        Assert.Equal((0, 18), then.Get<OutfitPlanner>().Waiting() is { } next ? (next.Strength, next.Dexterity) : default);
    }

    // (Sereth's reset: every point free, and 68 Strength of them for a sword their javelin skills cannot be cast with; run4154, 26 December 2026.)
    [GoldenFact]
    public void After_a_reset_no_point_goes_to_a_weapon_the_attack_is_not_cast_with()
    {
        var sword = Of("wsd", 22, (StatId.AllSkills, 2), (StatId.MaxLife, 150)); // (71 Strength, 45 Dexterity)
        var javelin = Of("glv", 23); // (52 Strength, 35 Dexterity)
        MainPlayer Amazon(int points, params SkillId[] learned) => Character(CharacterClass.Amazon, 20, 25, points) with
        {
            Skills = learned.ToDictionary(s => s, _ => new SkillPoints(10, 0, 0)),
        };
        WaitingOutfit? Waiting(MainPlayer player, params Item[] items)
        {
            var bank = new Bank(CharacterClass.Amazon, items);
            bank.Game.Player = player;
            return bank.Get<OutfitPlanner>().Waiting();
        }

        Assert.Null(Waiting(Amazon(190, SkillId.LightningFury), sword));
        Assert.Equal((32, 10), Waiting(Amazon(190, SkillId.LightningFury), sword, javelin) is { } both ? (both.Strength, both.Dexterity) : default);
        // One the character can hold as they are is worn all the same, for want of the other.
        var bare = new Bank(CharacterClass.Amazon, [sword]);
        Assert.True(bare.Get<OutfitPlanner>().Best(Character(CharacterClass.Amazon, 71, 45), [sword]).Holds(sword.Id));
    }

    [GoldenFact]
    public void After_a_reset_an_outfit_is_worth_its_points_over_every_cheaper_one()
    {
        // (The dear one gives 2 life more for 44 more Strength.)
        var dear = Of("ful", 31, (StatId.MaxLife, 62)); // (80 Strength)
        var cheap = Of("rng", 32, (StatId.MaxLife, 60)); // (36 Strength)
        var bank = new Bank(CharacterClass.Sorceress, [dear, cheap]);
        bank.Game.Player = Character(CharacterClass.Sorceress, 10, 25, points: 190);
        var waiting = bank.Get<OutfitPlanner>().Waiting();
        Assert.Equal((26, 0), (waiting?.Strength, waiting?.Dexterity));
        // The build's own targets come before it, and only after a reset.
        var plan = new CharacterBuild([(StatId.Dexterity, 60)], StatId.Vitality, []);
        var spender = bank.Get<PointSpender>();
        Assert.True(spender.PlanFirst(plan, bank.Game.Player));
        Assert.False(spender.PlanFirst(plan, Character(CharacterClass.Sorceress, 10, 60, points: 150)));
        Assert.False(spender.PlanFirst(plan, Character(CharacterClass.Sorceress, 10, 25, points: 5)));
    }

    [GoldenFact]
    public void The_fewest_potions_give_way_to_a_javelin()
    {
        static Item At(Item item, int x, int y) => item with { Position = new Point(x, y) };
        uint id = 100;
        var carried = new List<Item>();
        for (var x = 0; x < 10; x++)
            for (var y = 0; y < 4; y++)
                if (x != 3 || y > 1)
                    carried.Add(At(Of(x == 3 ? "hp3" : x == 5 ? "mp3" : "key", id++), x, y));
        Assert.Equal([new Point(3, 2), new Point(3, 3)], InventoryRoom.PotionsInTheWay(carried, 1, 4)!.Select(i => i.Position).Order(Comparer<Point>.Create((a, b) => a.Y - b.Y)));
        Assert.Empty(InventoryRoom.PotionsInTheWay(carried, 1, 2)!);
        Assert.Null(InventoryRoom.PotionsInTheWay(carried, 2, 3));
    }

    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress)]
    [InlineData(CharacterClass.Necromancer)]
    public void A_finished_outfit_a_few_points_short_gets_the_next_points_when_worth_more_than_vitality(CharacterClass characterClass)
    {
        Item[] items = [Claymore(), Armour(dexterity: 6), Made("Spirit", "9bs", 11, GemSlot.Weapon), Made("Rhyme", "tow", 12, GemSlot.Shield)];
        var bank = new Bank(characterClass, items);
        bank.Game.Player = Character(characterClass, 90, 25, points: 5);
        var waiting = bank.Get<OutfitPlanner>().Waiting();
        Assert.Equal((2, 12), (waiting?.Strength, waiting?.Dexterity));
        Assert.Equal("2 strength and 12 dexterity short of the Battle Sword's Spirit", $"{waiting!.Lacks} short of {waiting.For}");
        var plan = new CharacterBuild([], StatId.Vitality, []);
        StatId Next(int strength, int dexterity)
        {
            var then = new Bank(characterClass, items);
            then.Game.Player = Character(characterClass, strength, dexterity, points: 5);
            return then.Get<PointSpender>().NextStat(plan, then.Game.Player);
        }

        Assert.Equal(StatId.Strength, Next(90, 25));
        Assert.Equal(StatId.Dexterity, Next(92, 25));
        Assert.Equal(StatId.Vitality, Next(92, 37));
        // Far out of reach nothing waits: the points are Vitality's.
        Assert.Equal(StatId.Vitality, Next(60, 10));
    }

    // (Aldren, a Paladin of 63 with 20 Dexterity, blocked two blows in a hundred in Hell; run4636, 2 January 2027.)
    [GoldenTheory]
    [InlineData(20, 33, StatId.Dexterity)]
    [InlineData(172, 33, StatId.Dexterity)]
    [InlineData(173, 33, StatId.Vitality)]
    [InlineData(20, 0, StatId.Vitality)]
    public void A_build_that_lives_by_its_shield_raises_dexterity_until_three_blows_in_four_are_blocked(int dexterity, int shield, StatId next)
    {
        var bank = new Bank(CharacterClass.Paladin, []);
        var player = Character(CharacterClass.Paladin, 90, dexterity) with
        {
            Stats = new StatList([new Stat(StatId.Level, 66), new Stat(StatId.Dexterity, dexterity), new Stat(StatId.ChanceToBlock, shield)]),
            BaseStats = new StatList([new Stat(StatId.Level, 66), new Stat(StatId.Dexterity, dexterity), new Stat(StatId.Vitality, 200)]),
        };
        var plan = new CharacterBuild([], StatId.Vitality, []) { FullBlockFrom = Difficulty.Normal };
        Assert.Equal(next, bank.Get<PointSpender>().NextStat(plan, player, default));
        Assert.Equal(StatId.Vitality, bank.Get<PointSpender>().NextStat(plan with { FullBlockFrom = null }, player, default));
    }

    [GoldenFact]
    public void Points_to_come_are_not_counted_for_Strength_and_for_Dexterity_both()
    {
        // 20 and 20 short: 40 points, not the 25 of five levels.
        var character = Character(CharacterClass.Sorceress, 72, 23);
        Assert.False(Outfits(character).Keeps(Made("Spirit", "9bs", 11, GemSlot.Weapon), character, [Claymore()]));
        var near = Character(CharacterClass.Sorceress, 85, 33);
        Assert.True(Outfits(near).Keeps(Made("Spirit", "9bs", 11, GemSlot.Weapon), near, [Claymore(), Made("Rhyme", "tow", 12, GemSlot.Shield)]));
    }

    [GoldenFact]
    public void A_mercenary_is_wished_nothing_they_cannot_hold()
    {
        var guard = new Monster { Id = new UnitId(9), Class = MonsterId.Guard, Stats = new StatList([new Stat(StatId.Level, 66), new Stat(StatId.Strength, 157), new Stat(StatId.Dexterity, 125)]) };
        // (A Cryptic Axe asks 165 Strength; ethereal 155.)
        Assert.False(GearEvaluator.MercenaryCanWear(guard, Base("7pa")));
        Assert.True(GearEvaluator.MercenaryCanWear(guard, Base("7pa") with { IsEthereal = true }));
    }

    // (A magic armour kept for a Rogue of level 2 for its base, never worn for what its magic asked: run3946 19:51:30, 23 December 2026.)
    [GoldenFact]
    public void A_mercenary_is_wished_nothing_whose_magic_is_above_their_level()
    {
        Monster Guard(int level) => new() { Id = new UnitId(9), Class = MonsterId.Guard, Stats = new StatList([new Stat(StatId.Level, level), new Stat(StatId.Strength, 157), new Stat(StatId.Dexterity, 125)]) };
        var armour = Base("lea") with { Quality = ItemQuality.Magic, IsIdentified = true, Stats = new StatList([new Stat(StatId.Defense, 40), new Stat(StatId.LevelRequire, 6)]) };
        var gear = Gear();
        Assert.False(gear.IsMercenaryUpgrade(armour, Guard(5), []));
        Assert.True(gear.IsMercenaryUpgrade(armour, Guard(6), []));
    }

    // Ysmira's Guard, hired without a spear and sent into the Sewers with none (run3983 08:25:23, 24 December 2026).
    [GoldenFact]
    public void A_mercenary_with_only_a_helm_is_unarmed_and_takes_the_best_weapon_of_their_kind()
    {
        var guard = new Monster { Id = new UnitId(9), Class = MonsterId.Guard, Stats = new StatList([new Stat(StatId.Level, 11), new Stat(StatId.Strength, 62), new Stat(StatId.Dexterity, 45)]) };
        var rogue = guard with { Class = MonsterId.Rogue2 };
        var gear = Gear();
        Item Sold(string code) => Base(code) with { IsIdentified = true };
        var (spear, trident, bow, pike) = (Sold("spr"), Sold("tri"), Sold("sbw"), Sold("7p7"));
        Assert.True(gear.IsUnarmed(guard, [Sold("cap") with { Location = ItemLocation.Mercenary }, spear with { Location = ItemLocation.Inventory }]));
        Assert.False(gear.IsUnarmed(guard, [spear with { Location = ItemLocation.Mercenary }]));
        Assert.Equal([trident, spear], gear.WeaponsFor(guard, [spear, bow, pike, trident]));
        Assert.Equal([bow], gear.WeaponsFor(rogue, [spear, bow, trident]));
    }

    // Manald Heal, "+10 and not worn": its 10% of faster casts were counted one by one; with 73% on, the next step is 105.
    [GoldenFact]
    public void Manald_Heals_faster_casts_are_worth_something_only_where_they_reach_a_step()
    {
        var character = Character(CharacterClass.Sorceress, 90, 25);
        var gear = Gear();
        var manald = Ring(21, (StatId.MaxLife, 20), (StatId.ManaRecoveryBonus, 20), (StatId.ManaSteal, 7), (StatId.ReplenishLife, 6), (StatId.FasterCastRate, 10));
        Item[] Worn(int cast) => [Armour(0) with { Stats = new StatList([new Stat(StatId.FasterCastRate, cast)]) },
            Ring(22, (StatId.MaxMana, 63)) with { Location = ItemLocation.Equipped }, Ring(23, (StatId.Energy, 20)) with { Location = ItemLocation.Equipped }];
        Assert.False(gear.IsUpgrade(manald, character, Worn(73)));
        Assert.True(gear.IsUpgrade(manald, character, Worn(53)));
    }

    // (Two rings in each other's place at every visit to town, the right hand bare all the while: run4181 16:34-16:41, 26 December 2026.)
    [GoldenFact]
    public void A_second_ring_goes_on_the_hand_that_is_free()
    {
        Item On(uint id, int hand) => Ring(id, (StatId.MaxMana, 20)) with { Location = ItemLocation.Equipped, Position = new Point(hand, 0) };
        const int Right = 6, Left = 7;
        Assert.Equal(0, GearWearer.RingIndex(null, []));
        Assert.Equal(1, GearWearer.RingIndex(null, [On(1, Right)]));
        Assert.Equal(0, GearWearer.RingIndex(null, [On(1, Left)]));
        // In the place of one: on its hand.
        Assert.Equal(1, GearWearer.RingIndex(On(1, Left), [On(1, Left), On(2, Right)]));
        Assert.Equal(0, GearWearer.RingIndex(On(2, Right), [On(1, Left), On(2, Right)]));
    }

    // (A Crafted and a Rare Ring in each other's place at every visit, the Carrion Wind both were to replace never off: run4657 07:39 to run4659 08:12, 2 January 2027.)
    [GoldenFact]
    public void Of_two_rings_the_one_the_outfit_does_without_comes_off()
    {
        Item On(uint id, int hand) => Ring(id, (StatId.MaxMana, 20)) with { Location = ItemLocation.Equipped, Position = new Point(hand, 0) };
        var (crafted, carrion, rare) = (On(1, 6), On(2, 7), new UnitId(3));
        Assert.Same(carrion, GearWearer.ComesOffFor(crafted, [crafted, carrion], new HashSet<UnitId> { crafted.Id, rare }));
        // Neither of them stays, both do, or no outfit: as weighed. A free hand: none comes off.
        Assert.Same(crafted, GearWearer.ComesOffFor(crafted, [crafted, carrion], new HashSet<UnitId> { rare }));
        Assert.Same(crafted, GearWearer.ComesOffFor(crafted, [crafted, carrion], new HashSet<UnitId> { crafted.Id, carrion.Id }));
        Assert.Same(crafted, GearWearer.ComesOffFor(crafted, [crafted, carrion], null));
        Assert.Null(GearWearer.ComesOffFor(null, [crafted], new HashSet<UnitId> { rare }));
    }

    // Run 2712, 20:54, 20:59 and 21:04: to town because the bag was full, so that nothing of the outfit could be taken from the stash.
    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress)]
    [InlineData(CharacterClass.Paladin)]
    public async Task With_a_full_bag_the_sword_and_the_shield_still_come_out_of_the_stash_and_are_worn(CharacterClass characterClass)
    {
        var (sword, shield) = (Made("Spirit", "crs", 11, GemSlot.Weapon) with { Location = ItemLocation.SharedStash, Page = 1, Position = new Point(0, 0) },
            Made("Rhyme", "lrg", 12, GemSlot.Shield) with { Location = ItemLocation.SharedStash, Page = 1, Position = new Point(3, 0) });
        var bag = Enumerable.Range(0, 10).Select(i => Of("cap", 100 + (uint)i) with { Quality = ItemQuality.Unique, Location = ItemLocation.Inventory, Position = new Point(i / 2 * 2, i % 2 * 2) });
        var bank = new Bank(characterClass, [Claymore(), sword, shield, .. bag]) { BagStaysOpen = true };
        bank.Game.Menus = new OpenMenus { Inventory = true };
        await bank.Get<GearWearer>().WearUpgradesAsync(bank.Get<GameUi>());
        Assert.Equal((ItemLocation.Equipped, ItemLocation.Equipped), (bank.Where(sword.Id), bank.Where(shield.Id)));
        Assert.DoesNotContain(bank.Game.Inventory.Items, i => i.Location == ItemLocation.Cursor);
    }

    // ---- Fixture ----

    private static MainPlayer Character(CharacterClass characterClass, int strength, int dexterity, int points = 0) => new()
    {
        Class = characterClass, IsMainPlayer = true, Name = "Ayla", Area = AreaId.RogueEncampment,
        Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.MaxLife, 100), new Stat(StatId.Level, 66), new Stat(StatId.StatPoints, points)]),
        BaseStats = new StatList([new Stat(StatId.Level, 66), new Stat(StatId.Strength, strength), new Stat(StatId.Dexterity, dexterity), new Stat(StatId.StatPoints, points)]),
    };

    private static Item Claymore() => Made("Spirit", "clm", 10, GemSlot.Weapon) with { Location = ItemLocation.Equipped };

    private static Item Armour(int dexterity) => Of("lea", 13, (StatId.Dexterity, dexterity), (StatId.MaxLife, 40)) with { Location = ItemLocation.Equipped };

    private static Item Ring(uint id, params (StatId Stat, int Value)[] stats) => Of("rin", id, stats);

    private static Item Of(string code, uint id, params (StatId Stat, int Value)[] stats)
    {
        var info = Data.FindItem(code)!;
        return new Item
        {
            Id = new UnitId(id), Class = info.Id, Info = info, Quality = ItemQuality.Magic, IsIdentified = true, Location = ItemLocation.Inventory,
            Stats = new StatList([.. stats.Select(s => new Stat(s.Stat, s.Value))]),
        };
    }

    private static Item Base(string code) => RunewordPlanner.Planned(Data.FindItem(code)!, 4) with { Id = new UnitId(50), IsSocketed = true, Location = ItemLocation.Inventory };

    private static Item Made(string runeword, string code, uint id, GemSlot slot)
    {
        var word = Data.Runewords.First(r => r.Name == runeword);
        return Data.RunewordCatalog.Simulate(word, RunewordPlanner.Planned(Data.FindItem(code)!, word.Runes.Count), slot) with { Id = new UnitId(id), Location = ItemLocation.Stash };
    }

    private static GearEvaluator Gear()
    {
        var gear = GearEvaluator.FromProfiles(Data, CharacterProfileProvider.Default);
        gear.Difficulty = Difficulty.Nightmare;
        return gear;
    }

    private static OutfitPlanner Outfits(MainPlayer character) =>
        new(new ItemsGame { Player = character }.Reader, Data, Gear(), CharacterProfileProvider.Default, () => character, TimeProvider.System);

    private static RunewordPlanner Planner(MainPlayer character, IReadOnlyList<Item> worn)
    {
        var game = new ItemsGame
        {
            Player = character,
            Inventory = new Inventory
            {
                // (A second Tal: Stealth, a guide's pick as Spirit is, outweighs it with one, its cast step counted by the frame.)
                Items = [.. Spirit.Concat([ItemId.ShaelRune, ItemId.EthRune, ItemId.TalRune]).Select((r, n) => new Item { Id = new UnitId(1000 + (uint)n), Class = r, Info = Data.Items.Find(r), Quality = ItemQuality.Normal, Location = ItemLocation.Stash }), .. worn],
            },
        };
        var gear = Gear();
        return new RunewordPlanner(game.Reader, Data, gear, new KnownSockets(), () => game.Player!, new EverLater())
        {
            Outfits = new OutfitPlanner(game.Reader, Data, gear, CharacterProfileProvider.Default, () => game.Player!, TimeProvider.System),
        };
    }
}
