using D2Dotnet.Extensions.DependencyInjection;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Farming;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using Microsoft.Extensions.DependencyInjection;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Automation.Navigation;

namespace D2Dotnet.Automation.Tests.Items;

/// <summary>
/// A level of a skill weighed by the damage it adds, from skills.txt: their staff and the dagger and shield that replaced it on
/// 14 December 2026 (run 2684), with all the character wore.
/// </summary>
public sealed class SkillWorthTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static GameDatabase Data => GoldenGame.Install!.Data;

    [GoldenFact]
    public void The_damage_of_a_level_is_the_tables_own()
    {
        var damage = new SkillDamage(Data);
        // (Fire Ball at 20: 199 to 227; with the 16 points in Fire Bolt and 20 in Meteor, 14% each, 6 times that.)
        Assert.InRange(damage.At(SkillId.FireBall, 20, _ => 0), 210, 217);
        Assert.InRange(damage.At(SkillId.FireBall, 23, _ => 0), 255, 263);
        Assert.Equal(1 + 36 * 0.14, damage.At(SkillId.FireBall, 20, PointsOf) / damage.At(SkillId.FireBall, 20, _ => 0), 3);
        Assert.Equal((Element.Fire, false), damage.MasteryOf(SkillId.FireMastery));
        Assert.Equal((72, 93), (damage.Mastery(SkillId.FireMastery, 7), damage.Mastery(SkillId.FireMastery, 10)));
        Assert.False(damage.Deals(SkillId.Teleport));
    }

    [GoldenFact]
    public void A_level_of_their_fire_skills_is_worth_the_damage_it_adds_and_a_synergy_s_nothing()
    {
        var needs = Gear().NeedsOf(Character());
        // Three levels of them all: 39% more damage of their two attacks, at 630 life the worth of as many percent of it.
        var damage = new SkillDamage(Data);
        double More(SkillId attack) => Math.Log(damage.At(attack, 23, PointsOf) / damage.At(attack, 20, PointsOf));
        var mastery = Math.Log((100.0 + damage.Mastery(SkillId.FireMastery, 10)) / (100 + damage.Mastery(SkillId.FireMastery, 7)));
        var all = ((More(SkillId.FireBall) + More(SkillId.Meteor)) / 2 + mastery) * 630;
        Assert.InRange(3 * needs.ElementSkills, all * 0.9, all * 1.1);
        Assert.Equal(1, needs.Skills[SkillId.FireBolt]);
        Assert.Equal(1, needs.Skills[SkillId.Teleport]);
    }

    [GoldenFact]
    public void Their_staff_is_better_than_the_dagger_and_shield_it_was_sold_for()
    {
        var gear = Gear();
        Item[] pair = [Diggler(), Rhyme()];
        Assert.True(gear.GainOf([Leaf()], Character(), [.. Rest(), .. pair]) > 30);
        Assert.Empty(gear.PairOfHands(Character(), [.. Rest(), Leaf()], pair));
    }

    [GoldenFact]
    public async Task The_character_wants_a_Leaf_again_by_themselves()
    {
        await using var host = Host(out _, out _);
        var planner = host.GetRequiredService<RunewordPlanner>();
        Assert.Contains(planner.Wanted(), p => p is { Runeword.Name: "Leaf", ForMercenary: false, Gain: > 30 });
        // In a staff the shops can have, too.
        Assert.Contains(planner.WantedAmong(Sold), p => p is { Runeword.Name: "Leaf", ForMercenary: false, Gain: > 30 });
    }

    /// <summary>The weighing of every base for every runeword, with their 110 runes: by the memory it takes, which no other program on the machine changes.</summary>
    [GoldenFact]
    public async Task The_runeword_bases_are_weighed_each_once()
    {
        await using var host = Host(out _, out var clock);
        var planner = host.GetRequiredService<RunewordPlanner>();
        var wanted = planner.Wanted();
        Assert.NotEmpty(planner.WantedAmong(Sold));
        clock.Fake.Advance(TimeSpan.FromMinutes(11));
        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(wanted.Select(p => (p.Runeword.Name, p.Gain)), planner.Wanted().Select(p => (p.Runeword.Name, p.Gain)));
        planner.WantedAmong(Sold);
        output.WriteLine($"{(GC.GetAllocatedBytesForCurrentThread() - before) / 1024 / 1024} MB");
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 40_000_000);
    }

    /// <summary>A shield worn only by the Strength the staff in their hands gives is none to take the staff off for.</summary>
    [GoldenFact]
    public void What_the_item_taken_off_gives_meets_no_requirement()
    {
        var gear = Gear();
        Item[] pair = [Of("dir", ItemQuality.Magic), Rhyme()];
        var staff = Of("cst", ItemQuality.Magic, new Stat(StatId.Strength, 30));
        Assert.Equal(2, gear.PairOfHands(Character(), [staff], pair).Count);
        // (The tower shield asks for 75 Strength: 50 of their own and the staff's 30.)
        var weaker = Character() with
        {
            Stats = new StatList([new Stat(StatId.Level, 64), new Stat(StatId.Strength, 80)]),
            BaseStats = new StatList([new Stat(StatId.Level, 64), new Stat(StatId.Strength, 50), new Stat(StatId.Dexterity, 25)]),
        };
        Assert.Empty(gear.PairOfHands(weaker, [staff], pair));
    }

    [GoldenFact]
    public void A_unique_item_is_worn_at_its_own_level_not_its_base_s()
    {
        var unique = Data.UniqueItems.First(u => Data.FindItem(u.Code) is { RequiredLevel: < 5, RequiredStrength: < 30 } && u.RequiredLevel is > 10 and < 60);
        var item = Of(unique.Code, ItemQuality.Unique) with { FileIndex = unique.Index };
        MainPlayer At(int level) => Character() with { Stats = new StatList([new Stat(StatId.Level, level)]), BaseStats = new StatList([new Stat(StatId.Level, level), new Stat(StatId.Strength, 80), new Stat(StatId.Dexterity, 80)]) };
        Assert.False(Gear().CanWear(At(unique.RequiredLevel - 1), item));
        Assert.True(Gear().CanWear(At(unique.RequiredLevel), item));
        Assert.False(Gear().CanWear(At(unique.RequiredLevel), item with { Stats = new StatList([new Stat(StatId.LevelRequire, 5)]) }));
    }

    /// <summary>12:23 on 14 December 2026: 27,000 gold, a Spirit worth +239, and no round of the shops, with not a word of it.</summary>
    [GoldenFact]
    public async Task A_base_costs_what_its_kind_costs_and_their_gold_is_asked_for_when_it_does_not_reach()
    {
        // (Prices paid in the runs' logs: 1,762 for a Gnarled Staff, 1,760 for a Spetum, 2,990 for a Full Helm; 5,000 for a staff with skills.)
        Assert.InRange(BasePrices.AtMost(Data.FindItem("cst")!), 5_000, 7_000);
        Assert.InRange(BasePrices.AtMost(Data.FindItem("spt")!), 1_760, 6_000);
        Assert.InRange(BasePrices.AtMost(Data.FindItem("bsd")!), 1_029, 4_000);
        // (A Splint Mail for a Stealth worth 1,197 to the mercenary: not even a plain one is to be had for that.)
        Assert.InRange(BasePrices.AtLeast(Data.FindItem("spl")!), 12_000, 15_489);
        Assert.Equal((800, 23_900), (BasePrices.Worth(8), BasePrices.Worth(239)));

        await using var host = Host(out _, out _);
        host.GetRequiredService<GearEvaluator>().Difficulty = Difficulty.Normal; // (where shops sell plain gear)
        var hunter = host.GetRequiredService<BaseHunter>();
        MonsterId[] vendors = [MonsterId.Charsi, MonsterId.Akara, MonsterId.Fara, MonsterId.Drognan, MonsterId.Elzix, MonsterId.Hratli, MonsterId.Halbu];
        Assert.Contains(hunter.Round(vendors, gold: 27_000).Asked.Values.SelectMany(k => k), k => k.EndsWith("for Spirit", StringComparison.Ordinal) || k.EndsWith("for Leaf", StringComparison.Ordinal));
        Assert.Empty(hunter.Round(vendors, gold: 5_000).Asked);
    }

    // (Two minutes of shops with no room for what they had: run4007 14:36:34, 24 December 2026.)
    [GoldenFact]
    public async Task Room_is_made_for_the_biggest_base_a_round_asks_for()
    {
        await using var host = Host(out _, out _);
        host.GetRequiredService<GearEvaluator>().Difficulty = Difficulty.Normal; // (where shops sell plain gear)
        var (_, asked, biggest) = host.GetRequiredService<BaseHunter>().RoundFor([MonsterId.Charsi, MonsterId.Fara, MonsterId.Elzix, MonsterId.Asheara], 27_000, savingUp: false);
        static int Cells(ItemInfo kind) => kind.InventoryWidth * kind.InventoryHeight;
        var names = asked.Values.SelectMany(k => k).Select(k => k[..k.IndexOf(" for ", StringComparison.Ordinal)]).ToHashSet();
        Assert.Contains(biggest!.Info!.Name, names);
        Assert.Equal(Sold.Where(k => names.Contains(k.Name)).Max(Cells), Cells(biggest.Info));
    }

    [GoldenFact]
    public async Task Gold_is_farmed_for_a_base_the_character_cannot_pay()
    {
        await using var host = Host(out var game, out _, s => s.AddSingleton<IActMap>(new LutGholein()).AddSingleton<IWaypointRegistry>(new Acts()));
        host.GetRequiredService<GearEvaluator>().Difficulty = Difficulty.Normal; // (where shops sell plain gear)
        game.Inventory = game.Inventory with { Gold = 1_500 };
        var (hunter, funds) = (host.GetRequiredService<BaseHunter>(), host.GetRequiredService<IFundsRequests>());
        var kept = hunter.GoldKept();
        Assert.InRange(kept, 6_000, 20_000);
        Assert.False(await hunter.HuntBasesAsync(null!));
        Assert.Matches("^a .+ for .+$", funds.Open?.ForWhat);
        Assert.InRange(funds.Target, kept, kept + 3_000);
    }

    private sealed class LutGholein : IActMap
    {
        public GeneratedAct Act => new() { Difficulty = Difficulty.Nightmare, Act = ActId.Act2, Levels = [new MapLevel { Id = AreaId.LutGholein }] };

        public GeneratedAct? KnownAct => Act;
    }

    /// <summary>The first four acts reached.</summary>
    private sealed class Acts : IWaypointRegistry
    {
        public IReadOnlySet<AreaId> Known(MainPlayer player) => new HashSet<AreaId>();

        public bool Has(MainPlayer player, AreaId area) => true;

        public bool HasBeenInAct(ActId act, ActId current) => act <= ActId.Act4;

        public IReadOnlyList<AreaId> WaypointsOf(ActId act) => [];

        public void Remember(AreaId area)
        {
        }

        public bool Forget(AreaId area) => false;
    }

    private static IEnumerable<ItemInfo> Sold =>
        TownNpcs.All.SelectMany(t => t.GearShops).Distinct().SelectMany(v => Data.ShopSupply.SoldBy(v, Difficulty.Nightmare)).DistinctBy(k => k.Id);

    private static int PointsOf(SkillId skill) => Character().Skills.TryGetValue(skill, out var points) ? points.Level : 0;

    // Them in town at 10:44, the dagger and shield on, with the runes the character had and a mercenary of theirs.
    private static ServiceProvider Host(out FakeGame game, out FakeClock clock, Action<IServiceCollection>? mine = null)
    {
        uint id = 5000;
        (ItemId Rune, int Count)[] runes = [(ItemId.TalRune, 16), (ItemId.RalRune, 15), (ItemId.ThulRune, 15), (ItemId.EthRune, 13), (ItemId.OrtRune, 10), (ItemId.NefRune, 7), (ItemId.ElRune, 6),
            (ItemId.TirRune, 6), (ItemId.IthRune, 6), (ItemId.EldRune, 5), (ItemId.AmnRune, 4), (ItemId.ShaelRune, 4), (ItemId.SolRune, 3), (ItemId.HelRune, 3), (ItemId.DolRune, 1), (ItemId.IoRune, 1)];
        game = new FakeGame
        {
            Player = Character(),
            Inventory = new Inventory
            {
                Items = [.. Rest(), Diggler(), Rhyme(), .. runes.SelectMany(r => Enumerable.Range(0, r.Count).Select(_ =>
                    new Item { Id = new UnitId(++id), Class = r.Rune, Info = Data.Items.Find(r.Rune), Location = ItemLocation.Stash, IsIdentified = true }))],
            },
        };
        game.Monsters.Add(new Monster
        {
            Id = new UnitId(9), Class = MonsterId.Guard,
            Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.Level, 63), new Stat(StatId.Strength, 150), new Stat(StatId.Dexterity, 120)]),
        });
        var now = clock = new FakeClock();
        var host = TestHost.Over(game, s =>
        {
            s.AddSingleton(Data).AddSingleton<IGameClock>(now).AddCharacterProfile(Profiles.FireSorceress);
            mine?.Invoke(s);
        });
        host.GetRequiredService<GearEvaluator>().Difficulty = Difficulty.Nightmare;
        return host;
    }

    private static GearEvaluator Gear()
    {
        var gear = GearEvaluator.FromProfiles(Data, new CharacterProfileProvider([Profiles.FireSorceress]));
        gear.Difficulty = Difficulty.Nightmare;
        return gear;
    }

    private static MainPlayer Character() => new()
    {
        Class = CharacterClass.Sorceress, IsMainPlayer = true, Name = "Ayla",
        Stats = new StatList([new Stat(StatId.Level, 64)]),
        BaseStats = new StatList([new Stat(StatId.Level, 64), new Stat(StatId.Strength, 80), new Stat(StatId.Dexterity, 25), new Stat(StatId.MaxLife, 630)]),
        Skills = new Dictionary<SkillId, SkillPoints>
        {
            [SkillId.FireBall] = new(20, 0, 0), [SkillId.Meteor] = new(20, 0, 0), [SkillId.FireBolt] = new(16, 0, 0), [SkillId.FireMastery] = new(7, 0, 0),
            [SkillId.Teleport] = new(1, 0, 0), [SkillId.Warmth] = new(1, 0, 0), [SkillId.StaticField] = new(1, 0, 0), [SkillId.FrozenArmor] = new(1, 0, 0),
        },
    };

    private static uint _ids;

    private static Item Of(string code, ItemQuality quality, params Stat[] stats) => new()
    {
        Id = new UnitId(++_ids), Class = Data.FindItem(code)!.Id, Info = Data.FindItem(code), Quality = quality, IsIdentified = true, Location = ItemLocation.Equipped, Stats = new StatList(stats),
    };

    private static Item Made(string runeword, string code, GemSlot slot, int sockets = 2) => Data.RunewordCatalog.Simulate(
        Data.Runewords.First(r => r.Name == runeword), RunewordPlanner.Planned(Data.FindItem(code)!, sockets), slot) with
    {
        Id = new UnitId(++_ids), Location = ItemLocation.Equipped,
    };

    // Their staff as the game had it: the runeword's and the base's own levels.
    private static Item Leaf()
    {
        var made = Made("Leaf", "cst", GemSlot.Weapon);
        return made with { Stats = new StatList([.. made.Stats.Where(s => s.Id is not (StatId.SingleSkill)), .. new[] { (36, 3), (37, 3), (40, 2), (41, 3) }.Select(s => new Stat(StatId.SingleSkill, s.Item2, (ushort)s.Item1))]) };
    }

    private static Item Diggler() => Of("dir", ItemQuality.Unique, new Stat(StatId.FireResist, 25), new Stat(StatId.ColdResist, 25), new Stat(StatId.Dexterity, 10), new Stat(StatId.EnhancedDamage, 50));

    private static Item Rhyme() => Made("Rhyme", "tow", GemSlot.Shield);

    // What else the character wore.
    private static List<Item> Rest() =>
    [
        Of("tgl", ItemQuality.Unique, new(StatId.ManaRecoveryBonus, 25), new(StatId.Defense, 24), new(StatId.FasterCastRate, 20), new(StatId.FireSkills, 1, 1)),
        Of("tbt", ItemQuality.Magic, new(StatId.Defense, 6), new Stat(StatId.FireResist, 32)),
        Of("tbl", ItemQuality.Magic, new(StatId.Defense, 10), new Stat(StatId.FireResist, 21), new(StatId.MaxLife, 27)),
        Of("rin", ItemQuality.Magic, new Stat(StatId.MaxMana, 63)),
        Of("rin", ItemQuality.Unique, new(StatId.MaxLife, 20), new(StatId.ManaRecoveryBonus, 20), new(StatId.FasterCastRate, 10)),
        Of("lea", ItemQuality.Normal, new(StatId.PoisonResist, 30), new(StatId.FasterCastRate, 25), new(StatId.FasterHitRecovery, 25), new(StatId.FasterRunWalk, 25)),
        Of("amu", ItemQuality.Magic, new(StatId.FireResist, 19), new(StatId.LightningResist, 19), new(StatId.ColdResist, 19), new(StatId.PoisonResist, 19)),
        Of("hlm", ItemQuality.Normal, new(StatId.LightningResist, 30), new(StatId.AllSkills, 1), new(StatId.Energy, 10)),
    ];
}
